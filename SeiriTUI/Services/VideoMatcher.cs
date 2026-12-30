using SeiriTUI.Models;
using System.Text;

namespace SeiriTUI.Services;

/// <param name="Tags">字幕合并各级参数后的结果</param>
/// <param name="Video">匹配到的视频，没有时为空</param>
/// <param name="IsAmbiguous">有这一集的视频，但列表里有几部动画，片名对不上，无法判断属于哪一部</param>
/// <param name="TitleUnconfirmed">只凭季和集匹配，片名写法不同或没有写</param>
/// <param name="SeasonAssumed">字幕有好几季，而这个视频没有写季，暂按第 1 季匹配</param>
/// <param name="SeasonWithoutVideo">字幕包里有好几季（或特别篇），这个字幕所属的那一季没有视频</param>
public sealed record VideoMatch(MediaTags Tags, MediaFile? Video, bool IsAmbiguous = false, bool TitleUnconfirmed = false, bool SeasonAssumed = false, bool SeasonWithoutVideo = false);

/// <summary>
/// 为字幕寻找同一季同一集的视频。
/// <para>
/// 字幕和视频的片名经常写法不同（罗马音、片假名、中文），所以列表里只有一部动画时不看片名。
/// 有几部动画时依次看：文件名是否相同、片名是否相同；都对不上就不匹配，因为配错比不配更难发现。
/// </para>
/// <para>
/// 字幕和视频常常只有一方写明季，只有一季时不需要写明也能匹配。
/// 字幕有好几季时（一个字幕包里放了全部季），没有写季的按第 1 季处理，否则每一季都会匹配到同一个视频。
/// </para>
/// </summary>
public sealed class VideoMatcher
{
    /// <param name="Prefix">按这个视频改名后的字幕都以它开头，即不含扩展名的文件名加上点</param>
    private readonly record struct Video(MediaFile File, int? Season, int? Episode, int Show, string Prefix, bool SeasonAssumed);

    private readonly MediaTags _global;
    private readonly List<Video> _videos = [];

    /// <summary>片名（统一写法后）对应的动画编号。"间谍过家家 ／ Spy x Family" 的两个名称是同一个编号。</summary>
    private readonly Dictionary<string, int> _shows = new(StringComparer.Ordinal);

    /// <summary>动画编号对应的系列。"Show YouTube Ver." 与 "Show" 是同一系列，"Show II" 是另一部动画。</summary>
    private readonly Dictionary<int, int> _series = [];

    /// <summary>同一个来源里既有第 2 季以后的字幕，又有没写季的字幕，后者是第 1 季。</summary>
    private readonly HashSet<string> _sourcesWithLaterSeasons;

    private readonly bool _severalSeasons;

    /// <summary>字幕里有正片。这时特别篇的字幕不能匹配没写季的视频，那是正片的第 1 季。</summary>
    private readonly bool _hasRegularEpisodes;

    private readonly bool _severalRegularShows;
    private readonly bool _severalSpecialShows;

    /// <summary>为列表中的每个字幕寻找视频。</summary>
    /// <param name="detected">与 <paramref name="files"/> 对应的自动识别结果</param>
    public static Dictionary<MediaFile, VideoMatch> MatchAll(IReadOnlyList<MediaFile> files, IReadOnlyList<MediaTags> detected, MediaTags global)
    {
        var subtitles = files.Where(file => file.Kind == MediaKind.Subtitle).ToList();
        var matcher = new VideoMatcher(files.Zip(detected).Where(pair => pair.First.Kind == MediaKind.Video), subtitles, global);
        var matches = subtitles.ToDictionary(file => file, matcher.Match);

        // 全部都没有匹配到时，说明视频不在这里，用户只是想解压和改名。
        if (matches.Values.Any(match => match.Video is not null))
            foreach (var file in subtitles)
                if (matcher.IsOfAbsentSeason(file, matches[file])) matches[file] = matches[file] with { SeasonWithoutVideo = true };
        return matches;
    }

    private VideoMatcher(IEnumerable<(MediaFile File, MediaTags Tags)> videos, List<MediaFile> subtitles, MediaTags global)
    {
        _global = global;
        _sourcesWithLaterSeasons = [.. subtitles.Where(file => SeasonOf(file) >= 2).Select(SourceOf)];
        _severalSeasons = subtitles.Select(EffectiveSeason).Where(season => season >= 1).Distinct().Skip(1).Any();
        _hasRegularEpisodes = subtitles.Exists(file => EffectiveSeason(file) != 0);

        var entries = videos.ToList();
        // 全局名称对所有文件都一样，不能用来区分动画，这里只看视频自己的片名。
        var names = entries.Select(entry => entry.File.Overrides.ShowName ?? entry.File.Parsed.ShowName ?? "").ToList();
        foreach (string name in names.Distinct()) Register(name);
        foreach (string name in names.Distinct()) RegisterSeries(name);
        for (int i = 0; i < entries.Count; i++)
        {
            var (file, own) = entries[i];
            var tags = MediaTags.Merge(file.Overrides, global, own);
            int? season = tags.Season ?? (_severalSeasons ? FileNameParser.SequelNumber(names[i]) : null);
            bool assumed = season is null && _severalSeasons;
            _videos.Add(new Video(file, assumed ? 1 : season, tags.Episode, _shows[Keys(names[i])[0]], Path.GetFileNameWithoutExtension(file.Name) + ".", assumed));
        }

        // 特别篇的片名常与正片不同，分开判断，以免把同一部动画当成两部。没认出集数的多半是花絮，不参与判断。
        _severalRegularShows = HasSeveralSeries(_videos.Where(video => video.Episode is not null && video.Season != 0));
        _severalSpecialShows = HasSeveralSeries(_videos.Where(video => video.Episode is not null && video.Season == 0));
    }

    // ---------- 字幕的季 ----------

    private static int? SeasonOf(MediaFile subtitle) => subtitle.Overrides.Season ?? subtitle.Parsed.Season;

    /// <summary>命名方式一致的一批字幕：同一个压缩包，或者同一个字幕组为同一部动画做的字幕。</summary>
    private static string SourceOf(MediaFile subtitle)
        => subtitle.Archive?.ArchivePath ?? $"{subtitle.Parsed.ReleaseGroup}\0{Keys(subtitle.Parsed.ShowName ?? "")[0]}";

    private int? EffectiveSeason(MediaFile subtitle) => SeasonOf(subtitle) ?? (_sourcesWithLaterSeasons.Contains(SourceOf(subtitle)) ? 1 : null);

    /// <summary>字幕有好几季时，"全局"的季只说明视频是第几季，否则所有季的字幕都会变成同一季。</summary>
    private MediaTags TagsOf(MediaFile subtitle)
        => MediaTags.Merge(subtitle.Overrides, _severalSeasons && EffectiveSeason(subtitle) is { } season ? _global with { Season = season } : _global, subtitle.Parsed);

    private bool IsOfAbsentSeason(MediaFile subtitle, VideoMatch match)
        => match is { Video: null, IsAmbiguous: false } && subtitle.Archive is not null
            // 用户为它单独填写过参数，说明确实需要它。
            && subtitle.Overrides == MediaTags.Empty
            && match.Tags.Season is { } season && (_severalSeasons || (season == 0 && _hasRegularEpisodes))
            && !_videos.Exists(video => video.Season == season);

    // ---------- 匹配 ----------

    private VideoMatch Match(MediaFile subtitle)
    {
        var wanted = TagsOf(subtitle);
        // 同一集有几个视频时，确实识别到集数的优先于暂按第 1 集的花絮，版本相同的优先于另一个版本。
        var sameEpisode = _videos.Where(video => (video.Episode ?? 1) == (wanted.Episode ?? 1))
            .OrderBy(video => video.Episode is null)
            .ThenBy(video => video.File.IsAlternateVersion != subtitle.IsAlternateVersion).ToList();
        var candidates = OfSameSeason(sameEpisode, wanted);

        // 用户填写的名称最可靠，其次是文件名相同。
        if (subtitle.Overrides.ShowName is { } chosen && FindShow(chosen, wanted.Season) is { } chosenShow) return InShow(chosenShow);
        if (FindSameName(subtitle, candidates) is { File: not null } sameName) return Found(sameName);
        if (FindShow(subtitle, wanted.Season) is { } show) return InShow(show);

        bool several;
        var numbered = candidates.FindAll(video => video.Episode is not null);
        if (wanted.Episode is null || numbered.Count == 0)
        {
            // 几部剧场版放在一起，没有集数可以依据。
            several = HasSeveralShows(candidates);
        }
        else
        {
            // 除了这一集，还要看整个列表：字幕所属的动画可能恰好缺了这一集。同一系列的编号通常相连，只看这一集即可。
            several = HasSeveralShows(numbered) || (wanted.Season == 0 ? _severalSpecialShows : _severalRegularShows);
        }
        if (several) return new VideoMatch(wanted, null, IsAmbiguous: candidates.Count > 0);
        return Found(candidates.FirstOrDefault()) with { TitleUnconfirmed = candidates.Count > 0 };

        // 这部动画没有这一集时不匹配，不能退而求其次用另一部动画的。
        VideoMatch InShow(int id) => Found(OfSameSeason(sameEpisode.Where(video => video.Show == id), wanted).FirstOrDefault());

        VideoMatch Found(Video video) => new(wanted, video.File, SeasonAssumed: video.SeasonAssumed);
    }

    /// <summary>主文件名相同，或者已经按"视频名.字幕组.语言"改好了名。</summary>
    private static Video FindSameName(MediaFile subtitle, List<Video> candidates)
    {
        var same = candidates.Find(video => string.Equals(video.File.BaseName, subtitle.BaseName, StringComparison.OrdinalIgnoreCase));
        return same.File is not null ? same
            : candidates.FindAll(video => subtitle.Name.StartsWith(video.Prefix, StringComparison.OrdinalIgnoreCase)).OrderByDescending(video => video.Prefix.Length).FirstOrDefault();
    }

    /// <summary>字幕和视频常常只有一方写明季数，这时只要不产生歧义就按集数匹配。</summary>
    private List<Video> OfSameSeason(IEnumerable<Video> videos, MediaTags wanted)
    {
        var all = videos.ToList();
        var exact = all.FindAll(video => (video.Season ?? 1) == (wanted.Season ?? 1));
        if (exact.Count > 0 || (wanted.Season == 0 && _hasRegularEpisodes)) return exact;
        var compatible = all.FindAll(video => video.Season is null || wanted.Season is null);
        return compatible.Select(video => video.Season).Distinct().Count() == 1 ? compatible : [];
    }

    private static bool HasSeveralShows(IEnumerable<Video> videos) => videos.Select(video => video.Show).Distinct().Skip(1).Any();

    private bool HasSeveralSeries(IEnumerable<Video> videos) => videos.Select(video => _series[video.Show]).Distinct().Skip(1).Any();

    // ---------- 片名 ----------

    /// <summary>依次用文件名、各级文件夹和压缩包上的片名寻找，最后才用"全局"的名称。</summary>
    private int? FindShow(MediaFile subtitle, int? season)
        => subtitle.Titles.Select(title => FindShow(title, season)).FirstOrDefault(show => show is not null) ?? FindShow(_global.ShowName, season);

    private int? FindShow(string? name, int? season)
    {
        if (name is null) return null;
        foreach (string key in Keys(name))
        {
            if (key.Length == 0) continue;
            // 字幕写成 "Show S2"，视频写成 "Show 2"。
            if (season >= 2 && _shows.TryGetValue($"{key}{season}", out int sequel)) return sequel;
            if (_shows.TryGetValue(key, out int show)) return show;
        }
        return null;
    }

    /// <summary>登记一个片名。它的某个名称已经登记过时归入同一部动画。</summary>
    private void Register(string name)
    {
        string[] keys = Keys(name);
        int[] known = [.. keys.Where(_shows.ContainsKey).Select(key => _shows[key]).Distinct()];
        int show = known.Length > 0 ? known[0] : _shows.Count;
        foreach (string key in keys) _shows[key] = show;
        // "A ／ B" 把先前分别登记的 A 和 B 连在了一起。
        if (known.Length < 2) return;
        foreach (string key in _shows.Keys.Where(key => known.Contains(_shows[key])).ToList()) _shows[key] = show;
    }

    /// <summary>片名是另一个片名加上几个附加词时，归入那个片名的系列。</summary>
    private void RegisterSeries(string name)
    {
        int show = _shows[Keys(name)[0]];
        _series.TryAdd(show, show);
        var shows = _shows.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (string part in Names(name))
        {
            string key = Normalize(part, out var wordEnds);
            foreach (int end in wordEnds)
            {
                // 只多出一个编号的是续作，不是同一部动画。
                if (!shows.TryGetValue(key.AsSpan(0, end), out int main) || main == show || IsSequelNumber(key.AsSpan(end))) continue;
                _series[show] = main;
                return;
            }
        }
    }

    private static bool IsSequelNumber(ReadOnlySpan<char> text) => !text.ContainsAnyExceptInRange('0', '9') || !text.ContainsAnyExcept("ivx");

    private static string[] Names(string name) => name.Split(['／', '/', '｜', '|'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>片名里并列的各个名称，忽略大小写、全半角、空格和标点。至少返回一项，没有片名时是空字符串。</summary>
    private static string[] Keys(string name)
    {
        string[] keys = [.. Names(name).Select(part => Normalize(part, out _)).Where(key => key.Length > 0).Distinct()];
        return keys.Length > 0 ? keys : [""];
    }

    private static readonly string[] RomanNumbers = ["ii", "iii", "iv", "v", "vi", "vii", "viii", "ix"];

    /// <param name="wordEnds">结果中各个词结束的位置，不含末尾</param>
    private static string Normalize(string name, out List<int> wordEnds)
    {
        var result = new StringBuilder(name.Length);
        wordEnds = [];
        foreach (char c in name.Normalize(NormalizationForm.FormKC))
        {
            // "SPY×FAMILY" 也常写成 "SPY x FAMILY"。
            if (char.IsLetterOrDigit(c) || c == '×') result.Append(c == '×' ? 'x' : char.ToLowerInvariant(c));
            else if (result.Length > 0 && (wordEnds.Count == 0 || wordEnds[^1] != result.Length)) wordEnds.Add(result.Length);
        }
        if (wordEnds.Count > 0 && wordEnds[^1] == result.Length) wordEnds.RemoveAt(wordEnds.Count - 1);
        // "Show II" 与 "Show 2" 是同一部续作。
        if (wordEnds.Count > 0 && Array.IndexOf(RomanNumbers, result.ToString(wordEnds[^1], result.Length - wordEnds[^1])) is >= 0 and var roman)
        {
            result.Length = wordEnds[^1];
            result.Append(roman + 2);
        }
        return result.ToString();
    }
}
