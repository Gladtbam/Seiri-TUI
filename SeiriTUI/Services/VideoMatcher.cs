using SeiriTUI.Models;
using System.Text;

namespace SeiriTUI.Services;

/// <param name="Video">匹配到的视频，没有时为空</param>
/// <param name="IsAmbiguous">有这一集的视频，但列表里有几部动画，片名对不上，无法判断属于哪一部</param>
public readonly record struct VideoMatch(MediaFile? Video, bool IsAmbiguous = false);

/// <summary>
/// 为字幕寻找同一季同一集的视频。
/// <para>
/// 字幕和视频的片名经常写法不同（罗马音、片假名、中文），所以列表里只有一部动画时不看片名。
/// 有几部动画时依次看：文件名是否相同、片名是否相同；都对不上就不匹配，因为配错比不配更难发现。
/// </para>
/// </summary>
public sealed class VideoMatcher
{
    /// <param name="Prefix">按这个视频改名后的字幕都以它开头，即不含扩展名的文件名加上点</param>
    private readonly record struct Video(MediaFile File, MediaTags Tags, int Show, string Prefix);

    private readonly string? _globalShowName;
    private readonly List<Video> _videos = [];

    /// <summary>片名（统一写法后）对应的动画编号。"间谍过家家 ／ Spy x Family" 的两个名称是同一个编号。</summary>
    private readonly Dictionary<string, int> _shows = new(StringComparer.Ordinal);

    /// <summary>动画编号对应的系列。"Show YouTube Ver." 与 "Show" 是同一系列，"Show II" 是另一部动画。</summary>
    private readonly Dictionary<int, int> _series = [];

    private readonly bool _severalRegularShows;
    private readonly bool _severalSpecialShows;

    /// <param name="videos">视频，以及合并了各级参数后的季和集</param>
    /// <param name="globalShowName">用户在"全局"一行填写的名称</param>
    public VideoMatcher(IEnumerable<(MediaFile File, MediaTags Tags)> videos, string? globalShowName)
    {
        _globalShowName = globalShowName;
        var entries = videos.ToList();
        // 全局名称对所有文件都一样，不能用来区分动画，这里只看视频自己的片名。
        var names = entries.Select(entry => entry.File.Overrides.ShowName ?? entry.File.Parsed.ShowName ?? "").ToList();
        foreach (string name in names.Distinct()) Register(name);
        foreach (string name in names.Distinct()) RegisterSeries(name);
        for (int i = 0; i < entries.Count; i++)
        {
            var (file, tags) = entries[i];
            _videos.Add(new Video(file, tags, _shows[Keys(names[i])[0]], Path.GetFileNameWithoutExtension(file.Name) + "."));
        }

        // 特别篇的片名常与正片不同，分开判断，以免把同一部动画当成两部。没认出集数的多半是花絮，不参与判断。
        _severalRegularShows = HasSeveralSeries(_videos.Where(video => video.Tags.Episode is not null && !IsSpecial(video.Tags)));
        _severalSpecialShows = HasSeveralSeries(_videos.Where(video => video.Tags.Episode is not null && IsSpecial(video.Tags)));
    }

    /// <param name="wanted">字幕合并了各级参数后的季和集</param>
    public VideoMatch Match(MediaFile subtitle, MediaTags wanted)
    {
        // 同一集有几个视频时，确实识别到集数的优先于暂按第 1 集的花絮，版本相同的优先于另一个版本。
        var sameEpisode = _videos.Where(video => (video.Tags.Episode ?? 1) == (wanted.Episode ?? 1))
            .OrderBy(video => video.Tags.Episode is null)
            .ThenBy(video => video.File.IsAlternateVersion != subtitle.IsAlternateVersion).ToList();
        var candidates = OfSameSeason(sameEpisode, wanted);

        // 用户填写的名称最可靠，其次是文件名相同。
        if (subtitle.Overrides.ShowName is { } chosen && FindShow(chosen) is { } chosenShow) return InShow(chosenShow);
        if (FindSameName(subtitle, candidates) is { } sameName) return new VideoMatch(sameName);
        if ((FindShow(subtitle.Parsed.ShowName) ?? FindShow(_globalShowName)) is { } show) return InShow(show);

        bool several;
        var numbered = candidates.FindAll(video => video.Tags.Episode is not null);
        if (wanted.Episode is null || numbered.Count == 0)
        {
            // 几部剧场版放在一起，没有集数可以依据。
            several = HasSeveralShows(candidates);
        }
        else
        {
            // 除了这一集，还要看整个列表：字幕所属的动画可能恰好缺了这一集。同一系列的编号通常相连，只看这一集即可。
            several = HasSeveralShows(numbered) || (IsSpecial(wanted) ? _severalSpecialShows : _severalRegularShows);
        }
        return several ? new VideoMatch(null, IsAmbiguous: candidates.Count > 0) : new VideoMatch(candidates.FirstOrDefault().File);

        // 这部动画没有这一集时不匹配，不能退而求其次用另一部动画的。
        VideoMatch InShow(int id) => new(OfSameSeason(sameEpisode.Where(video => video.Show == id), wanted).FirstOrDefault().File);
    }

    /// <summary>主文件名相同，或者已经按"视频名.字幕组.语言"改好了名。</summary>
    private static MediaFile? FindSameName(MediaFile subtitle, List<Video> candidates)
        => candidates.Find(video => string.Equals(video.File.BaseName, subtitle.BaseName, StringComparison.OrdinalIgnoreCase)).File
            ?? candidates.FindAll(video => subtitle.Name.StartsWith(video.Prefix, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(video => video.Prefix.Length).FirstOrDefault().File;

    /// <summary>字幕和视频常常只有一方写明季数，这时只要不产生歧义就按集数匹配。</summary>
    private static List<Video> OfSameSeason(IEnumerable<Video> videos, MediaTags wanted)
    {
        var all = videos.ToList();
        var exact = all.FindAll(video => (video.Tags.Season ?? 1) == (wanted.Season ?? 1));
        if (exact.Count > 0) return exact;
        var compatible = all.FindAll(video => video.Tags.Season is null || wanted.Season is null);
        return compatible.Select(video => video.Tags.Season).Distinct().Count() == 1 ? compatible : [];
    }

    private static bool IsSpecial(MediaTags tags) => tags.Season == 0;

    private static bool HasSeveralShows(IEnumerable<Video> videos) => videos.Select(video => video.Show).Distinct().Skip(1).Any();

    private bool HasSeveralSeries(IEnumerable<Video> videos) => videos.Select(video => _series[video.Show]).Distinct().Skip(1).Any();

    private int? FindShow(string? name)
    {
        if (name is null) return null;
        foreach (string key in Keys(name))
            if (key.Length > 0 && _shows.TryGetValue(key, out int show)) return show;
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
        return result.ToString();
    }
}
