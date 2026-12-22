using SeiriTUI.Models;

namespace SeiriTUI.Views;

/// <summary>参数表格的一列。</summary>
/// <param name="Options">可选值；为 null 时是自由输入的文本框</param>
/// <param name="IsTechnical">画质与编码参数。窄屏时换到第二行，字幕模式下隐藏</param>
public sealed record TagField(
    string Header,
    int Width,
    Func<MediaTags, string?> Get,
    Func<MediaTags, string?, MediaTags> Set,
    string[]? Options = null,
    bool IsTechnical = false,
    bool IsEpisodic = false)
{
    public static readonly TagField ShowName = new("名称", 16, t => t.ShowName, (t, v) => t with { ShowName = v });
    public static readonly TagField Season = new("季", 4, t => t.Season?.ToString(), (t, v) => t with { Season = ParseNumber(v) }, IsEpisodic: true);
    public static readonly TagField Episode = new("集", 7, FormatEpisode, SetEpisode, IsEpisodic: true);
    public static readonly TagField Language = new("字幕语言", 9, t => t.Language, (t, v) => t with { Language = v });
    public static readonly TagField ReleaseGroup = new("发布组", 14, t => t.ReleaseGroup, (t, v) => t with { ReleaseGroup = v });

    public static readonly TagField Resolution = new("分辨率", 7, t => t.Resolution, (t, v) => t with { Resolution = v },
        ["2160p", "1440p", "1080p", "720p", "576p", "480p"], IsTechnical: true);
    public static readonly TagField Quality = new("来源", 7, t => t.Quality, (t, v) => t with { Quality = v },
        ["WEBDL", "WEBRip", "BD", "BDRip", "HDTV", "TVRip", "DVD", "DVDRip"], IsTechnical: true);
    public static readonly TagField VideoCodec = new("视频编码", 8, t => t.VideoCodec, (t, v) => t with { VideoCodec = v },
        ["x264", "x265", "AV1", "VP9"], IsTechnical: true);
    public static readonly TagField BitDepth = new("色深", 6, t => t.BitDepth, (t, v) => t with { BitDepth = v },
        ["8bit", "10bit", "12bit"], IsTechnical: true);
    public static readonly TagField AudioCodec = new("音频编码", 8, t => t.AudioCodec, (t, v) => t with { AudioCodec = v },
        ["AAC", "FLAC", "AC-3", "E-AC-3", "TrueHD", "DTS", "OPUS", "MP3", "Vorbis", "PCM"], IsTechnical: true);
    public static readonly TagField AudioChannel = new("声道", 5, t => t.AudioChannel, (t, v) => t with { AudioChannel = v },
        ["1.0", "2.0", "2.1", "5.1", "6.1", "7.1"], IsTechnical: true);

    public static readonly TagField[] All =
        [ShowName, Season, Episode, Language, ReleaseGroup, Resolution, Quality, VideoCodec, BitDepth, AudioCodec, AudioChannel];

    public bool IsVisibleIn(WorkMode mode) => mode switch
    {
        WorkMode.Movie => !IsEpisodic,
        WorkMode.Subtitle => !IsTechnical,
        _ => true
    };

    public static int? ParseNumber(string? text) => int.TryParse(text, out int number) && number >= 0 ? number : null;

    private static string? FormatEpisode(MediaTags tags)
        => tags.EpisodeEnd is { } end ? $"{tags.Episode}-{end}" : tags.Episode?.ToString();

    /// <summary>接受 "5" 或 "5-8"。</summary>
    private static MediaTags SetEpisode(MediaTags tags, string? text)
    {
        string[] parts = (text ?? "").Split('-', 2);
        int? first = ParseNumber(parts[0]);
        return tags with { Episode = first, EpisodeEnd = first is not null && parts.Length > 1 ? ParseNumber(parts[1]) : null };
    }
}
