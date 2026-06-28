using System.IO.Ports;
using System.Threading.Channels;

namespace SerialPortClient;

public sealed class DefaultSerialPortClient : ISerialPortClient
{
    private readonly SerialPortClientOptions _options;
    private readonly ISerialFrameParser _frameParser;
    private readonly ISerialPortLogger _logger;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly SemaphoreSlim _bufferSignal = new(0);
    private readonly Queue<byte> _receiveBuffer = new();
    private readonly object _bufferLock = new();
    private readonly object _stateLock = new();

    private SerialPort? _port;
    private CancellationTokenSource? _cts;
    private Channel<byte[]>? _receiveChannel;
    private Task? _receiveTask;
    private Task? _parseTask;
    private volatile bool _closeRequested;
    private volatile bool _isClosing;
    private bool _disposed;
    private SerialPortClientState _state = SerialPortClientState.Closed;

    public DefaultSerialPortClient(
        SerialPortClientOptions options,
        ISerialFrameParser? frameParser = null,
        ISerialPortLogger? logger = null)
    {
        options.Validate();
        _options = options;
        _frameParser = frameParser ?? new Aa55FrameParser();
        _logger = logger ?? NullSerialPortLogger.Instance;
    }

    public bool IsOpen => !_isClosing && _port?.IsOpen == true;

    public SerialPortClientState State
    {
        get
        {
            lock (_stateLock)
            {
                return _state;
            }
        }
    }

    public event EventHandler<SerialPortStateChangedEventArgs>? StateChanged;

    public event EventHandler<SerialPortDataReceivedEventArgs>? DataReceived;

    public event EventHandler<SerialPortFrameReceivedEventArgs>? FrameReceived;

    public event EventHandler<SerialPortErrorEventArgs>? ErrorOccurred;

    public async Task OpenAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_port?.IsOpen == true)
            {
                throw new InvalidOperationException("Serial port is already open.");
            }

            _closeRequested = false;
            _isClosing = false;
            ChangeState(SerialPortClientState.Opening);

            SerialPort port = CreatePort();
            CancellationTokenSource cts = new();
            Channel<byte[]> channel = CreateReceiveChannel();

            try
            {
                port.Open();
                _port = port;
                _cts = cts;
                _receiveChannel = channel;
                _receiveTask = ReceiveLoopAsync(port, channel.Writer, cts.Token);
                _parseTask = ParseLoopAsync(channel.Reader, cts.Token);
                ChangeState(SerialPortClientState.Open);
                _logger.Info($"Serial port {_options.PortName} opened.");
            }
            catch
            {
                cts.Dispose();
                port.Dispose();
                _port = null;
                _cts = null;
                _receiveChannel = null;
                ChangeState(SerialPortClientState.Faulted);
                throw;
            }
        }
        catch (Exception ex)
        {
            RaiseError(ex, "open");
            throw;
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _closeRequested = true;
            await CloseCoreAsync(changeClosedState: true).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        if (data.IsEmpty)
        {
            throw new ArgumentException("Send data cannot be empty.", nameof(data));
        }

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SerialPort? port = _port;
            if (_isClosing || port?.IsOpen != true)
            {
                throw new InvalidOperationException("Serial port is not open.");
            }

            using CancellationTokenSource timeoutCts = CreateTimeoutToken(cancellationToken);
            await port.BaseStream.WriteAsync(data, timeoutCts.Token).ConfigureAwait(false);
            await port.BaseStream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
            _logger.Info($"Sent {data.Length} byte(s) to {_options.PortName}.");
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            TimeoutException timeoutException = new(
                $"Timed out sending serial data after {_options.OperationTimeout.TotalMilliseconds:N0} ms.",
                ex);
            RaiseError(timeoutException, "send");
            throw timeoutException;
        }
        catch (Exception ex) when (IsCommunicationFailure(ex))
        {
            RaiseError(ex, "send");
            _ = HandleConnectionLostAsync(ex);
            throw;
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async Task<byte[]> ReceiveAsync(
        int maxCount,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        if (maxCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxCount));
        }

        using CancellationTokenSource timeoutCts = CreateTimeoutToken(cancellationToken, timeout);
        while (true)
        {
            byte[]? data = TryReadFromBuffer(maxCount);
            if (data is not null)
            {
                return data;
            }

            try
            {
                await _bufferSignal.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"Timed out waiting for serial data after {(timeout ?? _options.OperationTimeout).TotalMilliseconds:N0} ms.");
            }
        }
    }

    public void ClearReceiveBuffer()
    {
        lock (_bufferLock)
        {
            _receiveBuffer.Clear();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        await CloseAsync().ConfigureAwait(false);
        _disposed = true;
        ChangeState(SerialPortClientState.Disposed);
        _lifecycleLock.Dispose();
        _sendLock.Dispose();
        _bufferSignal.Dispose();
    }

    private SerialPort CreatePort()
    {
        return new SerialPort
        {
            PortName = _options.PortName,
            BaudRate = _options.BaudRate,
            DataBits = _options.DataBits,
            StopBits = _options.StopBits,
            Parity = _options.Parity,
            Handshake = _options.Handshake,
            DtrEnable = _options.DtrEnable,
            RtsEnable = _options.RtsEnable,
            ReadTimeout = (int)_options.OperationTimeout.TotalMilliseconds,
            WriteTimeout = (int)_options.OperationTimeout.TotalMilliseconds,
            ReadBufferSize = _options.DriverReadBufferSize,
            WriteBufferSize = _options.DriverWriteBufferSize
        };
    }

    private static Channel<byte[]> CreateReceiveChannel()
    {
        return Channel.CreateUnbounded<byte[]>(
            new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = true
            });
    }

    private async Task ReceiveLoopAsync(
        SerialPort port,
        ChannelWriter<byte[]> writer,
        CancellationToken token)
    {
        byte[] buffer = new byte[_options.ReadChunkSize];

        try
        {
            while (!token.IsCancellationRequested)
            {
                int count = await port.BaseStream
                    .ReadAsync(buffer.AsMemory(0, buffer.Length), token)
                    .ConfigureAwait(false);

                if (count <= 0)
                {
                    continue;
                }

                byte[] block = buffer.AsSpan(0, count).ToArray();
                AppendToReceiveBuffer(block);
                RaiseDataReceived(block);
                await writer.WriteAsync(block, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (token.IsCancellationRequested || _isClosing)
        {
        }
        catch (Exception ex) when (IsCommunicationFailure(ex))
        {
            RaiseError(ex, "receive");
            _ = HandleConnectionLostAsync(ex);
        }
        catch (Exception ex)
        {
            RaiseError(ex, "receive");
        }
        finally
        {
            writer.TryComplete();
        }
    }

    private async Task ParseLoopAsync(ChannelReader<byte[]> reader, CancellationToken token)
    {
        List<byte> cache = new(capacity: Math.Min(_options.MaxFrameCacheLength, 4096));

        try
        {
            await foreach (byte[] block in reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                cache.AddRange(block);

                if (cache.Count > _options.MaxFrameCacheLength)
                {
                    int removeCount = cache.Count - _options.MaxFrameCacheLength;
                    cache.RemoveRange(0, removeCount);
                    _logger.Warning($"Frame cache exceeded {_options.MaxFrameCacheLength} byte(s), discarded {removeCount} old byte(s).");
                }

                while (_frameParser.TryExtractFrame(cache, out byte[] frame))
                {
                    RaiseFrameReceived(frame);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            RaiseError(ex, "parse");
        }
    }

    private async Task CloseCoreAsync(bool changeClosedState)
    {
        SerialPort? port = _port;
        CancellationTokenSource? cts = _cts;
        Task receiveTask = _receiveTask ?? Task.CompletedTask;
        Task parseTask = _parseTask ?? Task.CompletedTask;

        if (port is null && cts is null)
        {
            if (changeClosedState)
            {
                ChangeState(SerialPortClientState.Closed);
            }

            return;
        }

        _isClosing = true;
        ChangeState(SerialPortClientState.Closing);

        cts?.Cancel();
        InterruptBaseStream(port);

        Task workers = Task.WhenAll(receiveTask, parseTask);
        Task completed = await Task.WhenAny(workers, Task.Delay(_options.CloseTimeout)).ConfigureAwait(false);
        if (completed == workers)
        {
            await ObserveWorkerCompletionAsync(workers).ConfigureAwait(false);
        }
        else
        {
            RaiseError(
                new TimeoutException($"Serial background workers did not stop within {_options.CloseTimeout.TotalMilliseconds:N0} ms."),
                "close");
        }

        DisposePort(port);
        cts?.Dispose();

        _port = null;
        _cts = null;
        _receiveChannel = null;
        _receiveTask = null;
        _parseTask = null;

        if (changeClosedState)
        {
            ChangeState(SerialPortClientState.Closed);
            _logger.Info($"Serial port {_options.PortName} closed.");
        }

        _isClosing = false;
    }

    private async Task HandleConnectionLostAsync(Exception exception)
    {
        if (_closeRequested || _isClosing || _disposed)
        {
            return;
        }

        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_closeRequested || _isClosing || _disposed)
            {
                return;
            }

            await CloseCoreAsync(changeClosedState: false).ConfigureAwait(false);

            if (!_options.AutoReconnect)
            {
                ChangeState(SerialPortClientState.Faulted, exception);
                return;
            }

            await ReconnectAsync(exception).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private async Task ReconnectAsync(Exception originalException)
    {
        ChangeState(SerialPortClientState.Reconnecting, originalException);
        int attempt = 0;

        while (!_closeRequested && !_disposed)
        {
            attempt++;
            if (_options.MaxReconnectAttempts > 0 && attempt > _options.MaxReconnectAttempts)
            {
                ChangeState(SerialPortClientState.Faulted, originalException);
                _logger.Error($"Reconnect failed after {_options.MaxReconnectAttempts} attempt(s).", originalException);
                return;
            }

            try
            {
                _logger.Warning($"Reconnecting {_options.PortName}, attempt {attempt}.", originalException);
                await Task.Delay(_options.ReconnectInterval).ConfigureAwait(false);

                SerialPort port = CreatePort();
                CancellationTokenSource cts = new();
                Channel<byte[]> channel = CreateReceiveChannel();

                port.Open();
                _isClosing = false;
                _port = port;
                _cts = cts;
                _receiveChannel = channel;
                _receiveTask = ReceiveLoopAsync(port, channel.Writer, cts.Token);
                _parseTask = ParseLoopAsync(channel.Reader, cts.Token);
                ChangeState(SerialPortClientState.Open);
                _logger.Info($"Serial port {_options.PortName} reconnected.");
                return;
            }
            catch (Exception ex)
            {
                originalException = ex;
                RaiseError(ex, "reconnect");
            }
        }
    }

    private void AppendToReceiveBuffer(byte[] data)
    {
        bool shouldSignal;

        lock (_bufferLock)
        {
            shouldSignal = _receiveBuffer.Count == 0;

            foreach (byte value in data)
            {
                if (_receiveBuffer.Count >= _options.ReceiveBufferCapacity)
                {
                    _receiveBuffer.Dequeue();
                }

                _receiveBuffer.Enqueue(value);
            }
        }

        if (shouldSignal && _bufferSignal.CurrentCount == 0)
        {
            _bufferSignal.Release();
        }
    }

    private byte[]? TryReadFromBuffer(int maxCount)
    {
        lock (_bufferLock)
        {
            if (_receiveBuffer.Count == 0)
            {
                return null;
            }

            int count = Math.Min(maxCount, _receiveBuffer.Count);
            byte[] data = new byte[count];
            for (int index = 0; index < count; index++)
            {
                data[index] = _receiveBuffer.Dequeue();
            }

            if (_receiveBuffer.Count > 0 && _bufferSignal.CurrentCount == 0)
            {
                _bufferSignal.Release();
            }

            return data;
        }
    }

    private CancellationTokenSource CreateTimeoutToken(
        CancellationToken cancellationToken,
        TimeSpan? timeout = null)
    {
        CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout ?? _options.OperationTimeout);
        return timeoutCts;
    }

    private void ChangeState(SerialPortClientState newState, Exception? exception = null)
    {
        SerialPortClientState oldState;
        lock (_stateLock)
        {
            if (_state == newState)
            {
                return;
            }

            oldState = _state;
            _state = newState;
        }

        StateChanged?.Invoke(this, new SerialPortStateChangedEventArgs(oldState, newState, exception));
    }

    private void RaiseDataReceived(byte[] data)
    {
        try
        {
            DataReceived?.Invoke(this, new SerialPortDataReceivedEventArgs(data, DateTimeOffset.Now));
        }
        catch (Exception ex)
        {
            RaiseError(ex, "data event");
        }
    }

    private void RaiseFrameReceived(byte[] frame)
    {
        try
        {
            FrameReceived?.Invoke(this, new SerialPortFrameReceivedEventArgs(frame, DateTimeOffset.Now));
        }
        catch (Exception ex)
        {
            RaiseError(ex, "frame event");
        }
    }

    private void RaiseError(Exception exception, string operation)
    {
        _logger.Error($"Serial port {_options.PortName} {operation} failed.", exception);
        ErrorOccurred?.Invoke(this, new SerialPortErrorEventArgs(exception, operation));
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private static async Task ObserveWorkerCompletionAsync(Task workers)
    {
        try
        {
            await workers.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static void InterruptBaseStream(SerialPort? port)
    {
        try
        {
            port?.BaseStream.Close();
        }
        catch
        {
        }
    }

    private static void DisposePort(SerialPort? port)
    {
        if (port is null)
        {
            return;
        }

        try
        {
            if (port.IsOpen)
            {
                port.Close();
            }
        }
        catch
        {
        }
        finally
        {
            port.Dispose();
        }
    }

    private static bool IsCommunicationFailure(Exception exception)
    {
        return exception is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ObjectDisposedException
            or TimeoutException;
    }
}
