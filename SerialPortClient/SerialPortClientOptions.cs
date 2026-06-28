using System.IO.Ports;

namespace SerialPortClient;

public sealed class SerialPortClientOptions
{
    public required string PortName { get; init; }

    public int BaudRate { get; init; } = 9600;

    public Parity Parity { get; init; } = Parity.None;

    public int DataBits { get; init; } = 8;

    public StopBits StopBits { get; init; } = StopBits.One;

    public Handshake Handshake { get; init; } = Handshake.None;

    public bool DtrEnable { get; init; }

    public bool RtsEnable { get; init; }

    public TimeSpan OperationTimeout { get; init; } = TimeSpan.FromSeconds(3);

    public TimeSpan CloseTimeout { get; init; } = TimeSpan.FromSeconds(2);

    public bool AutoReconnect { get; init; } = true;

    public TimeSpan ReconnectInterval { get; init; } = TimeSpan.FromSeconds(2);

    public int MaxReconnectAttempts { get; init; } = 0;

    public int ReceiveBufferCapacity { get; init; } = 64 * 1024;

    public int ReadChunkSize { get; init; } = 1024;

    public int DriverReadBufferSize { get; init; } = 4096;

    public int DriverWriteBufferSize { get; init; } = 4096;

    public int MaxFrameCacheLength { get; init; } = 64 * 1024;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(PortName))
        {
            throw new ArgumentException("PortName cannot be empty.", nameof(PortName));
        }

        if (BaudRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(BaudRate), "BaudRate must be greater than zero.");
        }

        if (DataBits is < 5 or > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(DataBits), "DataBits must be between 5 and 8.");
        }

        if (OperationTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(OperationTimeout), "OperationTimeout must be positive.");
        }

        if (CloseTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(CloseTimeout), "CloseTimeout must be positive.");
        }

        if (ReconnectInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ReconnectInterval), "ReconnectInterval must be positive.");
        }

        if (MaxReconnectAttempts < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxReconnectAttempts), "Use 0 for unlimited attempts.");
        }

        if (ReceiveBufferCapacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ReceiveBufferCapacity));
        }

        if (ReadChunkSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ReadChunkSize));
        }

        if (MaxFrameCacheLength <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxFrameCacheLength));
        }
    }
}
