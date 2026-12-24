using SeiriTUI.Models;

namespace SeiriTUI.Services;

/// <summary>列出目录（不含子目录）中支持的媒体文件，并解析文件名。</summary>
public static class MediaScanner
{
    public static List<MediaFile> Scan(string directory)
        => Directory.EnumerateFiles(directory)
            // "._" 开头的是 macOS 在外置盘和网络盘上生成的附属文件，扩展名相同但不是媒体。
            .Where(path => !Path.GetFileName(path).StartsWith("._", StringComparison.Ordinal))
            .Where(path => GetKind(path) is not null)
            .OrderBy(path => Path.GetFileName(path), NaturalStringComparer.Instance)
            .Select(Load)
            .ToList();

    public static MediaFile Load(string path)
    {
        var kind = GetKind(path) ?? throw new ArgumentException($"不支持的文件类型：{path}", nameof(path));
        var parsed = FileNameParser.Parse(Path.GetFileName(path), kind);
        return new MediaFile(path, kind, parsed.Tags, parsed.MovieTitle) { IsAlternateVersion = parsed.IsAlternateVersion };
    }

    public static MediaKind? GetKind(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mp4" or ".mkv" or ".ts" or ".avi" => MediaKind.Video,
        ".ass" or ".srt" or ".sup" or ".vtt" => MediaKind.Subtitle,
        ".mka" or ".flac" => MediaKind.Audio,
        _ => null
    };
}
