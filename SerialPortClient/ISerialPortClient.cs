namespace SerialPortClient;

public interface ISerialPortClient : IAsyncDisposable
{
    bool IsOpen { get; }

    SerialPortClientState State { get; }

    event EventHandler<SerialPortStateChangedEventArgs>? StateChanged;

    event EventHandler<SerialPortDataReceivedEventArgs>? DataReceived;

    event EventHandler<SerialPortFrameReceivedEventArgs>? FrameReceived;

    event EventHandler<SerialPortErrorEventArgs>? ErrorOccurred;

    Task OpenAsync(CancellationToken cancellationToken = default);

    Task CloseAsync(CancellationToken cancellationToken = default);

    Task SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);

    Task<byte[]> ReceiveAsync(
        int maxCount,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default);

    void ClearReceiveBuffer();
}
