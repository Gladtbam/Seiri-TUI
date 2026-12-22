using System.Text.RegularExpressions;

namespace SeiriTUI.Services;

/// <summary>识别文件名中的字幕语言标识，并转换为标准代码。</summary>
public static partial class SubtitleLanguage
{
    private const string Suffix = "(?:中文)?(?:双语|雙語|双字|雙字)?(?:字幕|内嵌|內嵌|内封|內封|外挂|外掛)?";

    // 两种语言代码的组合，如 chs&jpn、jp_sc、chs&eng。sc 和 tc 太短，在前面时必须有连接符。
    private const string Join = "[&＆_+]";
    private const string Chs = $"(?:chs{Join}?|sc{Join})";
    private const string Cht = $"(?:cht{Join}?|tc{Join})";
    private const string Japanese = "(?:jpn?|jap?)";
    private const string English = "eng?";

    // 顺序即优先级：双语标识同时包含单语标识，必须先检查。"中英""中日"没有写明简繁。
    private const string Bilingual =
        $"(?<sj>jpsc|scjp|{Chs}{Japanese}|{Japanese}{Join}?(?:sc|chs)|(?:简|簡)日{Suffix})" +
        $"|(?<tj>jptc|tcjp|{Cht}{Japanese}|{Japanese}{Join}?(?:tc|cht)|繁日{Suffix})" +
        $"|(?<se>{Chs}{English}|{English}{Join}(?:sc|chs)|(?:简|簡)英{Suffix})" +
        $"|(?<te>{Cht}{English}|{English}{Join}(?:tc|cht)|繁英{Suffix})" +
        $"|(?<ce>中英{Suffix})|(?<cj>中日{Suffix})";

    /// <summary>双语标识对应的语言代码与标签。</summary>
    private static readonly (string Group, string Code, string Label)[] BilingualNames =
    [
        ("sj", "zh-Hans", "简日双语"), ("tj", "zh-Hant", "繁日雙語"),
        ("se", "zh-Hans", "简英双语"), ("te", "zh-Hant", "繁英雙語"),
        ("ce", "zh", "中英双语"), ("cj", "zh", "中日双语")
    ];

    private static readonly (string Group, string Code)[] LanguageNames =
    [
        ("sc", "zh-Hans"), ("tc", "zh-Hant"), ("en", "eng"), ("ja", "jpn"), ("zh", "zh"),
        ("ko", "kor"), ("ru", "rus"), ("es", "spa"), ("fr", "fre"), ("de", "ger"), ("it", "ita")
    ];

    private const string Common =
        $"(?<sc>chs|gb|sc|zh-(?:hans|cn|sg)|(?:简体|簡體|简中|簡中){Suffix})" +
        $"|(?<tc>cht|big5|tc|zh-(?:hant|tw|hk)|(?:繁体|繁體|正體|繁中){Suffix})" +
        "|(?<en>eng|en|english)" +
        "|(?<ja>jpn|jap|jp|ja|japanese|日本語)";

    // 这些短标识容易与标题中的普通单词混淆，只在文件名末尾识别。
    private const string TrailingOnly =
        "(?<zh>zh|chi|zho|中文|中字)|(?<ko>kor|kr|ko)|(?<ru>rus|ru)|(?<es>spa|es)|(?<fr>fre|fra|fr)|(?<de>ger|deu|de)|(?<it>ita|it)";

    private const string Before = @"(?<![\p{L}\p{N}])";
    private const string After = @"(?![\p{L}\p{N}])";
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex($"{Before}(?:{Bilingual}){After}", Options)]
    private static partial Regex BilingualAnywhere();

    [GeneratedRegex($"{Before}(?<sc>chs|gb|sc|zh-(?:hans|cn|sg)|(?:简体|簡體|简中|簡中){Suffix}){After}", Options)]
    private static partial Regex SimplifiedAnywhere();

    [GeneratedRegex($"{Before}(?<tc>cht|big5|tc|zh-(?:hant|tw|hk)|(?:繁体|繁體|正體|繁中){Suffix}){After}", Options)]
    private static partial Regex TraditionalAnywhere();

    [GeneratedRegex($"{Before}(?<en>eng|en|english){After}", Options)]
    private static partial Regex EnglishAnywhere();

    [GeneratedRegex($"{Before}(?<ja>jpn|jap|jp|ja|japanese|日本語){After}", Options)]
    private static partial Regex JapaneseAnywhere();

    // 末尾的语言标识，包括点号后缀 ".zh-Hans" 和括号形式 "[CHS]"。从右往左匹配，不必扫描整个文件名。
    [GeneratedRegex($@"(?:^|[\s._\-]+)(?:{Bilingual}|{Common})$|[._](?:{TrailingOnly})$|\s*[\[(]\s*(?:{Bilingual}|{Common}|{TrailingOnly})\s*[\])]$", Options | RegexOptions.RightToLeft)]
    private static partial Regex Trailing();

    /// <summary>内容完全是语言标识的括号，如 "[CHS]"、"(chs&amp;jp)"。</summary>
    [GeneratedRegex($@"[\[(]\s*(?:{Bilingual}|{Common}|{TrailingOnly})\s*[\])]", Options)]
    public static partial Regex Bracketed();

    // 播放器识别的字幕属性后缀，不属于语言，也不属于标题。
    [GeneratedRegex(@"[\s._\-]+(?:default|forced|sdh|cc)$", Options | RegexOptions.RightToLeft)]
    private static partial Regex TrailingFlag();

    public static (string? Code, string? BilingualLabel) Detect(string nameWithoutExtension)
    {
        string text = TrimFlags(nameWithoutExtension);
        if (Trailing().Match(text) is { Success: true } trailing) return Classify(trailing);

        ReadOnlySpan<Regex> rules = [BilingualAnywhere(), SimplifiedAnywhere(), TraditionalAnywhere(), EnglishAnywhere(), JapaneseAnywhere()];
        foreach (var rule in rules)
            if (rule.Match(text) is { Success: true } match) return Classify(match);
        return (null, null);
    }

    /// <summary>去掉末尾所有语言与字幕属性后缀，使外挂字幕与对应视频得到相同的主名。</summary>
    public static string TrimSuffixes(string nameWithoutExtension)
    {
        string text = nameWithoutExtension;
        while (true)
        {
            string next = TrimFlags(text);
            if (Trailing().Match(next) is { Success: true, Index: > 0 } match) next = next[..match.Index];
            if (next.Length == text.Length) return text;
            text = next;
        }
    }

    private static string TrimFlags(string text)
    {
        while (TrailingFlag().Match(text) is { Success: true } match) text = text[..match.Index];
        return text;
    }

    private static (string? Code, string? BilingualLabel) Classify(Match match)
    {
        foreach (var (group, code, label) in BilingualNames)
            if (match.Groups[group].Success) return (code, label);
        foreach (var (group, code) in LanguageNames)
            if (match.Groups[group].Success) return (code, null);
        return (null, null);
    }
}
