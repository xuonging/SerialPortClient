namespace SerialPortClient;

public sealed class SerialPortStateChangedEventArgs : EventArgs
{
    public SerialPortStateChangedEventArgs(
        SerialPortClientState oldState,
        SerialPortClientState newState,
        Exception? exception = null)
    {
        OldState = oldState;
        NewState = newState;
        Exception = exception;
    }

    public SerialPortClientState OldState { get; }

    public SerialPortClientState NewState { get; }

    public Exception? Exception { get; }
}

public sealed class SerialPortDataReceivedEventArgs : EventArgs
{
    public SerialPortDataReceivedEventArgs(byte[] data, DateTimeOffset receivedAt)
    {
        Data = data;
        ReceivedAt = receivedAt;
    }

    public byte[] Data { get; }

    public DateTimeOffset ReceivedAt { get; }
}

public sealed class SerialPortFrameReceivedEventArgs : EventArgs
{
    public SerialPortFrameReceivedEventArgs(byte[] frame, DateTimeOffset receivedAt)
    {
        Frame = frame;
        ReceivedAt = receivedAt;
    }

    public byte[] Frame { get; }

    public DateTimeOffset ReceivedAt { get; }
}

public sealed class SerialPortErrorEventArgs : EventArgs
{
    public SerialPortErrorEventArgs(Exception exception, string operation)
    {
        Exception = exception;
        Operation = operation;
    }

    public Exception Exception { get; }

    public string Operation { get; }
}
