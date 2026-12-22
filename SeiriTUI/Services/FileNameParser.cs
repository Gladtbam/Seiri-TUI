using SeiriTUI.Models;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SeiriTUI.Services;

/// <param name="MovieTitle">按电影理解时的片名，不会把末尾数字当作集数截掉</param>
public sealed record ParsedName(MediaTags Tags, string? MovieTitle);

/// <summary>
/// 从文件名提取命名参数。
/// <para>
/// 先识别分辨率、编码等技术标签并把它们从工作文本中遮盖掉（长度不变，下标仍与原文对应），再查找季集标记。
/// 这样 1080p、H.264、5.1 中的数字不会被误认为集数，技术标签也不会混入标题或发布组。
/// </para>
/// </summary>
public static partial class FileNameParser
{
    private const char Mask = '\u0001';
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Before = "(?<![a-z0-9])";
    private const string After = "(?![a-z0-9])";
    private const string ChineseDigits = "[一二三四五六七八九十百零〇两]{1,5}";

    // ---------- 技术标签 ----------

    [GeneratedRegex($@"{Before}(?:(?<width>\d{{3,4}})x(?<height>\d{{3,4}})|(?<h>4320|2160|1440|1080|720|576|480)[pi]|(?<k>[48]k)){After}", Options)]
    private static partial Regex ResolutionRegex();

    [GeneratedRegex($@"{Before}(?:(?<bdrip>bd-?rip)|(?<bd>blu-?ray|bd-?remux|bd)|(?<webdl>web-?dl)|(?<webrip>web-?rip)|(?<hdtv>hdtv(?:rip)?)|(?<tvrip>tv-?rip)|(?<dvdrip>dvd-?rip)|(?<dvd>dvd)){After}", Options)]
    private static partial Regex QualityRegex();

    // 单独的 WEB（Scene 命名里指 WEB-DL）也可能是标题里的单词，如 Charlotte's Web，所以只在标题之后查找，
    // 并且要求全大写，或紧跟在其他技术标签后面。
    [GeneratedRegex(@"(?<![a-zA-Z0-9])(?<webdl>WEB|(?<=\u0001[\s._\-](?:[a-zA-Z0-9]{2,5}[\s._\-])?)[wW]eb)(?![a-zA-Z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex BareWebRegex();

    [GeneratedRegex($@"{Before}(?:(?<x265>[xh]\.?265|hevc)|(?<x264>[xh]\.?264|avc)|(?<av1>av1)|(?<vp9>vp-?9)){After}", Options)]
    private static partial Regex VideoCodecRegex();

    [GeneratedRegex($@"{Before}(?:(?<bits>8|10|12)-?bits?|(?:yuv)?4[024]{{2}}p(?<bits>8|10|12)|(?<x265>ma10p|main10)|(?<x264>hi10p|high10)|p(?<bits>8|10)){After}", Options)]
    private static partial Regex BitDepthRegex();

    // 音频编码后常直接跟声道数，如 AAC2.0、DDP5.1，所以末尾只排除字母。
    [GeneratedRegex($@"{Before}(?:(?<eac3>e-?ac-?3|ddp|dd\+)|(?<ac3>ac-?3)|(?<truehd>truehd)|(?<dts>dts(?:-hd)?(?:[\s.]?ma)?)|(?<flac>flac)|(?<aac>aac)|(?<opus>opus)|(?<mp3>mp3)|(?<vorbis>vorbis)|(?<pcm>l?pcm))(?:x\d+)?(?![a-z])", Options)]
    private static partial Regex AudioCodecRegex();

    [GeneratedRegex(@"(?<!\d|\d\.)(?:7\.1|6\.1|5\.1|2\.1|2\.0)(?!\d|\.\d)", Options)]
    private static partial Regex AudioChannelRegex();

    // 没有对应命名参数、但同样不属于标题的内容：CRC 校验码、内封字幕数量、容器名。
    [GeneratedRegex($@"\[[0-9a-f]{{8}}\]|{Before}(?:srt|ass|pgs|sub)x\d+{After}|\[(?:mp4|mkv|ass|srt|v\d|fin|end)\]", Options)]
    private static partial Regex NoiseRegex();

    // ---------- 季集标记 ----------

    // S01E02、S01E01-E03、S01E01E02E03、S01E01-03。连写多集时 end 取最后一个。
    [GeneratedRegex($@"{Before}s(?<s>\d{{1,3}})[\s._\-]*ep?[\s._\-]*(?<e>\d{{1,4}})(?!\d)(?:v\d+)?(?:(?:\s*[-~]?\s*(?:s\d{{1,3}})?ep?(?<end>\d{{1,4}})(?!\d))+|[-~](?<end>\d{{1,4}}){After})?", Options)]
    private static partial Regex SeasonEpisodeRegex();

    [GeneratedRegex($@"{Before}(?<s>\d{{1,2}})x(?<e>\d{{2,3}}){After}", Options)]
    private static partial Regex CrossRegex();

    // E05、EP05、Episode 05，可带范围或连写多集（E01-E03、E01E02）
    [GeneratedRegex($@"{Before}(?:e|(?:episode|ep)[\s._\-]*)(?<e>\d{{1,4}})(?!\d)(?:v\d+)?(?:(?:ep?(?<end>\d{{1,4}})(?!\d))+|\s*[-~]\s*(?:episode|ep?)?[\s._]*(?<end>\d{{1,4}}){After})?", Options)]
    private static partial Regex EpisodeRegex();

    // 第5集、第1-3話、第十二话、第一至三集。排除"第一集团""第一回忆"等普通词语。
    [GeneratedRegex($@"第\s*(?<e>\d{{1,4}}|{ChineseDigits})\s*(?:[-~至到]\s*第?\s*(?<end>\d{{1,4}}|{ChineseDigits})\s*)?(?:[话話](?![剧劇])|集(?![团團合结結])|回(?![忆憶合归歸]))", Options)]
    private static partial Regex CjkEpisodeRegex();

    // OVA 3、SP01、Special - 02
    [GeneratedRegex($@"{Before}(?:ova|oad|sp|specials?)[\s._\-]*(?<e>\d{{1,3}})(?:v\d+)?{After}", Options)]
    private static partial Regex SpecialEpisodeRegex();

    // 不带集号的特别篇。sp/special 可能是普通单词，只有单独在括号里时才算。
    [GeneratedRegex($@"{Before}(?:ova|oad){After}|\[\s*(?:sp|specials?)\s*\]", Options)]
    private static partial Regex SpecialMarkerRegex();

    // " - 05"、" - 01-03"
    [GeneratedRegex(@"(?<=\s)-\s*(?<e>\d{1,4})(?:v\d+)?(?:[-~](?<end>\d{1,4})(?:v\d+)?)?(?=$|[\s\[\](_\u0001]|\.(?!\d))", Options)]
    private static partial Regex DashedNumberRegex();

    // [05]、[01-12]、[13 END]
    [GeneratedRegex(@"\[\s*(?<e>\d{1,4})(?:v\d+)?(?:\s*[-~]\s*(?<end>\d{1,4})(?:v\d+)?)?(?:[\s_\-]*(?:end|fin|完))?\s*\]", Options)]
    private static partial Regex BracketedNumberRegex();

    // 前后有分隔符的独立数字，排除 12.5 这样的小数
    [GeneratedRegex(@"(?<![^\s._\-\[(~])(?<!\d\.)(?<e>\d{1,4})(?:v\d+)?(?:[-~](?<end>\d{1,4})(?:v\d+)?)?(?![^\s._\-\])~\u0001])(?!\.\d)", Options)]
    private static partial Regex BareNumberRegex();

    // S2、Season 2、2nd Season、第2季、第二期
    [GeneratedRegex($@"{Before}(?:s|season[\s._\-]*)(?<s>\d{{1,3}}){After}|{Before}(?<s>\d{{1,2}})(?:st|nd|rd|th)[\s._]+season{After}|第\s*(?<s>\d{{1,3}}|{ChineseDigits})\s*[季期]", Options)]
    private static partial Regex SeasonRegex();

    // ---------- 标题与发布组 ----------

    [GeneratedRegex(@"^\s*\[([^\[\]]+)\]\s*(?:★[^★]*★)?")]
    private static partial Regex LeadingBracketRegex();

    [GeneratedRegex(@"\[([^\[\]]+)\]")]
    private static partial Regex BracketRegex();

    [GeneratedRegex(@"\[([^\[\]]+)\]$")]
    private static partial Regex TrailingBracketRegex();

    [GeneratedRegex(@"-([\p{L}\p{N}][\p{L}\p{N}&@_+ \-]*)$")]
    private static partial Regex TrailingDashGroupRegex();

    [GeneratedRegex(@"(?<!\d)\.|\.(?!\d)")]
    private static partial Regex SeparatorDotRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    public static ParsedName Parse(string fileName, MediaKind kind)
    {
        string original = Path.GetFileNameWithoutExtension(fileName);
        string name = NormalizeSymbols(original);
        string text = name;

        text = MaskAll(text, NoiseRegex(), out _);
        text = MaskAll(text, ResolutionRegex(), out var resolutions);
        text = MaskAll(text, QualityRegex(), out var qualities);
        text = MaskAll(text, VideoCodecRegex(), out var videoCodecs);
        text = MaskAll(text, BitDepthRegex(), out var bitDepths);
        text = MaskAll(text, AudioCodecRegex(), out var audioCodecs);
        text = MaskAll(text, AudioChannelRegex(), out var audioChannels);
        text = MaskAll(text, SubtitleLanguage.Bracketed(), out _);
        int contentEnd = text.Length;
        if (kind == MediaKind.Subtitle)
        {
            contentEnd = SubtitleLanguage.TrimSuffixes(text).Length;
            text = text[..contentEnd].PadRight(text.Length, Mask);
        }

        int techStart = FirstIndex(contentEnd, resolutions, qualities, videoCodecs, bitDepths, audioCodecs);

        // 开头的方括号是发布组，除非里面只有数字或技术标签。
        int start = 0;
        string? releaseGroup = null;
        var leading = LeadingBracketRegex().Match(text);
        if (leading.Success && HasLetter(leading.Groups[1].Value))
        {
            releaseGroup = Slice(name, leading.Groups[1]).Trim();
            start = leading.Length;
        }

        var marker = FindEpisode(text, start, techStart);
        var seasonMatch = SeasonRegex().Match(text, start);
        bool special = marker is { Kind: MarkerKind.Special };
        int? season = marker?.Season;
        int titleEnd = Math.Min(marker?.Index ?? techStart, FirstBracket(text, start));
        if (season is null && Number(seasonMatch.Groups["s"]) is { } separateSeason)
        {
            season = separateSeason;
            titleEnd = Math.Min(titleEnd, seasonMatch.Index);
        }
        if (season is null)
        {
            var specialMarker = SpecialMarkerRegex().Match(text, start);
            if (special || specialMarker.Success) season = 0;
            if (specialMarker.Success) titleEnd = Math.Min(titleEnd, specialMarker.Index);
        }

        string? title = CleanTitle(name, start, titleEnd) ?? FindBracketedTitle(name, text, start);
        string? movieTitle = CleanTitle(name, start, Math.Min(techStart, FirstBracket(text, start))) ?? title;

        if (qualities.Count == 0 && BareWebRegex().Match(text, titleEnd) is { Success: true } web)
        {
            qualities.Add(web);
            text = MaskMatches(text, qualities);
        }

        releaseGroup ??= FindTrailingGroup(name, text, titleEnd,
            LastEnd(resolutions, qualities, videoCodecs, bitDepths, audioCodecs, audioChannels));

        var bitDepth = Choose(bitDepths, titleEnd);
        var (language, bilingualLabel) = SubtitleLanguage.Detect(name);
        var tags = new MediaTags
        {
            ShowName = title,
            Season = season,
            Episode = marker?.Episode,
            EpisodeEnd = marker?.EpisodeEnd,
            Resolution = ReadResolution(Choose(resolutions, titleEnd)),
            Quality = ReadGroupName(Choose(qualities, titleEnd), QualityNames),
            VideoCodec = ReadGroupName(Choose(videoCodecs, titleEnd), VideoCodecNames) ?? ReadGroupName(bitDepth, VideoCodecNames),
            BitDepth = bitDepth is null ? null : bitDepth.Groups["bits"].Success ? $"{bitDepth.Groups["bits"].Value}bit" : "10bit",
            // 音频标签也可能是标题的一部分（Magnum Opus、Evangelion 2.0），标题里的不算。
            AudioCodec = ReadGroupName(audioCodecs.FirstOrDefault(m => m.Index >= titleEnd), AudioCodecNames),
            AudioChannel = audioChannels.LastOrDefault(m => m.Index >= titleEnd)?.Value,
            ReleaseGroup = releaseGroup,
            Language = language,
            BilingualLabel = bilingualLabel
        };
        return new ParsedName(tags, movieTitle);
    }

    private static readonly (string Group, string Name)[] QualityNames =
        [("bdrip", "BDRip"), ("bd", "BD"), ("webdl", "WEBDL"), ("webrip", "WEBRip"), ("hdtv", "HDTV"), ("tvrip", "TVRip"), ("dvdrip", "DVDRip"), ("dvd", "DVD")];

    private static readonly (string Group, string Name)[] VideoCodecNames =
        [("x265", "x265"), ("x264", "x264"), ("av1", "AV1"), ("vp9", "VP9")];

    private static readonly (string Group, string Name)[] AudioCodecNames =
    [
        ("eac3", "E-AC-3"), ("ac3", "AC-3"), ("truehd", "TrueHD"), ("dts", "DTS"),
        ("flac", "FLAC"), ("aac", "AAC"), ("opus", "OPUS"), ("mp3", "MP3"), ("vorbis", "Vorbis"), ("pcm", "PCM")
    ];

    private enum MarkerKind { Regular, Special }

    private sealed record Marker(int Index, int Episode, int? EpisodeEnd, int? Season = null, MarkerKind Kind = MarkerKind.Regular);

    /// <summary>按可靠程度依次尝试各种集数写法，越明确的写法越优先。</summary>
    private static Marker? FindEpisode(string text, int start, int techStart)
    {
        if (First(SeasonEpisodeRegex()) is { } seasonEpisode) return seasonEpisode;
        if (First(CrossRegex()) is { } cross) return cross;
        if (First(CjkEpisodeRegex()) is { } cjk) return cjk;
        if (First(SpecialEpisodeRegex()) is { } special) return special with { Kind = MarkerKind.Special };
        if (First(EpisodeRegex()) is { } episode) return episode;
        if (First(DashedNumberRegex(), rejectYears: true) is { } dashed) return dashed;
        if (First(BracketedNumberRegex(), rejectYears: true) is { } bracketed) return bracketed;

        // 只剩独立数字时取最靠右的一个（标题里也可能有数字），并优先看技术标签之前的部分。
        var bare = BareNumberRegex().Matches(text, start).Select(m => ToMarker(m, rejectYears: true)).OfType<Marker>().ToList();
        return bare.LastOrDefault(m => m.Index < techStart) ?? bare.LastOrDefault();

        Marker? First(Regex regex, bool rejectYears = false)
            => regex.Matches(text, start).Select(m => ToMarker(m, rejectYears)).OfType<Marker>().FirstOrDefault();
    }

    private static Marker? ToMarker(Match match, bool rejectYears)
    {
        // 1999、2024 更可能是年份；"08-05" 这样的倒序数字不是范围。
        if (Number(match.Groups["e"]) is not { } episode || (rejectYears && episode is >= 1900 and < 2100)) return null;
        int? end = Number(match.Groups["end"]);
        return new Marker(match.Index, episode, end > episode ? end : null, Number(match.Groups["s"]));
    }

    /// <summary>读取阿拉伯数字或中文数字；没有匹配到或写法不成立时返回 null。</summary>
    private static int? Number(Group group)
    {
        if (!group.Success) return null;
        return int.TryParse(group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : ChineseNumber(group.ValueSpan);
    }

    /// <summary>一到九百九十九，例如 二、十、二十三、一百零五。写法不成立（如"三一"）时返回 null。</summary>
    private static int? ChineseNumber(ReadOnlySpan<char> value)
    {
        int total = 0, digit = 0, lastUnit = 1000;
        bool zero = false;
        foreach (char c in value)
        {
            int unit = c switch { '百' => 100, '十' => 10, _ => 0 };
            if (unit > 0)
            {
                // 单位必须从大到小；"十"前面可以省略"一"，"百"不可以。
                if (unit >= lastUnit || (digit == 0 && unit == 100)) return null;
                total += Math.Max(1, digit) * unit;
                lastUnit = unit;
                digit = 0;
            }
            else if (digit > 0) return null;
            else if (c is '零' or '〇')
            {
                if (lastUnit != 100 || zero) return null;
                zero = true;
            }
            else digit = c == '两' ? 2 : "一二三四五六七八九".IndexOf(c) + 1;
        }
        // "一百五"可能指 150，也可能是漏写了"零"的 105，不猜。
        if (lastUnit == 100 && digit > 0 && !zero) return null;
        total += digit;
        return total > 0 ? total : null;
    }

    private static string? ReadResolution(Match? match)
    {
        if (match is null) return null;
        if (match.Groups["width"].Success) return MediaProbe.ResolutionName(Number(match.Groups["width"]), Number(match.Groups["height"]));
        if (match.Groups["k"].Success) return match.Groups["k"].Value[0] == '4' ? "2160p" : "4320p";
        return $"{match.Groups["h"].Value}p";
    }

    private static string? ReadGroupName(Match? match, (string Group, string Name)[] names)
    {
        if (match is null) return null;
        foreach (var (group, name) in names)
            if (match.Groups[group].Success) return name;
        return null;
    }

    /// <summary>优先取标题之后的标签；只有标题里出现时才退而用第一个。</summary>
    private static Match? Choose(List<Match> matches, int titleEnd)
        => matches.FirstOrDefault(m => m.Index >= titleEnd) ?? matches.FirstOrDefault();

    private static string? CleanTitle(string name, int start, int end)
    {
        if (end <= start) return null;
        string title = name[start..end];
        // 点号在 Scene 命名里代替空格；标题本身含空格时，点号是正文（Dr. Stone）。
        if (!title.Trim().Contains(' ')) title = SeparatorDotRegex().Replace(title, " ");
        title = WhitespaceRegex().Replace(title.Replace('_', ' '), " ");
        title = title.TrimStart(' ', '-', '.', ']', ')').TrimEnd(' ', '-', '~', '[', '(', '#');
        return title.Length == 0 ? null : title;
    }

    /// <summary>处理 "[字幕组][剧名][01]" 这种所有内容都在括号里的命名。</summary>
    private static string? FindBracketedTitle(string name, string text, int start)
    {
        foreach (Match match in BracketRegex().Matches(text, start))
            if (IsPlainText(match.Groups[1].Value)) return CleanTitle(name, match.Groups[1].Index, match.Groups[1].Index + match.Groups[1].Length);
        return null;
    }

    private static string? FindTrailingGroup(string name, string text, int titleEnd, int techEnd)
    {
        string trimmed = text.TrimEnd(Mask, '.', ' ', '_');
        if (TrailingBracketRegex().Match(trimmed) is { Success: true } bracket && bracket.Index >= titleEnd
            && IsPlainText(bracket.Groups[1].Value))
            return Slice(name, bracket.Groups[1]).Trim();

        // "-NTb" 只有出现在技术标签之后才是发布组，否则可能是标题的一部分（Spider-Man）。
        if (techEnd == 0 || techEnd >= trimmed.Length) return null;
        var dash = TrailingDashGroupRegex().Match(trimmed, techEnd);
        return dash.Success && HasLetter(dash.Groups[1].Value) ? Slice(name, dash.Groups[1]).Trim() : null;
    }

    private static bool IsPlainText(string value)
        => !value.Contains(Mask) && HasLetter(value) && !FindEpisodeOnly().IsMatch(value);

    [GeneratedRegex(@"^\s*(?:(?:s\d{1,3})?ep?\d{1,4}(?:\s*[-~]\s*e?p?\d{1,4}|ep?\d{1,4})*|(?:ova|oad|sp)\s*\d*|第.*[话話集回季期])\s*$", Options)]
    private static partial Regex FindEpisodeOnly();

    private static bool HasLetter(string value) => value.Any(char.IsLetter);

    private static int FirstBracket(string text, int start)
    {
        int index = text.IndexOf('[', start);
        return index < 0 ? text.Length : index;
    }

    private static int FirstIndex(int fallback, params ReadOnlySpan<List<Match>> groups)
    {
        int result = fallback;
        foreach (var matches in groups)
            if (matches.Count > 0) result = Math.Min(result, matches[0].Index);
        return result;
    }

    private static int LastEnd(params ReadOnlySpan<List<Match>> groups)
    {
        int result = 0;
        foreach (var matches in groups)
            if (matches.Count > 0) result = Math.Max(result, matches[^1].Index + matches[^1].Length);
        return result;
    }

    private static string MaskAll(string text, Regex regex, out List<Match> matches)
    {
        matches = regex.Matches(text).ToList();
        return MaskMatches(text, matches);
    }

    private static string MaskMatches(string text, List<Match> matches)
    {
        if (matches.Count == 0) return text;
        var buffer = text.ToCharArray();
        foreach (var match in matches) buffer.AsSpan(match.Index, match.Length).Fill(Mask);
        return new string(buffer);
    }

    private static string Slice(string name, Group group) => name.Substring(group.Index, group.Length);

    /// <summary>统一全角括号等符号，逐字符替换以保持下标不变。</summary>
    private static string NormalizeSymbols(string value) => string.Create(value.Length, value, static (span, source) =>
    {
        for (int i = 0; i < span.Length; i++)
            span[i] = source[i] switch
            {
                '【' or '［' => '[',
                '】' or '］' => ']',
                '（' => '(',
                '）' => ')',
                '～' or '〜' => '~',
                '×' => 'x',
                '　' => ' ',
                var c => c
            };
    });
}
