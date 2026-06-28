namespace SerialPortClient;

public interface ISerialPortLogger
{
    void Info(string message);

    void Warning(string message, Exception? exception = null);

    void Error(string message, Exception exception);
}

public sealed class NullSerialPortLogger : ISerialPortLogger
{
    public static NullSerialPortLogger Instance { get; } = new();

    private NullSerialPortLogger()
    {
    }

    public void Info(string message)
    {
    }

    public void Warning(string message, Exception? exception = null)
    {
    }

    public void Error(string message, Exception exception)
    {
    }
}
