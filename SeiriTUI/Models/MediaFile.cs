using SeiriTUI.Services;

namespace SeiriTUI.Models;

/// <summary>扫描到的一个媒体文件，以及它的参数、预览和处理状态。</summary>
public sealed class MediaFile(string path, MediaKind kind, MediaTags parsed, string? movieTitle = null)
{
    public string Path { get; } = path;
    public string Name { get; } = System.IO.Path.GetFileName(path);
    public string Extension { get; } = System.IO.Path.GetExtension(path);
    public MediaKind Kind { get; } = kind;

    /// <summary>字幕在压缩包里时的位置，否则为空。这时 <see cref="Path"/> 只用于显示和比较，并不存在于磁盘上。</summary>
    public ArchiveEntry? Archive { get; init; }

    /// <summary>
    /// 扫描时去掉语言后缀的主文件名，用来判断字幕、音轨与视频是否属于同一组。
    /// 移动后保持不变；每次刷新预览都会用到，因此只在创建时计算一次。
    /// </summary>
    public string BaseName { get; private init; } = SubtitleLanguage.TrimSuffixes(System.IO.Path.GetFileNameWithoutExtension(path));

    /// <summary>从文件名自动识别的参数，优先级最低。</summary>
    public MediaTags Parsed { get; private set; } = parsed;

    /// <summary>文件名开头、发布组前面的编号（"02 - [字幕组] 片名"）。它可能只是排列顺序，扫描时要看完整个列表才能确定。</summary>
    public int? LeadingNumber { get; init; }

    /// <summary>确定开头的编号就是集数。</summary>
    public void UseLeadingNumberAsEpisode() => Parsed = Parsed with { Episode = LeadingNumber };

    /// <summary>按电影理解时的片名：不会在末尾数字处截断（如 Toy Story 3）。</summary>
    public string? MovieTitle { get; } = movieTitle;

    /// <summary>
    /// 用来与视频比较的片名，越靠前越可靠。压缩包里的字幕还包括各级文件夹和压缩包上的片名：
    /// 各季片名不同的动画，经常只有文件夹写明是哪一季。
    /// </summary>
    public IReadOnlyList<string> Titles { get; init; } = parsed.ShowName is { } title ? [title] : [];

    /// <summary>文件名写明是某一集的另一个版本（[23(Non Telop Ver.)]），与正片重名时让出名称。</summary>
    public bool IsAlternateVersion { get; init; }

    /// <summary>文件名或所在文件夹写明是 PV、预告、NCOP 等花絮。</summary>
    public bool IsExtra { get; init; }

    /// <summary>用 ffprobe 或 mkvmerge 从文件内容读到的参数，比文件名识别可靠；未读取时为空。</summary>
    public MediaTags Probed { get; set; } = MediaTags.Empty;

    /// <summary>用户为此文件单独指定的参数，优先级最高。</summary>
    public MediaTags Overrides { get; set; } = MediaTags.Empty;

    /// <summary>未勾选的文件不参与处理。</summary>
    public bool IsChecked { get; set; } = true;

    public NamePreview Preview { get; set; } = NamePreview.Empty;

    /// <summary>有内容时表示目标名与其他文件冲突，执行时会跳过。</summary>
    public string? Conflict { get; set; }

    /// <summary>目标路径就是当前路径，不需要处理。</summary>
    public bool IsInPlace { get; set; }

    /// <summary>最近一次处理的结果。</summary>
    public FileState State { get; set; }

    /// <summary>跳过或失败的原因。</summary>
    public string? StateMessage { get; set; }

    /// <summary>
    /// 文件被移动后，用新位置替换列表中的条目。识别结果沿用原文件名的，避免重新解析后预览发生变化。
    /// </summary>
    public MediaFile MovedTo(string newPath) => new(newPath, Kind, Parsed, MovieTitle)
    {
        BaseName = BaseName,
        IsAlternateVersion = IsAlternateVersion,
        IsExtra = IsExtra,
        Titles = Titles,
        Probed = Probed,
        Overrides = Overrides,
        IsChecked = IsChecked,
        Preview = Preview,
        State = FileState.Done
    };
}

/// <param name="RelativePath">相对于输出根目录的目标路径</param>
/// <param name="MatchedVideo">字幕模式下匹配到的视频</param>
/// <param name="EpisodeAssumed">没有识别到集数，暂按第 1 集命名</param>
/// <param name="AlternateVersion">是这一集的另一个版本，而且用户没有另外指定集数</param>
/// <param name="VideoAmbiguous">有同一集的视频，但无法判断字幕属于哪一部动画，因此没有匹配</param>
public sealed record NamePreview(string RelativePath, MediaFile? MatchedVideo = null, bool EpisodeAssumed = false, bool AlternateVersion = false, bool VideoAmbiguous = false)
{
    public static readonly NamePreview Empty = new("");

    /// <summary>字幕只凭季和集匹配到视频，片名写法不同。与片名相同的字幕重名时让出名称。</summary>
    public bool TitleUnconfirmed { get; init; }

    /// <summary>字幕有好几季，匹配到的视频没有写季，暂按第 1 季处理。</summary>
    public bool SeasonAssumed { get; init; }

    /// <summary>字幕包里其他季或其他作品的字幕，这里没有对应的视频，不解压。内容是缺少哪种视频；其他情况为 null。</summary>
    public string? Unneeded { get; init; }

    public string FileName => System.IO.Path.GetFileName(RelativePath);
}
