using System.Text.RegularExpressions;

namespace SeiriTUI.Services;

/// <summary>识别文件名中的字幕语言标识，并转换为标准代码。</summary>
public static partial class SubtitleLanguage
{
    private const string Suffix = "(?:中文|中字|双语|雙語|多语|多語|双字|雙字|对白|對白|字幕|内嵌|內嵌|内封|內封|外挂|外掛)*";

    // ---------- 单语标识 ----------

    // 以下四种在文件名任意位置都识别。
    private const string Simplified =
        @"chs|(?<!en[-_])gb|sc|(?:zh|chi|zho|cmn)[-_](?:hans(?:[-_][a-z]{2})?|cn|sg|my)|simplified[\s._\-]chinese|chinese[\s._\-]*\(?simplified\)?" +
        $"|(?:简体|簡體|简中|簡中){Suffix}";
    private const string Traditional =
        @"cht|big5|tc|(?:zh|chi|zho|cmn)[-_](?:hant(?:[-_][a-z]{2})?|tw|hk|mo)|traditional[\s._\-]chinese|chinese[\s._\-]*\(?traditional\)?" +
        $"|(?:繁体|繁體|正體|繁中){Suffix}";
    private const string English = "(?:eng|en)(?:[-_](?:us|gb|uk|au|ca))?|english|(?:英文|英语|英語)(?:字幕)?";
    private const string Japanese = "jpn|jap|jp|ja(?:[-_]jp)?|japanese|日本語|(?:日文|日语|日語)(?:字幕)?";

    // 其余缩写容易与标题中的普通单词混淆（如 it、id、de），只在文件名末尾或单独的括号里识别。
    // 地区（pt-BR、es-419）和各语言的写法分开，放在最后只匹配一次。
    private const string TrailingOnly =
        "(?:(?<sc>cn|简|簡)|(?<tc>tw|hk|繁)|(?<zh>zh|chi|zho|chinese|中文(?:字幕)?|(?:[国國粤粵][语語])?中字)" +
        "|(?<ko>ko|kor|kr|korean|한국어|(?:韩文|韓文|韩语|韓語)(?:字幕)?)|(?<ru>ru|rus|russian)|(?<es>es|spa|spanish)" +
        "|(?<fr>fr|fre|fra|french)|(?<de>de|ger|deu|german)|(?<it>it|ita|italian)|(?<pt>pt|por|portuguese)" +
        "|(?<th>th|tha|thai)|(?<vi>vi|vie|vietnamese)|(?<ar>ar|ara|arabic)|(?<id>id|ind|indonesian)" +
        "|(?<ms>ms|msa|malay)|(?<hi>hin|hindi)|(?<tr>tr|tur|turkish)|(?<pl>pl|pol|polish)|(?<nl>nl|dut|nld|dutch)" +
        "|(?<sv>sv|swe|swedish)|(?<da>da|dan|danish)|(?<no>nb|nor|nob|norwegian)|(?<fi>fi|finnish)" +
        "|(?<cs>cs|cze|ces|czech)|(?<hu>hu|hun|hungarian)|(?<el>el|gre|ell|greek)|(?<he>he|heb|hebrew)" +
        "|(?<uk>uk|ukr|ukrainian)|(?<ro>ro|rum|ron|romanian))(?:[-_](?:[a-z]{2}|419))?";

    // fin 常表示"完结"，no 是普通单词，都不当作语言。代码与原有的 fre、ger 一致，取 ISO 639-2/B。
    private static readonly (string Group, string Code)[] LanguageNames =
    [
        ("sc", "zh-Hans"), ("tc", "zh-Hant"), ("en", "eng"), ("ja", "jpn"), ("zh", "zh"), ("both", "zh"),
        ("ko", "kor"), ("ru", "rus"), ("es", "spa"), ("fr", "fre"), ("de", "ger"), ("it", "ita"),
        ("pt", "por"), ("th", "tha"), ("vi", "vie"), ("ar", "ara"), ("id", "ind"), ("ms", "may"), ("hi", "hin"),
        ("tr", "tur"), ("pl", "pol"), ("nl", "dut"), ("sv", "swe"), ("da", "dan"), ("no", "nor"),
        ("fi", "fin"), ("cs", "cze"), ("hu", "hun"), ("el", "gre"), ("he", "heb"), ("uk", "ukr"), ("ro", "rum")
    ];

    // ---------- 双语标识 ----------

    // 两种语言代码的组合，如 chs&jpn、jp_sc、chs.eng。除 chs、cht 外都太短，在前面时必须有连接符。
    private const string Join = @"[&＆_+.\-]";
    private const string Hans = "zh[-_](?:hans|cn)";
    private const string Hant = "zh[-_](?:hant|tw|hk)";
    private const string Chs = $"(?:chs{Join}?|(?:sc|gb|cn|{Hans}){Join})";
    private const string Cht = $"(?:cht{Join}?|(?:tc|big5|{Hant}){Join})";
    private const string Zh = "(?:zh|chi?|zho)";
    private const string Ja = "(?:jpn?|jap?)";
    private const string En = "eng?"; // 后面不接 gb：en-GB 是英式英语

    private const string BilingualCode =
        $"(?<sj>jpsc|scjp|{Chs}{Ja}|{Ja}(?:{Join}?(?:sc|chs)|{Join}(?:gb|cn|{Hans})))" +
        $"|(?<tj>jptc|tcjp|{Cht}{Ja}|{Ja}(?:{Join}?(?:tc|cht)|{Join}(?:big5|{Hant})))" +
        $"|(?<se>{Chs}{En}|{En}{Join}(?:sc|chs|cn|{Hans}))" +
        $"|(?<te>{Cht}{En}|{En}{Join}(?:tc|cht|big5|{Hant}))" +
        $"|(?<both>(?:chs|sc|gb){Join}?(?:cht|tc|big5)|(?:cht|tc|big5){Join}?(?:chs|sc|gb))" +
        $"|(?<ce>{Zh}{Join}{En}|{En}{Join}{Zh})|(?<cj>{Zh}{Join}{Ja}|{Ja}{Join}{Zh}|jpch|chjp)";

    // 简日、简体&英文、中英双字。"中英""中日"没有写明简繁；"简繁日"两者都有，同样写成 zh。
    private const string Jian = $"(?:简|簡)(?:体|體|中)?(?:中文)?{Join}?";
    private const string Fan = $"繁(?:体|體|中)?(?:中文)?{Join}?";
    private const string Ri = "日(?:文|语|語)?";
    private const string Ying = "英(?:文|语|語)?";
    private const string Both = "(?:[简簡](?:(?:体|體|中)?[&＆/／、_+])?繁|繁(?:(?:体|體|中)?[&＆/／、_+])?[简簡])(?:体|體|中)?(?:中文)?";
    private const string BilingualChinese =
        $"(?:内封|內封|内嵌|內嵌|外挂|外掛)?(?:(?<cj>{Both}{Ri})|(?<ce>{Both}{Ying})|(?<both>{Both})" +
        $"|(?<sj>{Jian}{Ri})|(?<tj>{Fan}{Ri})|(?<se>{Jian}{Ying})|(?<te>{Fan}{Ying})|(?<ce>中文?{Join}?{Ying})|(?<cj>中文?{Join}?{Ri})){Suffix}(?:mp4|mkv)?";

    /// <summary>双语标识对应的语言代码与标签。</summary>
    private static readonly (string Group, string Code, string Label)[] BilingualNames =
    [
        ("sj", "zh-Hans", "简日双语"), ("tj", "zh-Hant", "繁日雙語"),
        ("se", "zh-Hans", "简英双语"), ("te", "zh-Hant", "繁英雙語"),
        ("ce", "zh", "中英双语"), ("cj", "zh", "中日双语")
    ];

    // ---------- 表达式 ----------

    // 顺序即优先级：双语标识同时包含单语标识，必须先检查。
    private const string Common =
        $"{BilingualCode}|{BilingualChinese}|(?<sc>{Simplified})|(?<tc>{Traditional})|(?<en>{English})|(?<ja>{Japanese})";

    private const string Before = @"(?<![\p{L}\p{N}])";
    private const string After = @"(?![\p{L}\p{N}])";
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // 中文标识前面可以直接是字母或数字（BD中英双字、1080P中英字幕），但不能是汉字或假名。
    [GeneratedRegex($@"(?:{Before}(?:{BilingualCode})|(?<![\p{{IsCJKUnifiedIdeographs}}\p{{IsHiragana}}\p{{IsKatakana}}])(?:{BilingualChinese})){After}", Options)]
    private static partial Regex BilingualAnywhere();

    // 单独一个字只有在括号里才算：[简][720P]。
    [GeneratedRegex($@"{Before}(?<sc>{Simplified}){After}|(?<=[\[(])(?<sc>[简簡])(?=[\])])", Options)]
    private static partial Regex SimplifiedAnywhere();

    [GeneratedRegex($@"{Before}(?<tc>{Traditional}){After}|(?<=[\[(])(?<tc>繁)(?=[\])])", Options)]
    private static partial Regex TraditionalAnywhere();

    [GeneratedRegex($"{Before}(?<en>{English}){After}", Options)]
    private static partial Regex EnglishAnywhere();

    [GeneratedRegex($"{Before}(?<ja>{Japanese}){After}", Options)]
    private static partial Regex JapaneseAnywhere();

    // 夹在单集标题中间的小写 en、ja 是普通单词（Festival.Cultural.en.la.Nit），后面是技术标签时才算语言（en.1080p、en.WEBRip）。
    [GeneratedRegex(@"\G[\s._\-]+(?!(?:web|bd|blu|dvd|hd|tv|[xh]\.?26|hevc|avc|av1|aac|flac|opus|multi|dual|sub|dub|amzn|nf|cr)[a-z\-]*(?![a-z]))\p{L}", Options)]
    private static partial Regex FollowedByWord();

    // 末尾的语言标识，包括点号后缀 ".zh-Hans" 和括号形式 "[CHS]"。
    // 从右往左匹配，不必扫描整个文件名。
    [GeneratedRegex($@"(?:(?:^|[\s._\-]+)(?:{Common})|[._](?:{TrailingOnly})|\s*[\[(]\s*(?:{Common}|{TrailingOnly})\s*[\])])\z", Options | RegexOptions.RightToLeft)]
    private static partial Regex Trailing();

    /// <summary>内容完全是语言标识的括号，如 "[CHS]"、"(chs&amp;jp)"。</summary>
    [GeneratedRegex($@"[\[(]\s*(?:{Common}|{TrailingOnly})\s*[\])]", Options)]
    public static partial Regex Bracketed();

    // 播放器识别的字幕属性后缀，不属于语言，也不属于标题。hi（听障字幕）只有跟在语言代码后面才算。
    [GeneratedRegex(@"[\s._\-]+(?:default|forced|sdh|cc)\z|(?<=[._][a-z]{2,3}(?:-[a-z]{2,4})?)\.hi\z", Options | RegexOptions.RightToLeft)]
    private static partial Regex TrailingFlag();

    /// <param name="titleEnd">片名在这里结束。片名里的 ja、sc 等两个字母的缩写是普通单词（Kimi ja Nakya Dame Mitai、SC Freiburg）</param>
    public static (string? Code, string? BilingualLabel) Detect(string nameWithoutExtension, int titleEnd = 0)
    {
        string text = TrimFlags(nameWithoutExtension);
        if (Trailing().Match(text) is { Success: true } trailing)
        {
            var (code, label) = Classify(trailing);
            return (code, label ?? ReadLabelAtEnd(text[..trailing.Index]).BilingualLabel);
        }
        // 2.2.0 及以前的写法：视频名.zh-Hans.简日双语(字幕组)。视频名里也可能有语言标识，以末尾的为准。
        if (ReadLabelAtEnd(text) is { Code: not null } previous) return previous;

        ReadOnlySpan<Regex> rules = [BilingualAnywhere(), SimplifiedAnywhere(), TraditionalAnywhere(), EnglishAnywhere(), JapaneseAnywhere()];
        foreach (var rule in rules)
            foreach (Match match in rule.Matches(text))
                if (!IsWord(match)) return Classify(match);
        return (null, null);

        bool IsWord(Match match)
        {
            if (match.Length != 2 || !char.IsAsciiLetter(match.Value[0]) || (match.Index > 0 && text[match.Index - 1] is '[' or '(')) return false;
            // 紧接在片名后面的仍是语言：Movie.Name.en.1080p。
            int end = match.Index + match.Length;
            if (end < titleEnd && text.AsSpan(end, Math.Min(titleEnd, text.Length) - end).ContainsAnyExcept(" ._-")) return true;
            return match.Value is "en" or "ja" && FollowedByWord().IsMatch(text, end);
        }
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

    /// <summary>
    /// 本程序给双语字幕的命名是 视频名.简日双语(字幕组).zh-Hans.ass，标签在语言代码前面，字幕组可能没有。
    /// 只认完全相同的写法，别处的 [简日双语] 说的可能是视频的内嵌字幕。
    /// </summary>
    private static (string? Code, string? BilingualLabel) ReadLabelAtEnd(string text)
    {
        foreach (var (_, code, label) in BilingualNames)
            if (text.EndsWith($".{label}", StringComparison.Ordinal) || (text.EndsWith(')') && text.Contains($".{label}(", StringComparison.Ordinal))) return (code, label);
        return (null, null);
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
