namespace SerialPortClient;

public enum SerialPortClientState
{
    Closed,
    Opening,
    Open,
    Closing,
    Reconnecting,
    Faulted,
    Disposed
}
