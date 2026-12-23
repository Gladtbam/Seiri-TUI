using System.Text;
using System.Text.RegularExpressions;

namespace SeiriTUI.Services;

/// <summary>
/// 检查压缩包里的“字幕”是否真的是字幕。扩展名可以随意填写，程序、脚本或指向别处的链接都能伪装成 .ass，
/// 因此只有内容符合字幕格式时才写入磁盘。这不是杀毒，不能发现针对播放器漏洞的特制字幕。
/// </summary>
public static partial class SubtitleContent
{
    /// <summary>检查时需要的开头部分的大小。字幕的标志都在开头，不需要更多。</summary>
    public const int HeadSize = 64 << 10;

    // ASS 的段落标题、SRT 和 VTT 的时间轴。
    [GeneratedRegex(@"\[Script Info\]|\[Events\]|^Dialogue:|\d\s*-->\s*\d|\A.{0,3}WEBVTT",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex TextMarker();

    /// <summary>开头是否符合该扩展名的字幕格式。</summary>
    public static bool IsSubtitle(string extension, ReadOnlySpan<byte> head)
    {
        // 图形字幕（PGS）的每一段都以 "PG" 开头。
        if (extension.Equals(".sup", StringComparison.OrdinalIgnoreCase)) return head.StartsWith("PG"u8);
        if (HasBinaryData(head, head)) return false;
        // 标志都是 ASCII 字符，在 UTF-8、GBK、Big5 和 Shift-JIS 中写法相同，不需要判断具体编码。
        var encoding = head.StartsWith(Encoding.Unicode.Preamble) ? Encoding.Unicode
            : head.StartsWith(Encoding.BigEndianUnicode.Preamble) ? Encoding.BigEndianUnicode : Encoding.Latin1;
        return TextMarker().IsMatch(encoding.GetString(head[..Math.Min(head.Length, HeadSize)]));
    }

    /// <summary>文本字幕中是否混有二进制数据。文本里不会有零字节，只有 UTF-16 例外，它在开头有标记。</summary>
    public static bool HasBinaryData(ReadOnlySpan<byte> head, ReadOnlySpan<byte> data)
        => !head.StartsWith(Encoding.Unicode.Preamble) && !head.StartsWith(Encoding.BigEndianUnicode.Preamble) && data.Contains((byte)0);
}
