using System.Text;

namespace SeiriTUI.Services;

/// <summary>
/// 判断旧式压缩包中文件名的编码。zip 和早期的 rar 可以不写明编码，在中文 Windows 上打包时通常是 GBK，
/// 直接按 UTF-8 显示会变成乱码，季、集和语言就都识别不出来了。
/// </summary>
public static class LegacyEncoding
{
    static LegacyEncoding() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>同一个压缩包里的文件名使用同一种编码，因此合在一起判断，比逐个判断可靠。</summary>
    public static Encoding Detect(IReadOnlyCollection<byte[]> names)
    {
        var utf8 = Strict("utf-8");
        if (CanDecode(utf8, names)) return utf8;
        // 简体中文的两个字节都不小于 A1；Big5 约四成汉字、日文假名的字节都不满足，很快就能排除。
        if (names.All(name => Pairs(name, lead => lead >= 0xA1).All(pair => pair is { Lead: <= 0xF7, Trail: >= 0xA1 and <= 0xFE }))) return Get("gb18030");
        if (LooksLikeShiftJis(names)) return Get("shift_jis");
        if (LooksLikeBig5(names)) return Get("big5");
        return Get("gb18030");
    }

    /// <summary>有假名，并且没有半角片假名。后者很少用在文件名里，却是把中文误当成日文时的典型结果。</summary>
    private static bool LooksLikeShiftJis(IReadOnlyCollection<byte[]> names)
    {
        var pairs = names.SelectMany(name => Pairs(name, lead => lead is (>= 0x81 and <= 0x9F) or >= 0xE0)).ToList();
        return pairs.Any(pair => pair is { Lead: 0x82, Trail: >= 0x9F and <= 0xF1 } or { Lead: 0x83, Trail: >= 0x40 and <= 0x96 })
            && pairs.All(pair => pair.Trail >= 0x40)
            && CanDecode(Strict("shift_jis"), names);
    }

    /// <summary>常用字集中在 A4–C6 区；GBK 中的繁体字解释成 Big5 时多半落在这个范围之外。</summary>
    private static bool LooksLikeBig5(IReadOnlyCollection<byte[]> names)
    {
        var pairs = names.SelectMany(name => Pairs(name, lead => lead >= 0x81)).ToList();
        return pairs.All(pair => pair is { Lead: >= 0xA1 and <= 0xF9, Trail: (>= 0x40 and <= 0x7E) or (>= 0xA1 and <= 0xFE) })
            && pairs.Count(pair => pair.Lead <= 0xC6) >= pairs.Count * 0.8
            && CanDecode(Strict("big5"), names);
    }

    /// <summary>按双字节编码拆分。不是首字节的高位字节单独返回，其 Trail 为 0。</summary>
    private static IEnumerable<(byte Lead, byte Trail)> Pairs(byte[] name, Func<byte, bool> isLead)
    {
        for (int i = 0; i < name.Length; i++)
        {
            if (name[i] < 0x80) continue;
            if (isLead(name[i]) && i + 1 < name.Length) yield return (name[i], name[++i]);
            else yield return (name[i], 0);
        }
    }

    private static bool CanDecode(Encoding strict, IEnumerable<byte[]> names)
    {
        try
        {
            foreach (byte[] name in names) strict.GetCharCount(name);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static Encoding Get(string name) => Encoding.GetEncoding(name);

    private static Encoding Strict(string name) => Encoding.GetEncoding(name, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
}
