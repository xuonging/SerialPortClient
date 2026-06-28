using System.IO.Ports;
using SerialPortClient;

Console.WriteLine("Deadlock-safe SerialPort demo");
Console.WriteLine("Default frame protocol: AA 55 <length> <payload> 0D 0A");
Console.WriteLine();

string portName = ReadText("Port name", "COM3");
int baudRate = ReadInt("Baud rate", 9600);

var options = new SerialPortClientOptions
{
    PortName = portName,
    BaudRate = baudRate,
    DataBits = 8,
    StopBits = StopBits.One,
    Parity = Parity.None,
    Handshake = Handshake.None,
    DtrEnable = false,
    RtsEnable = false,
    OperationTimeout = TimeSpan.FromSeconds(3),
    CloseTimeout = TimeSpan.FromSeconds(2),
    AutoReconnect = true,
    ReconnectInterval = TimeSpan.FromSeconds(2)
};

await using ISerialPortClient client = new DefaultSerialPortClient(
    options,
    frameParser: new Aa55FrameParser(),
    logger: new ConsoleSerialPortLogger());

client.StateChanged += (_, e) =>
{
    Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] STATE {e.OldState} -> {e.NewState}");
};

client.DataReceived += (_, e) =>
{
    Console.WriteLine($"[{e.ReceivedAt:HH:mm:ss.fff}] RX BLOCK {ToHex(e.Data)}");
};

client.FrameReceived += (_, e) =>
{
    Console.WriteLine($"[{e.ReceivedAt:HH:mm:ss.fff}] RX FRAME {ToHex(e.Frame)}");
};

client.ErrorOccurred += (_, e) =>
{
    Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] ERROR {e.Operation}: {e.Exception.Message}");
};

try
{
    await client.OpenAsync();
}
catch (Exception ex)
{
    Console.WriteLine($"Open failed: {ex.Message}");
    return;
}

Console.WriteLine();
Console.WriteLine("Commands:");
Console.WriteLine("  send <hex>   Example: send AA 55 03 01 02 03 0D 0A");
Console.WriteLine("  recv         Read bytes from receive buffer with 2s timeout");
Console.WriteLine("  clear        Clear receive buffer");
Console.WriteLine("  close        Close serial port");
Console.WriteLine("  open         Reopen serial port");
Console.WriteLine("  exit         Close and exit");
Console.WriteLine();

while (true)
{
    Console.Write("> ");
    string? line = Console.ReadLine();
    if (line is null)
    {
        break;
    }

    string command = line.Trim();
    if (command.Length == 0)
    {
        continue;
    }

    if (command.Equals("exit", StringComparison.OrdinalIgnoreCase))
    {
        break;
    }

    if (command.Equals("open", StringComparison.OrdinalIgnoreCase))
    {
        await RunCommandAsync(() => client.OpenAsync());
        continue;
    }

    if (command.Equals("close", StringComparison.OrdinalIgnoreCase))
    {
        await RunCommandAsync(() => client.CloseAsync());
        continue;
    }

    if (command.Equals("clear", StringComparison.OrdinalIgnoreCase))
    {
        client.ClearReceiveBuffer();
        Console.WriteLine("Receive buffer cleared.");
        continue;
    }

    if (command.Equals("recv", StringComparison.OrdinalIgnoreCase))
    {
        await RunCommandAsync(async () =>
        {
            byte[] data = await client.ReceiveAsync(1024, TimeSpan.FromSeconds(2));
            Console.WriteLine($"BUFFER {ToHex(data)}");
        });
        continue;
    }

    if (command.StartsWith("send ", StringComparison.OrdinalIgnoreCase))
    {
        await RunCommandAsync(async () =>
        {
            byte[] data = ParseHex(command[5..]);
            await client.SendAsync(data);
            Console.WriteLine($"TX {ToHex(data)}");
        });
        continue;
    }

    Console.WriteLine("Unknown command.");
}

await client.CloseAsync();

static string ReadText(string name, string defaultValue)
{
    Console.Write($"{name} [{defaultValue}]: ");
    string? value = Console.ReadLine();
    return string.IsNullOrWhiteSpace(value) ? defaultValue : value.Trim();
}

static int ReadInt(string name, int defaultValue)
{
    Console.Write($"{name} [{defaultValue}]: ");
    string? value = Console.ReadLine();
    return int.TryParse(value, out int result) ? result : defaultValue;
}

static async Task RunCommandAsync(Func<Task> action)
{
    try
    {
        await action();
    }
    catch (Exception ex)
    {
        Console.WriteLine(ex.Message);
    }
}

static byte[] ParseHex(string text)
{
    string[] parts = text
        .Replace(",", " ", StringComparison.Ordinal)
        .Replace("-", " ", StringComparison.Ordinal)
        .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    if (parts.Length == 0)
    {
        throw new ArgumentException("Hex payload is empty.");
    }

    byte[] data = new byte[parts.Length];
    for (int index = 0; index < parts.Length; index++)
    {
        data[index] = Convert.ToByte(parts[index], 16);
    }

    return data;
}

static string ToHex(byte[] data)
{
    return BitConverter.ToString(data).Replace("-", " ", StringComparison.Ordinal);
}

public sealed class ConsoleSerialPortLogger : ISerialPortLogger
{
    public void Info(string message)
    {
        Console.WriteLine($"[INFO] {message}");
    }

    public void Warning(string message, Exception? exception = null)
    {
        Console.WriteLine($"[WARN] {message} {exception?.Message}");
    }

    public void Error(string message, Exception exception)
    {
        Console.WriteLine($"[ERROR] {message} {exception.Message}");
    }
}
