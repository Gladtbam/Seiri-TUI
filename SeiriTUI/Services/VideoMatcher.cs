using SeiriTUI.Models;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SeiriTUI.Services;

/// <param name="Tags">字幕合并各级参数后的结果</param>
/// <param name="Video">匹配到的视频，没有时为空</param>
/// <param name="IsAmbiguous">有这一集的视频，但列表里有几部动画，片名对不上，无法判断属于哪一部</param>
/// <param name="Distance">字幕与视频的片名相差多远，见 <see cref="VideoMatcher.DistanceOf"/></param>
/// <param name="SeasonAssumed">字幕有好几季，而这个视频没有写季，暂按第 1 季匹配</param>
/// <param name="Unneeded">字幕包里还有其他季或其他作品，这个字幕不是给这里的视频用的，内容是缺少哪种视频</param>
/// <param name="IsMovie">视频和字幕都没有集数，例如电影，不需要按第 1 集处理</param>
public sealed record VideoMatch(MediaTags Tags, MediaFile? Video, int Distance = VideoMatcher.NoTitle, bool IsAmbiguous = false, bool SeasonAssumed = false, string? Unneeded = null, bool IsMovie = false);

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
public sealed partial class VideoMatcher
{
    /// <summary>片名写法不同或没有写，只凭季和集匹配。</summary>
    public const int NoTitle = int.MaxValue;

    /// <summary>
    /// 片名相差多远，越小越可靠。文件名上的片名相同时最近（<see cref="SameTitle"/>），外层文件夹上的较远：外传的字幕常放在正片的文件夹里。
    /// 只有标点不同的可能是写法不同，也可能是续作（"Working!!" 与 "Working'!!"），排在完全相同的后面。
    /// </summary>
    private static int DistanceOf(int titleIndex, bool exact) => SameTitle + 2 * titleIndex + (exact ? 0 : 1);

    /// <summary>文件名上的片名与视频完全相同，或者由用户填写。</summary>
    public const int SameTitle = 0;

    /// <param name="Titles">片名的各个名称，保留标点，不含年份</param>
    /// <param name="Prefix">按这个视频改名后的字幕都以它开头，即不含扩展名的文件名加上点</param>
    private readonly record struct Video(MediaFile File, int? Season, int? Episode, int Show, string[] Titles, string Prefix, bool SeasonAssumed, int? Year);

    private readonly MediaTags _global;
    private readonly List<Video> _videos = [];

    /// <summary>片名（统一写法后）对应的动画编号。"间谍过家家 ／ Spy x Family" 的两个名称是同一个编号。</summary>
    private readonly Dictionary<string, int> _shows = new(StringComparer.Ordinal);

    /// <summary>动画编号对应的系列。"Show YouTube Ver." 与 "Show" 是同一系列，"Show II" 是另一部动画。</summary>
    private readonly Dictionary<int, int> _series = [];

    /// <summary>同一个来源里既有第 2 季以后的字幕，又有没写季的字幕，后者是第 1 季。</summary>
    private readonly HashSet<string> _sourcesWithLaterSeasons;

    /// <summary>片名的各个名称，保留标点，见 <see cref="ExactKeys"/>。</summary>
    private readonly Dictionary<string, string[]> _exactKeys = [];

    private readonly bool _severalSeasons;

    /// <summary>字幕里有正片。这时特别篇的字幕不能匹配没写季的视频，那是正片的第 1 季。</summary>
    private readonly bool _hasRegularEpisodes;

    /// <summary>字幕包里既有正片又有特别篇，两者能够区分，没写季的就是正片。</summary>
    private readonly bool _specialsInPack;

    /// <summary>同一部作品有好几集的字幕。它们不是电影的字幕，第 1 集也不是。</summary>
    private readonly HashSet<MediaFile> _episodic;

    /// <summary>视频全都是特别篇，例如只扫描了 SPs 目录。</summary>
    private readonly bool _onlySpecialVideos;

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
        {
            foreach (var pack in subtitles.Where(file => file.Archive is not null).GroupBy(file => file.Archive!.ArchivePath)) matcher.MarkUnneeded([.. pack], matches);
        }
        return matches;
    }

    private VideoMatcher(IEnumerable<(MediaFile File, MediaTags Tags)> videos, List<MediaFile> subtitles, MediaTags global)
    {
        _global = global;
        _sourcesWithLaterSeasons = [.. subtitles.Where(file => SeasonOf(file) >= 2).Select(SourceOf)];
        _severalSeasons = subtitles.Select(EffectiveSeason).Where(season => season >= 1).Distinct().Skip(1).Any();
        _hasRegularEpisodes = subtitles.Exists(file => EffectiveSeason(file) != 0);

        _episodic = [.. subtitles.Where(file => file.Parsed.Episode is not null && file.Overrides.Episode is null)
            .GroupBy(file => (SourceOf(file), file.Archive?.Folder, file.Parsed.ShowName, file.Parsed.Season))
            .Where(show => show.DistinctBy(file => file.Parsed.Episode).Skip(1).Any()).SelectMany(show => show)];
        _specialsInPack = subtitles.Exists(file => file.Archive is not null && SeasonOf(file) == 0);
        var entries = videos.ToList();
        // 全局名称对所有文件都一样，不能用来区分动画，这里只看视频自己的片名。
        var names = entries.Select(entry => entry.File.Overrides.ShowName ?? entry.File.Parsed.ShowName ?? "").ToList();
        foreach (string name in names.Distinct()) Register(name);
        foreach (string name in names.Distinct()) RegisterSeries(name);
        for (int i = 0; i < entries.Count; i++)
        {
            var (file, own) = entries[i];
            var tags = MediaTags.Merge(file.Overrides, global, own);
            // 只有一季时季写不写都能匹配，但 "SPs" 目录里的视频不能配上正片的字幕。
            int? season = tags.Season ?? (_severalSeasons ? FileNameParser.SequelNumber(names[i]) ?? FolderSeason(file) : _specialsInPack && FolderSeason(file) == 0 ? 0 : null);
            bool assumed = season is null && _severalSeasons;
            _videos.Add(new Video(file, assumed ? 1 : season, tags.Episode, _shows[Keys(names[i])[0]], ExactKeys(names[i]), Path.GetFileNameWithoutExtension(file.Name) + ".", assumed, YearOf(names[i])));
        }

        _onlySpecialVideos = _videos.Count > 0 && _videos.TrueForAll(video => video.Season == 0);

        // 特别篇的片名常与正片不同，分开判断，以免把同一部动画当成两部。没认出集数的多半是花絮，不参与判断。
        _severalRegularShows = HasSeveralSeries(_videos.Where(video => video.Episode is not null && video.Season != 0));
        _severalSpecialShows = HasSeveralSeries(_videos.Where(video => video.Episode is not null && video.Season == 0));
    }

    // ---------- 季 ----------

    /// <summary>视频所在目录写明的季，如 "Season 2"。</summary>
    private int? FolderSeason(MediaFile video)
    {
        string folder = Path.GetFileName(Path.GetDirectoryName(video.Path)) ?? "";
        if (!_folderSeasons.TryGetValue(folder, out int? season)) _folderSeasons[folder] = season = SubtitleArchive.SeasonOfFolder(folder);
        return season;
    }

    private readonly Dictionary<string, int?> _folderSeasons = [];

    private static int? SeasonOf(MediaFile subtitle) => subtitle.Overrides.Season ?? subtitle.Parsed.Season;

    /// <summary>命名方式一致的一批字幕：同一个压缩包，或者同一个字幕组为同一部动画做的字幕。</summary>
    private static string SourceOf(MediaFile subtitle)
        => subtitle.Archive?.ArchivePath ?? $"{subtitle.Parsed.ReleaseGroup}\0{Keys(subtitle.Parsed.ShowName ?? "")[0]}";

    private int? EffectiveSeason(MediaFile subtitle) => SeasonOf(subtitle) ?? (_sourcesWithLaterSeasons.Contains(SourceOf(subtitle)) ? 1 : null);

    /// <summary>字幕有好几季时，"全局"的季只说明视频是第几季，否则所有季的字幕都会变成同一季。</summary>
    private MediaTags TagsOf(MediaFile subtitle)
        => MediaTags.Merge(subtitle.Overrides, _severalSeasons && EffectiveSeason(subtitle) is { } season ? _global with { Season = season } : _global, subtitle.Parsed);

    // ---------- 字幕包里用不上的字幕 ----------

    /// <summary>
    /// 一个包里常有好几季，还有剧场版和外传，编号都从 1 开始，而且未必写明是第几季。
    /// 片名更接近的字幕已经配上了视频时，其他的就不是给这个视频用的。
    /// </summary>
    private void MarkUnneeded(List<MediaFile> pack, Dictionary<MediaFile, VideoMatch> matches)
    {
        // 用户单独填写过参数的，说明确实需要，也不影响其他字幕。
        pack.RemoveAll(file => file.Overrides != MediaTags.Empty);

        foreach (var rivals in pack.Where(file => matches[file].Video is not null)
            .GroupBy(file => (matches[file].Video, file.Parsed.Language, file.Parsed.BilingualLabel)).Where(group => group.Skip(1).Any()).Select(group => group.ToList()))
        {
            int best = rivals.Min(file => matches[file].Distance);
            var owners = rivals.FindAll(file => matches[file].Distance == best);
            foreach (var file in rivals)
            {
                // 同一个文件夹里的可能是另一个字幕组的译名，两个都要。
                if (matches[file].Distance > best
                    && owners.Exists(owner => owner.Archive!.Folder != file.Archive!.Folder || owner.Parsed.ReleaseGroup == file.Parsed.ReleaseGroup))
                    matches[file] = matches[file] with { Video = null, SeasonAssumed = false, Unneeded = OtherShow };
            }
        }

        int closest = pack.Where(file => matches[file].Video is not null).Select(file => matches[file].Distance).DefaultIfEmpty(NoTitle).Min();
        foreach (var file in pack)
        {
            if (matches[file] is not { Video: null, IsAmbiguous: false, Unneeded: null } match) continue;
            if (match.Tags.Season is { } season && (_severalSeasons || (season == 0 && _hasRegularEpisodes)) && !_videos.Exists(video => video.Season == season))
                matches[file] = match with { Unneeded = season == 0 ? "没有特别篇的视频" : $"没有第 {season} 季的视频" };
            else if (file.IsExtra) matches[file] = match with { Unneeded = "没有花絮的视频" };
            else if (_onlySpecialVideos && match.Tags.Season != 0) matches[file] = match with { Unneeded = "没有正片的视频" };
            else if (file.Titles.Count > 0 && FindTitle(file.Titles, match.Tags.Season).Distance > closest)
                matches[file] = match with { Unneeded = OtherShow };
            else if (_episodic.Contains(file) && _videos.TrueForAll(video => video.Episode is null)) matches[file] = match with { Unneeded = "没有这一集的视频" };
        }
    }

    private const string OtherShow = "片名不同，没有这部作品的视频";

    // ---------- 匹配 ----------

    private VideoMatch Match(MediaFile subtitle)
    {
        var wanted = TagsOf(subtitle);
        // 同一集有几个视频时，确实识别到集数的优先于暂按第 1 集的花絮，版本相同的优先于另一个版本。
        var sameEpisode = _videos.Where(video => (video.Episode ?? 1) == (wanted.Episode ?? 1))
            .OrderBy(video => video.Episode is null)
            .ThenBy(video => video.File.IsAlternateVersion != subtitle.IsAlternateVersion)
            .ThenBy(video => video.File.IsExtra != subtitle.IsExtra).ToList();
        var candidates = OfSameSeason(sameEpisode, wanted);
        var numbered = candidates.FindAll(video => video.Episode is not null);

        // 用户填写的名称最可靠，其次是文件名相同。
        if (subtitle.Overrides.ShowName is { } chosen && FindShow(chosen, wanted.Season) is { } chosenShow) return InShow(chosenShow, chosen) with { Distance = SameTitle };
        if (FindSameName(subtitle, candidates) is { File: not null } sameName) return Found(sameName, SameTitle);
        if (FindMovie(subtitle) is { File: not null } movie) return Found(movie, SameTitle);
        // 包里的 PV 和预告不是正片的字幕，即使片名相同。
        if (subtitle is { IsExtra: true, Archive: not null, Overrides.Episode: null } && !candidates.Exists(video => video.File.IsExtra)) return new VideoMatch(wanted, null);
        if (FindTitle(subtitle.Titles, wanted.Season) is { Distance: < NoTitle } own)
        {
            // SPs 目录里的花絮与正片同名，写明集数的小剧场却另有片名。外层文件夹上的片名只与花絮相同时，不以它为准。
            bool onlyExtras = own.Index > 0 && wanted.Episode is not null && numbered.Count > 0 && !_videos.Exists(video => video.Show == own.Show && video.Episode is not null);
            if (!onlyExtras) return InShow(own.Show, subtitle.Titles[own.Index]) with { Distance = own.Distance };
        }
        if (_global.ShowName is { } common && FindShow(common, wanted.Season) is { } commonShow) return InShow(commonShow, common);

        // 有好几集的字幕不是电影的，第 1 集也不能配给没有集数的视频。
        if (numbered.Count == 0 && _episodic.Contains(subtitle)) return new VideoMatch(wanted, null);

        bool several;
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
        return Found(candidates.FirstOrDefault(), NoTitle);

        // 这部动画没有这一集时不匹配，不能退而求其次用另一部动画的。
        VideoMatch InShow(int id, string title)
        {
            // "K-ON!" 与 "K-ON!!" 只有标点不同。标点也相同的视频存在时，只看那些视频。
            bool exact = HasExactTitle(id, title);
            int? year = YearOf(title);
            var found = OfSameSeason(sameEpisode.Where(video => video.Show == id && (!exact || IsExact(video, title)) && !IsOtherYear(video.Year, year)), wanted);
            // 同名的新旧两版都在，字幕没有写年份。
            if (year is null && found.Select(video => video.Year).OfType<int>().Distinct().Skip(1).Any()) return new VideoMatch(wanted, null, IsAmbiguous: true);
            return Found(found.OrderBy(video => Math.Abs((video.Year ?? year ?? 0) - (year ?? video.Year ?? 0))).FirstOrDefault(), NoTitle);
        }

        VideoMatch Found(Video video, int distance) => new(wanted, video.File, distance, SeasonAssumed: video.SeasonAssumed,
            IsMovie: video is { File: not null, Episode: null } && video.File.IsExtra == subtitle.IsExtra);
    }

    /// <summary>"02 - 片名.ass" 单独看像第 2 集，但片名与一部电影相同时，开头的是排列顺序。</summary>
    private Video FindMovie(MediaFile subtitle)
    {
        if (subtitle.Overrides.Episode is not null || subtitle.MovieTitle is not { } name || FileNameParser.WithoutOrderPrefix(name) is not { } title
            || FindShow(title, null) is not { } show || _videos.Exists(video => video.Show == show && video.Episode is not null)) return default;
        return _videos.Where(video => video.Show == show).OrderBy(video => video.File.IsExtra != subtitle.IsExtra).FirstOrDefault();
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
        var compatible = all.FindAll(video => video.Season is null || (wanted.Season is null && !(video.Season == 0 && _specialsInPack)));
        return compatible.Select(video => video.Season).Distinct().Count() == 1 ? compatible : [];
    }

    private static bool HasSeveralShows(IEnumerable<Video> videos) => videos.Select(video => (video.Show, video.Titles.FirstOrDefault(), video.Year)).Distinct().Skip(1).Any();

    private bool HasSeveralSeries(IEnumerable<Video> videos) => videos.Select(video => _series[video.Show]).Distinct().Skip(1).Any();

    // ---------- 片名 ----------

    /// <summary>依次用文件名、各级文件夹和压缩包上的片名，在列表里寻找这部动画，不管是哪一集。</summary>
    private (int Show, int Index, int Distance) FindTitle(IReadOnlyList<string> titles, int? season)
    {
        for (int i = 0; i < titles.Count; i++)
        {
            if (FindShow(titles[i], season) is { } show) return (show, i, DistanceOf(i, HasExactTitle(show, titles[i])));
            // 文件夹 "02 - 片名" 开头的是排列顺序
            if (FileNameParser.WithoutOrderPrefix(titles[i]) is { } title && FindShow(title, season) is { } ordered) return (ordered, i, DistanceOf(i, HasExactTitle(ordered, title)));
        }
        return (-1, -1, NoTitle);
    }

    private bool HasExactTitle(int show, string title) => _videos.Exists(video => video.Show == show && IsExact(video, title));

    private bool IsExact(Video video, string title) => video.Titles.Intersect(ExactKeys(title)).Any();

    private int? FindShow(string name, int? season)
        => FindKey(name, season) is { } show && YearOf(name) is var year && _videos.Exists(video => video.Show == show && !IsOtherYear(video.Year, year)) ? show : null;

    private int? FindKey(string name, int? season)
    {
        foreach (string key in Keys(name))
        {
            if (key.Length == 0) continue;
            // 字幕写成 "Show S2"，视频写成 "Show 2"。
            if (season >= 2 && _shows.TryGetValue($"{key}{season}", out int sequel)) return sequel;
            if (_shows.TryGetValue(key, out int show)) return show;
            // 反过来，字幕写成 "Show 2"，视频写成 "Show S2"。
            if (season is >= 2 and <= 9 && key.Length > 1 && key[^1] - '0' == season && _shows.TryGetValue(key[..^1], out show)) return show;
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

    private static string[] Names(string name) => TrailingYear().Replace(name, "").Split(['／', '/', '｜', '|'], StringSplitOptions.RemoveEmptyEntries);

    // "你的名字 (2016)"、"Your Name 2016"。电影的视频名常带年份，字幕却不写，所以年份单独比较。"1917" 整个是片名。
    [GeneratedRegex(@"(?<=[^\s._\-(\[（][\s._\-]*)(?:[\s._]+(?<year>(?:19|20)\d\d)|[(\[（](?<year>(?:19|20)\d\d)[)\]）])\s*\z")]
    private static partial Regex TrailingYear();

    private static int? YearOf(string name) => TrailingYear().Match(name) is { Success: true } match ? int.Parse(match.Groups["year"].ValueSpan, CultureInfo.InvariantCulture) : null;

    /// <summary>同名的另一部作品（1995 年版与 2017 年版）。首映和发售常常跨年，相差一年的算同一部。</summary>
    private static bool IsOtherYear(int? left, int? right) => left is { } a && right is { } b && Math.Abs(a - b) > 1;

    /// <summary>片名里并列的各个名称，忽略大小写、全半角、空格和标点。至少返回一项，没有片名时是空字符串。</summary>
    private static string[] Keys(string name)
    {
        string[] keys = [.. Names(name).Select(part => Normalize(part, out _)).Where(key => key.Length > 0).Distinct()];
        return keys.Length > 0 ? keys : [""];
    }

    /// <summary>同 <see cref="Keys"/>，但保留标点："K-ON!" 与 "K-ON!!" 是两季。</summary>
    private string[] ExactKeys(string name)
    {
        if (_exactKeys.TryGetValue(name, out string[]? keys)) return keys;
        return _exactKeys[name] = [.. Names(name).Select(part => string.Concat(part.Normalize(NormalizationForm.FormKC).Where(c => !char.IsWhiteSpace(c))
            .Select(c => c == '×' ? 'x' : char.ToLowerInvariant(c)))).Where(key => key.Length > 0).Distinct()];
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
