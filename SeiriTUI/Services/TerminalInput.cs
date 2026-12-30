using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace SeiriTUI.Services;

/// <summary>包住整个界面的运行过程，退出时丢弃晚到的终端输入，避免残留字符落进 shell。</summary>
/// <remarks>
/// 按键松开（kitty 键盘协议）、鼠标移动、点击和滚轮都由终端上报。程序退出时可能还有一些在路上，
/// 会被 shell 当成输入，通过 SSH 使用时尤其明显。界面关闭后终端不再产生新的上报，这时发送一次状态查询，
/// 终端按顺序处理，所以读到回应就说明之前的上报都已读完。
/// </remarks>
public sealed partial class TerminalInput : IDisposable
{
    /// <summary>从终端读取输入；返回读到的字节数，超时返回 0，终端已关闭返回 -1。</summary>
    public delegate int Reader(Span<byte> buffer, TimeSpan timeout);

    private const string CloseInterface = "\x1b[?1006l\x1b[?1003l\x1b[?1002l\x1b[?1000l\x1b[?25h";
    private const string StatusQuery = "\x1b[5n";
    private static ReadOnlySpan<byte> StatusReply => "\x1b[0n"u8;

    /// <summary>几乎所有终端都会回应状态查询；不回应时最多等这么久。</summary>
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(1);

    // 各系统的 termios 布局不同，这里只整块保存和恢复，不读取其中的字段；最大的不到 100 字节。
    private readonly byte[] _original = new byte[256];
    private readonly bool _active;

    // Windows 的代码页属于整个控制台窗口，不改回去的话，之后在同一个窗口里运行的其他程序可能显示乱码。
    private readonly Encoding _inputEncoding = Console.InputEncoding, _outputEncoding = Console.OutputEncoding;

    /// <summary>
    /// 在界面启动前关闭回显。Terminal.Gui 退出时会恢复到它启动时的状态，也就是仍然没有回显，
    /// 这样收尾期间到达的输入不会显示出来。
    /// </summary>
    public TerminalInput()
    {
        if (OperatingSystem.IsWindows() || Console.IsInputRedirected || Console.IsOutputRedirected) return;
        // .NET 在首次使用控制台时记下终端设置，并在进程退出时恢复，因此要先于下面的修改。
        _ = Console.Out;
        if (GetAttributes(0, _original) != 0) return;
        byte[] raw = [.. _original];
        MakeRaw(raw);
        _active = SetAttributes(0, 0, raw) == 0;
        // 未处理的异常会直接终止进程，不会执行 Dispose。
        AppDomain.CurrentDomain.UnhandledException += (_, _) => Restore();
    }

    private void Restore()
    {
        if (_active) _ = SetAttributes(0, 0, _original);
    }

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
        {
            RestoreWindowsConsole();
            return;
        }
        // 异常退出时界面可能没有正常关闭，这里再次关闭鼠标上报并显示光标。
        Console.Write(CloseInterface);
        if (!_active) return;
        Console.Write(StatusQuery);
        DiscardUntilReply(Read, ReplyTimeout);
        Restore();
    }

    /// <summary>
    /// 在 Windows 上，按键和鼠标都先进入控制台的输入缓冲区，清空即可，不需要询问终端。
    /// 这时 Terminal.Gui 已经还原了控制台模式，再输出转义序列会在旧版控制台里显示成乱码。
    /// </summary>
    private void RestoreWindowsConsole()
    {
        if (!Console.IsInputRedirected)
            while (Console.KeyAvailable) Console.ReadKey(intercept: true);
        Console.InputEncoding = _inputEncoding;
        Console.OutputEncoding = _outputEncoding;
    }

    /// <summary>丢弃输入，直到读到状态查询的回应、超时或终端关闭。</summary>
    /// <returns>是否读到了回应</returns>
    public static bool DiscardUntilReply(Reader read, TimeSpan timeout)
    {
        var elapsed = Stopwatch.StartNew();
        Span<byte> buffer = stackalloc byte[1024];
        int kept = 0; // 回应可能被拆成两次读到，保留上次末尾的几个字节
        while (timeout - elapsed.Elapsed is var remaining && remaining > TimeSpan.Zero)
        {
            int count = read(buffer[kept..], remaining);
            if (count < 0) return false;
            var data = buffer[..(kept + count)];
            if (data.IndexOf(StatusReply) >= 0) return true;
            kept = Math.Min(data.Length, StatusReply.Length - 1);
            data[^kept..].CopyTo(buffer);
        }
        return false;
    }

    private static int Read(Span<byte> buffer, TimeSpan timeout)
    {
        const short readable = 1;
        var request = new PollRequest { Descriptor = 0, Events = readable };
        // 小于 0 通常是被信号打断，由调用方在剩余时间内重试。
        if (Poll(ref request, 1, (int)Math.Ceiling(timeout.TotalMilliseconds)) <= 0) return 0;
        nint count = ReadDescriptor(0, buffer, (nuint)buffer.Length);
        return count > 0 ? (int)count : -1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PollRequest
    {
        public int Descriptor;
        public short Events;
        public short Results;
    }

    [LibraryImport("libc", EntryPoint = "tcgetattr")]
    private static partial int GetAttributes(int descriptor, Span<byte> attributes);

    [LibraryImport("libc", EntryPoint = "tcsetattr")]
    private static partial int SetAttributes(int descriptor, int when, ReadOnlySpan<byte> attributes);

    [LibraryImport("libc", EntryPoint = "cfmakeraw")]
    private static partial void MakeRaw(Span<byte> attributes);

    [LibraryImport("libc", EntryPoint = "poll")]
    private static partial int Poll(ref PollRequest requests, nuint count, int timeout);

    [LibraryImport("libc", EntryPoint = "read")]
    private static partial nint ReadDescriptor(int descriptor, Span<byte> buffer, nuint count);
}
