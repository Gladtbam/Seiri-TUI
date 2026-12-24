using SeiriTUI.Models;

namespace SeiriTUI.Services;

/// <param name="Global">全局参数，优先级低于单文件参数，高于自动识别</param>
/// <param name="StartEpisode">从该集开始按文件顺序重新编号</param>
public sealed record NamingOptions(WorkMode Mode, MediaTags Global, int? StartEpisode = null, bool UseSeasonFolder = false);

/// <summary>
/// 计算目标文件名。只做计算，不访问磁盘。
/// 参数优先级：此文件 &gt; 全局 &gt; 媒体信息（ffprobe / mkvmerge）&gt; 文件名识别。
/// </summary>
public static class NameBuilder
{
    private const string UnknownShow = "UnknownShow";

    /// <summary>计算整个列表的预览。起始集编号和字幕匹配都取决于列表中的其他文件，因此总是整体计算。</summary>
    public static NamePreview[] Build(IReadOnlyList<MediaFile> files, NamingOptions options)
    {
        var sequence = options is { Mode: WorkMode.Series, StartEpisode: { } first } ? NumberEpisodes(files, first) : null;
        var detected = Detect(files);
        var videos = options.Mode == WorkMode.Subtitle
            ? files.Select((file, i) => (File: file, Tags: MediaTags.Merge(file.Overrides, options.Global, detected[i])))
                .Where(video => video.File.Kind == MediaKind.Video).ToList()
            : [];
        var previews = new NamePreview[files.Count];
        for (int i = 0; i < files.Count; i++)
        {
            var file = files[i];
            previews[i] = options.Mode switch
            {
                WorkMode.Movie => BuildMovie(file, detected[i], options),
                WorkMode.Subtitle when file.Kind == MediaKind.Subtitle => BuildSubtitle(file, videos, options),
                WorkMode.Subtitle => new NamePreview(file.Name),
                _ => BuildEpisode(file, detected[i], options, sequence?[i])
            };
        }
        return previews;
    }

    /// <summary>
    /// 合并媒体信息与文件名识别的结果。外挂字幕和音轨沿用同名视频的媒体信息，
    /// 否则两者的标签不同、主文件名不一致，播放器就无法把它们关联起来。
    /// </summary>
    public static MediaTags[] Detect(IReadOnlyList<MediaFile> files)
    {
        var videos = new Dictionary<string, MediaTags>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
            if (file.Kind == MediaKind.Video) videos.TryAdd(file.BaseName, file.Probed);

        return files.Select(file =>
        {
            var probed = file.Kind == MediaKind.Video ? file.Probed : videos.GetValueOrDefault(file.BaseName, MediaTags.Empty);
            return MediaTags.Merge(probed, file.Parsed);
        }).ToArray();
    }

    private static NamePreview BuildEpisode(MediaFile file, MediaTags parsed, NamingOptions options, int? sequenceNumber)
    {
        if (sequenceNumber is { } number)
        {
            // 多集文件整体平移，保持原有的集数跨度。
            int? span = parsed.EpisodeEnd - parsed.Episode;
            parsed = parsed with { Episode = number, EpisodeEnd = number + span };
        }
        var tags = MediaTags.Merge(file.Overrides, options.Global, parsed);
        int season = tags.Season ?? 1;
        string name = $"{EpisodeName(tags, season)}{TagSuffix(tags)}{LanguageSuffix(file, tags)}{file.Extension}";
        name = SafeFileName(name);
        return new NamePreview(
            options.UseSeasonFolder ? Path.Combine($"Season {season:D2}", name) : name,
            EpisodeAssumed: tags.Episode is null,
            AlternateVersion: IsAlternateVersion(file));
    }

    /// <summary>用户指定了集数就以用户的为准，不再让出名称。</summary>
    private static bool IsAlternateVersion(MediaFile file) => file.IsAlternateVersion && file.Overrides.Episode is null;

    private static NamePreview BuildMovie(MediaFile file, MediaTags parsed, NamingOptions options)
    {
        var tags = MediaTags.Merge(file.Overrides, options.Global, parsed with { ShowName = file.MovieTitle ?? parsed.ShowName });
        return new NamePreview(SafeFileName($"{tags.ShowName ?? UnknownShow}{TagSuffix(tags)}{LanguageSuffix(file, tags)}{file.Extension}"));
    }

    /// <summary>
    /// 视频名.[字幕组].[语言].ass；双语字幕为 视频名.[语言].双语标签(字幕组).ass。
    /// 视频保持原名，字幕留在视频所在的目录层级，因此这里不使用季文件夹。
    /// </summary>
    private static NamePreview BuildSubtitle(MediaFile file, List<(MediaFile File, MediaTags Tags)> videos, NamingOptions options)
    {
        var tags = MediaTags.Merge(file.Overrides, options.Global, file.Parsed);
        var video = MatchVideo(file, tags, videos);
        string baseName = video is not null
            ? Path.GetFileNameWithoutExtension(video.Name)
            : EpisodeName(tags, tags.Season ?? 1);
        if (video is not null && TryReadGroup(file, baseName, out string? named))
            tags = tags with { ReleaseGroup = file.Overrides.ReleaseGroup ?? options.Global.ReleaseGroup ?? named };

        string?[] parts = tags.BilingualLabel is { } label
            ? [tags.Language, tags.ReleaseGroup is { } group ? $"{label}({group})" : label]
            : [tags.ReleaseGroup, tags.Language];
        string suffix = string.Concat(parts.Where(part => part is not null).Select(part => $".{part}"));

        return new NamePreview(SafeFileName($"{baseName}{suffix}{file.Extension}"), video, EpisodeAssumed: tags.Episode is null, AlternateVersion: IsAlternateVersion(file));
    }

    /// <summary>
    /// 已经按上面的格式命名的字幕，从视频名后面的部分读取字幕组，没有写明时为 null。
    /// 整个文件名里最先出现的是视频的发布组，把它当成字幕组的话，每次重新扫描都会再改一次名。
    /// </summary>
    private static bool TryReadGroup(MediaFile file, string videoName, out string? group)
    {
        group = null;
        string name = Path.GetFileNameWithoutExtension(file.Name);
        if (name == videoName) return true;
        if (!name.StartsWith(videoName + ".", StringComparison.Ordinal)) return false;

        string suffix = name[(videoName.Length + 1)..];
        if (file.Parsed.Language is not { } language) group = suffix;
        else if (suffix.EndsWith("." + language, StringComparison.Ordinal)) group = suffix[..^(language.Length + 1)];
        else if (suffix.StartsWith(language + ".", StringComparison.Ordinal) && suffix.IndexOf('(') is > 0 and var open && suffix[^1] == ')') group = suffix[(open + 1)..^1];
        else return suffix == language || suffix == $"{language}.{file.Parsed.BilingualLabel}";
        return true;
    }

    /// <summary>
    /// 匹配同一季同一集的视频。字幕和视频常常只有一方写明季数，这时只要不产生歧义就按集数匹配。
    /// </summary>
    private static MediaFile? MatchVideo(MediaFile subtitle, MediaTags wanted, List<(MediaFile File, MediaTags Tags)> videos)
    {
        // 同一集有几个视频时，确实识别到集数的优先于暂按第 1 集的花絮，版本相同的优先于另一个版本。
        var sameEpisode = videos.Where(video => (video.Tags.Episode ?? 1) == (wanted.Episode ?? 1))
            .OrderBy(video => video.Tags.Episode is null)
            .ThenBy(video => video.File.IsAlternateVersion != subtitle.IsAlternateVersion).ToList();

        var exact = sameEpisode.FirstOrDefault(video => (video.Tags.Season ?? 1) == (wanted.Season ?? 1));
        if (exact.File is not null) return exact.File;

        var compatible = sameEpisode.Where(video => video.Tags.Season is null || wanted.Season is null).ToList();
        return compatible.Select(video => video.Tags.Season).Distinct().Count() == 1 ? compatible[0].File : null;
    }

    /// <summary>按列表顺序编号，外挂字幕、音轨与同名视频共用一个集号。</summary>
    private static int[] NumberEpisodes(IReadOnlyList<MediaFile> files, int first)
    {
        var groups = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var numbers = new int[files.Count];
        int next = first;
        for (int i = 0; i < files.Count; i++)
        {
            string key = files[i].BaseName;
            if (!groups.TryGetValue(key, out numbers[i]))
            {
                groups[key] = numbers[i] = next;
                // 多集文件占用多个集号，下一个文件接在它的结束集之后。
                next += 1 + Math.Max(0, files[i].Parsed.EpisodeEnd - files[i].Parsed.Episode ?? 0);
            }
        }
        return numbers;
    }

    private static string EpisodeName(MediaTags tags, int season)
    {
        int episode = tags.Episode ?? 1;
        string range = tags.EpisodeEnd is { } end && end > episode ? $"-E{end:D2}" : "";
        return $"{tags.ShowName ?? UnknownShow} - S{season:D2}E{episode:D2}{range}";
    }

    /// <summary>例如 " - [BDRip-1080p][FLAC 5.1][x265 10bit]-VCB-Studio"。</summary>
    private static string TagSuffix(MediaTags tags)
    {
        string blocks = Block("-", tags.Quality, tags.Resolution)
            + Block(" ", tags.AudioCodec, tags.AudioChannel)
            + Block(" ", tags.VideoCodec, tags.BitDepth);
        if (blocks.Length == 0) return tags.ReleaseGroup is null ? "" : $" - {tags.ReleaseGroup}";
        return tags.ReleaseGroup is null ? $" - {blocks}" : $" - {blocks}-{tags.ReleaseGroup}";

        static string Block(string separator, params ReadOnlySpan<string?> values)
        {
            string content = "";
            foreach (string? value in values)
                if (value is not null) content += content.Length == 0 ? value : separator + value;
            return content.Length == 0 ? "" : $"[{content}]";
        }
    }

    /// <summary>只有字幕需要语言后缀，播放器靠它区分外挂字幕。</summary>
    private static string LanguageSuffix(MediaFile file, MediaTags tags)
    {
        if (file.Kind != MediaKind.Subtitle || tags.Language is null) return "";
        return tags.BilingualLabel is null ? $".{tags.Language}" : $".{tags.Language}.{tags.BilingualLabel}";
    }

    /// <summary>
    /// 替换文件名中不允许的字符。路径分隔符在所有平台都要替换，否则 "Fate/Zero" 会变成子目录。
    /// 使用形状相同的全角字符，尽量保持剧名可读。
    /// </summary>
    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return string.Create(name.Length, (name, invalid), static (span, state) =>
        {
            for (int i = 0; i < span.Length; i++)
            {
                char c = state.name[i];
                bool replace = c is '/' or '\\' || char.IsControl(c) || Array.IndexOf(state.invalid, c) >= 0;
                span[i] = !replace ? c : c switch
                {
                    '/' => '／',
                    '\\' => '＼',
                    ':' => '：',
                    '*' => '＊',
                    '?' => '？',
                    '"' => '＂',
                    '<' => '＜',
                    '>' => '＞',
                    '|' => '｜',
                    _ => '_'
                };
            }
        });
    }
}
