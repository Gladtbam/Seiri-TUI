using FluentAssertions;
using SeiriTUI.Services;
using System.Text;

namespace SeiriTUI.Tests;

public class TerminalInputTests
{
    /// <summary>依次返回给定的几段输入，读完后表现为超时或终端关闭。</summary>
    private static TerminalInput.Reader Input(string[] chunks, List<string> read, bool closed = false) => (buffer, timeout) =>
    {
        if (read.Count == chunks.Length)
        {
            if (closed) return -1;
            Thread.Sleep(timeout);
            return 0;
        }
        read.Add(chunks[read.Count]);
        return Encoding.ASCII.GetBytes(read[^1], buffer);
    };

    [Theory]
    [InlineData("\x1b[0n")]
    [InlineData("\x1b[113;133:3u\x1b[57442;129:3u\x1b[0n")] // 松开 Ctrl+Q
    [InlineData("\x1b[<35;40;10M\x1b[<0;40;10M\x1b[<0;40;10m", "\x1b[<65;40;10M\x1b[0n")] // 移动、点击、滚轮
    [InlineData("\x1b[B\x1b[B\x1b", "[", "0", "n")] // 滚轮转成的方向键，回应被拆开
    [InlineData("\x1b[<65;40;10M\x1b[0", "n")]
    public void DiscardsEverythingUpToTheReply(params string[] chunks)
    {
        List<string> read = [];
        TerminalInput.DiscardUntilReply(Input([.. chunks, "ls\r"], read), TimeSpan.FromSeconds(5)).Should().BeTrue();
        read.Should().Equal(chunks, "回应之后的输入属于 shell");
    }

    [Fact]
    public void GivesUpWhenTheTerminalDoesNotReply()
    {
        TerminalInput.DiscardUntilReply(Input(["\x1b[<35;40;10M"], []), TimeSpan.FromMilliseconds(50)).Should().BeFalse();
    }

    [Fact]
    public void StopsImmediatelyWhenTheTerminalIsClosed()
    {
        TerminalInput.DiscardUntilReply(Input([], [], closed: true), TimeSpan.FromMinutes(5)).Should().BeFalse();
    }
}
