namespace SeiriTUI.Models;

/// <summary>
/// 一组命名参数。此文件、全局、媒体信息、文件名识别各级参数都用这个类型表示，null 表示该级未指定。
/// </summary>
public sealed record MediaTags
{
    public static readonly MediaTags Empty = new();

    public string? ShowName { get; init; }
    public int? Season { get; init; }
    public int? Episode { get; init; }

    /// <summary>多集文件的结束集，仅在 <see cref="Episode"/> 有值时有意义。</summary>
    public int? EpisodeEnd { get; init; }

    public string? Resolution { get; init; }
    public string? Quality { get; init; }
    public string? VideoCodec { get; init; }
    public string? BitDepth { get; init; }
    public string? AudioCodec { get; init; }
    public string? AudioChannel { get; init; }
    public string? ReleaseGroup { get; init; }
    public string? Language { get; init; }

    /// <summary>双语字幕标签（如"简日双语"），只会由自动识别产生。</summary>
    public string? BilingualLabel { get; init; }

    /// <summary>
    /// 按优先级从高到低合并。集数的起止必须来自同一级，否则手动指定的起始集会与识别出的结束集错误组合。
    /// </summary>
    public static MediaTags Merge(params ReadOnlySpan<MediaTags> tiers)
    {
        var result = Empty;
        foreach (var tier in tiers)
        {
            result = new MediaTags
            {
                ShowName = Pick(result.ShowName, tier.ShowName),
                Season = result.Season ?? tier.Season,
                Episode = result.Episode ?? tier.Episode,
                EpisodeEnd = result.Episode is null ? tier.EpisodeEnd : result.EpisodeEnd,
                Resolution = Pick(result.Resolution, tier.Resolution),
                Quality = Pick(result.Quality, tier.Quality),
                VideoCodec = Pick(result.VideoCodec, tier.VideoCodec),
                BitDepth = Pick(result.BitDepth, tier.BitDepth),
                AudioCodec = Pick(result.AudioCodec, tier.AudioCodec),
                AudioChannel = Pick(result.AudioChannel, tier.AudioChannel),
                ReleaseGroup = Pick(result.ReleaseGroup, tier.ReleaseGroup),
                Language = Pick(result.Language, tier.Language),
                BilingualLabel = Pick(result.BilingualLabel, tier.BilingualLabel)
            };
        }
        return result;
    }

    private static string? Pick(string? higher, string? lower)
        => !string.IsNullOrWhiteSpace(higher) ? higher : string.IsNullOrWhiteSpace(lower) ? null : lower.Trim();
}
