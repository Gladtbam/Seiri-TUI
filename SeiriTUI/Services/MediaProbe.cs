using SeiriTUI.Models;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace SeiriTUI.Services;

public interface IMediaProbe
{
    /// <summary>正在使用的工具名称，用于界面提示。</summary>
    string ToolName { get; }

    /// <summary>读取文件真实的分辨率、编码、色深和声道；读取失败时返回 null，由文件名识别兜底。</summary>
    Task<MediaTags?> ReadAsync(string path, CancellationToken cancellationToken);
}

/// <summary>通过系统中已安装的 ffprobe（ffmpeg）或 mkvmerge（mkvtoolnix）读取媒体信息。</summary>
public sealed class MediaProbe : IMediaProbe
{
    // 网络盘或损坏的文件可能让工具长时间不返回。
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly string _executable;
    private readonly string[] _arguments;
    private readonly Func<JsonElement, MediaTags> _read;

    private MediaProbe(string toolName, string executable, string[] arguments, Func<JsonElement, MediaTags> read)
    {
        ToolName = toolName;
        _executable = executable;
        _arguments = arguments;
        _read = read;
    }

    public string ToolName { get; }

    /// <summary>查找可用的工具。优先使用 ffprobe：它支持所有容器，并且直接给出色深。都没有安装时返回 null。</summary>
    public static MediaProbe? Detect() => Detect(SearchDirectories());

    public static MediaProbe? Detect(IEnumerable<string> directories)
    {
        var searched = directories.ToList();
        if (FindExecutable("ffprobe", searched) is { } ffprobe)
        {
            return new MediaProbe("ffprobe", ffprobe,
            [
                "-v", "error", "-print_format", "json", "-show_entries",
                "stream=codec_type,codec_name,pix_fmt,width,height,channels:stream_disposition=default,attached_pic"
            ], ReadFfprobe);
        }
        return FindExecutable("mkvmerge", searched) is { } mkvmerge
            ? new MediaProbe("mkvmerge", mkvmerge, ["-J"], ReadMkvmerge)
            : null;
    }

    public async Task<MediaTags?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Timeout);

        var start = new ProcessStartInfo(_executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // 不能让子进程继承终端输入，否则会抢走界面的按键。
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string argument in _arguments) start.ArgumentList.Add(argument);
        start.ArgumentList.Add(path);

        try
        {
            using var process = Process.Start(start);
            if (process is null) return null;
            try
            {
                process.StandardInput.Close();
                var output = process.StandardOutput.ReadToEndAsync(limit.Token);
                // 必须同时读取错误输出，否则管道写满后子进程会一直等待。
                var errors = process.StandardError.ReadToEndAsync(limit.Token);
                await Task.WhenAll(output, errors).ConfigureAwait(false);
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                using var document = JsonDocument.Parse(await output.ConfigureAwait(false));
                return _read(document.RootElement);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                cancellationToken.ThrowIfCancellationRequested();
                return null;
            }
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // ---------- 查找工具 ----------

    private static IEnumerable<string> SearchDirectories()
    {
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            yield return directory;

        // MKVToolNix 在 Windows 上的安装程序不会把自己加入 PATH。
        if (OperatingSystem.IsWindows())
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MKVToolNix");
    }

    private static string? FindExecutable(string name, IEnumerable<string> directories)
    {
        string fileName = OperatingSystem.IsWindows() ? $"{name}.exe" : name;
        return directories.Select(directory => Path.Combine(directory, fileName)).FirstOrDefault(File.Exists);
    }

    // ---------- 解析输出 ----------

    public static MediaTags ReadFfprobe(JsonElement root)
    {
        var streams = Items(root, "streams").ToList();
        // 封面图片也会以视频流的形式出现。
        var video = streams.FirstOrDefault(s => Text(s, "codec_type") == "video" && Disposition(s, "attached_pic") != 1);
        var audio = PreferDefault(streams.Where(s => Text(s, "codec_type") == "audio"), s => Disposition(s, "default") == 1);

        return new MediaTags
        {
            Resolution = ResolutionName(Integer(video, "width"), Integer(video, "height")),
            VideoCodec = VideoCodecName(Text(video, "codec_name")),
            BitDepth = PixelFormatDepth(Text(video, "pix_fmt")),
            AudioCodec = AudioCodecName(Text(audio, "codec_name")),
            AudioChannel = ChannelName(Integer(audio, "channels"))
        };

        static int? Disposition(JsonElement stream, string name)
            => stream.TryGetProperty("disposition", out var disposition) ? Integer(disposition, name) : null;
    }

    public static MediaTags ReadMkvmerge(JsonElement root)
    {
        var tracks = Items(root, "tracks").ToList();
        var video = tracks.FirstOrDefault(t => Text(t, "type") == "video");
        var audio = PreferDefault(tracks.Where(t => Text(t, "type") == "audio"),
            t => Properties(t).TryGetPropertyOrNull("default_track") is { ValueKind: JsonValueKind.True });
        string[] size = (Text(Properties(video), "pixel_dimensions") ?? "").Split('x');
        string? codecId = Text(Properties(video), "codec_id");

        return new MediaTags
        {
            Resolution = size.Length == 2 && int.TryParse(size[0], out int width) && int.TryParse(size[1], out int height)
                ? ResolutionName(width, height) : null,
            VideoCodec = VideoCodecName(codecId switch
            {
                "V_MPEGH/ISO/HEVC" or "hev1" or "hvc1" => "hevc",
                "V_MPEG4/ISO/AVC" or "avc1" => "h264",
                "V_AV1" or "av01" => "av1",
                "V_VP9" => "vp9",
                _ => null
            }),
            BitDepth = CodecPrivateDepth(codecId, Text(Properties(video), "codec_private_data")),
            AudioCodec = AudioCodecName(Text(Properties(audio), "codec_id") switch
            {
                "A_FLAC" => "flac",
                "A_OPUS" => "opus",
                "A_VORBIS" => "vorbis",
                "A_AC3" or "ac-3" => "ac3",
                "A_EAC3" or "ec-3" => "eac3",
                "A_TRUEHD" => "truehd",
                "A_MPEG/L3" => "mp3",
                { } id when id.StartsWith("A_AAC", StringComparison.Ordinal) || id == "mp4a" => "aac",
                { } id when id.StartsWith("A_DTS", StringComparison.Ordinal) => "dts",
                { } id when id.StartsWith("A_PCM", StringComparison.Ordinal) => "pcm",
                _ => null
            }),
            AudioChannel = ChannelName(Integer(Properties(audio), "audio_channels"))
        };
    }

    /// <summary>
    /// 归入常用的分辨率档位。画面常被裁掉黑边（1920x800 仍是 1080p），4:3 画面又较窄（1440x1080），
    /// 所以宽或高任意一边达到即可。
    /// </summary>
    public static string? ResolutionName(int? width, int? height)
    {
        if (width is not > 0 || height is not > 0) return null;
        ReadOnlySpan<(int Width, int Height, string Name)> tiers =
            [(7000, 4000, "4320p"), (3200, 1800, "2160p"), (2400, 1350, "1440p"), (1800, 1000, "1080p"), (1200, 700, "720p"), (1000, 560, "576p")];
        foreach (var tier in tiers)
            if (width >= tier.Width || height >= tier.Height) return tier.Name;
        return "480p";
    }

    private static string? VideoCodecName(string? codec) => codec switch
    {
        "hevc" => "x265",
        "h264" => "x264",
        "av1" => "AV1",
        "vp9" => "VP9",
        _ => null
    };

    private static string? AudioCodecName(string? codec) => codec switch
    {
        "aac" => "AAC",
        "flac" => "FLAC",
        "ac3" => "AC-3",
        "eac3" => "E-AC-3",
        "truehd" => "TrueHD",
        "dts" => "DTS",
        "opus" => "OPUS",
        "mp3" => "MP3",
        "vorbis" => "Vorbis",
        { } name when name.StartsWith("pcm", StringComparison.Ordinal) => "PCM",
        _ => null
    };

    private static string? ChannelName(int? channels) => channels switch
    {
        1 => "1.0",
        2 => "2.0",
        3 => "2.1",
        6 => "5.1",
        7 => "6.1",
        8 => "7.1",
        _ => null
    };

    /// <summary>例如 yuv420p10le 为 10bit，yuv420p 为 8bit。</summary>
    private static string? PixelFormatDepth(string? format)
    {
        if (string.IsNullOrEmpty(format)) return null;
        return format.Contains("12le") || format.Contains("12be") || format == "p012le" ? "12bit"
            : format.Contains("10le") || format.Contains("10be") ? "10bit"
            : format.StartsWith("yuv", StringComparison.Ordinal) || format.StartsWith("nv", StringComparison.Ordinal) ? "8bit"
            : null;
    }

    /// <summary>mkvmerge 不直接给出色深，需要从编码器配置（hvcC / avcC / av1C）中读取。</summary>
    private static string? CodecPrivateDepth(string? codecId, string? hex)
    {
        if (hex is null || hex.Length % 2 != 0 || !hex.All(char.IsAsciiHexDigit)) return null;
        byte[] data = Convert.FromHexString(hex);
        int? depth = codecId switch
        {
            "V_MPEGH/ISO/HEVC" when data.Length > 17 => 8 + (data[17] & 0b111),
            // 100 是 High，110 是 High 10；更高的档次色深不固定，不猜。
            "V_MPEG4/ISO/AVC" when data.Length > 1 => data[1] switch { <= 100 => 8, 110 => 10, _ => null },
            "V_AV1" when data.Length > 2 => (data[2] & 0x40) == 0 ? 8 : (data[2] & 0x20) == 0 ? 10 : 12,
            _ => null
        };
        return depth is null ? null : $"{depth}bit";
    }

    // ---------- JSON 辅助 ----------

    private static JsonElement PreferDefault(IEnumerable<JsonElement> tracks, Func<JsonElement, bool> isDefault)
    {
        var list = tracks.ToList();
        return list.Exists(t => isDefault(t)) ? list.Find(t => isDefault(t)) : list.FirstOrDefault();
    }

    private static IEnumerable<JsonElement> Items(JsonElement parent, string name)
        => parent.TryGetPropertyOrNull(name) is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray() : [];

    private static JsonElement Properties(JsonElement track) => track.TryGetPropertyOrNull("properties") ?? default;

    private static string? Text(JsonElement parent, string name)
        => parent.TryGetPropertyOrNull(name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static int? Integer(JsonElement parent, string name)
        => parent.TryGetPropertyOrNull(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out int number) ? number : null;
}

internal static class JsonElementExtensions
{
    /// <summary>对象不存在（default）或没有该属性时返回 null，而不是抛出异常。</summary>
    public static JsonElement? TryGetPropertyOrNull(this JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;
}
