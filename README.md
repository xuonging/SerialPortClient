# Deadlock-safe SerialPortClient

基于“关闭串口不应卡死 UI”的思路实现的 .NET 8 串口封装库和 demo。

核心原则：

- 接收循环只负责从 `SerialPort.BaseStream` 尽快读出字节。
- 通过 `Channel<byte[]>` 把接收和协议解析解耦。
- 协议解析器负责处理半包、粘包和脏数据。
- 发送使用 `SemaphoreSlim` 串行化，避免多个业务并发写同一个串口。
- 关闭顺序固定：禁止新发送、取消后台任务、打断底层读、等待任务退出、关闭串口、释放资源。
- 上层 UI 收到事件后应使用 WinForms `BeginInvoke` 或 WPF `Dispatcher.BeginInvoke`，不要同步 `Invoke`。

## 项目结构

- `SerialPortClient`: 可复用封装库。
- `SerialPortClient.Demo`: 控制台 demo。

## 主要能力

- 打开、关闭串口
- 异步发送
- 异步接收
- 自动重连
- 接收缓冲
- 发送、接收和关闭超时控制
- 日志记录适配点
- 状态通知、原始数据块通知、完整帧通知、错误通知
- 可替换协议解析器

## 默认协议解析器

`Aa55FrameParser` 使用示例协议：

```text
AA 55 <length> <payload...> 0D 0A
```

示例完整帧：

```text
AA 55 03 01 02 03 0D 0A
```

实际项目可以实现 `ISerialFrameParser` 替换成 Modbus、扫码枪、仪表或自定义协议。

## 控制台 demo

```powershell
dotnet run --project SerialPortClient.Demo
```

demo 命令：

```text
send AA 55 03 01 02 03 0D 0A
recv
clear
close
open
exit
```

## 库代码示例

```csharp
using System.IO.Ports;
using SerialPortClient;

var options = new SerialPortClientOptions
{
    PortName = "COM3",
    BaudRate = 9600,
    DataBits = 8,
    StopBits = StopBits.One,
    Parity = Parity.None,
    Handshake = Handshake.None,
    DtrEnable = false,
    RtsEnable = false,
    OperationTimeout = TimeSpan.FromSeconds(3),
    CloseTimeout = TimeSpan.FromSeconds(2),
    AutoReconnect = true
};

await using ISerialPortClient client = new DefaultSerialPortClient(
    options,
    frameParser: new Aa55FrameParser());

client.StateChanged += (_, e) =>
{
    Console.WriteLine($"{e.OldState} -> {e.NewState}");
};

client.DataReceived += (_, e) =>
{
    Console.WriteLine($"RX block: {BitConverter.ToString(e.Data)}");
};

client.FrameReceived += (_, e) =>
{
    Console.WriteLine($"RX frame: {BitConverter.ToString(e.Frame)}");
};

client.ErrorOccurred += (_, e) =>
{
    Console.WriteLine($"{e.Operation}: {e.Exception.Message}");
};

await client.OpenAsync();
await client.SendAsync(new byte[] { 0xAA, 0x55, 0x01, 0x10, 0x0D, 0x0A });
await client.CloseAsync();
```

## WinForms UI 提醒

接收事件来自后台任务，不要在事件中同步 `Invoke`。推荐：

```csharp
private void SerialClient_FrameReceived(object? sender, SerialPortFrameReceivedEventArgs e)
{
    if (IsDisposed || !IsHandleCreated)
    {
        return;
    }

    BeginInvoke(() =>
    {
        txtLog.AppendText($"{DateTime.Now:HH:mm:ss.fff} {BitConverter.ToString(e.Frame)}{Environment.NewLine}");
    });
}
```

窗体关闭时建议先取消关闭，异步释放串口后再真正关闭窗体，避免 UI 销毁后后台事件还访问控件。
