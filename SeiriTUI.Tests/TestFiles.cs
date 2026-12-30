using SeiriTUI.Models;
using SeiriTUI.Services;

namespace SeiriTUI.Tests;

/// <summary>构造测试数据的辅助方法。</summary>
internal static class TestFiles
{
    public const string Root = "/media";

    /// <summary>按文件名解析得到的文件，与扫描的结果相同，但不需要真实存在。</summary>
    public static MediaFile Parsed(string name) => MediaScanner.Load(Path.Combine(Root, name));

    /// <summary>压缩包 subs.zip 里的字幕，压缩包不需要真实存在。</summary>
    public static MediaFile Archived(string name)
    {
        string archive = Path.Combine(Root, "subs.zip");
        return new MediaFile(Path.Combine(archive, name), MediaKind.Subtitle, FileNameParser.Parse(name, MediaKind.Subtitle).Tags) { Archive = new ArchiveEntry(archive, name, "") };
    }

    /// <summary>不经过解析、直接指定识别结果的文件。</summary>
    public static MediaFile Raw(string name, MediaTags? parsed = null, MediaTags? overrides = null)
        => new(Path.Combine(Root, name), MediaScanner.GetKind(name) ?? MediaKind.Video, parsed ?? MediaTags.Empty)
        {
            Overrides = overrides ?? MediaTags.Empty
        };

    public static string NameOf(MediaFile file, WorkMode mode = WorkMode.Series, MediaTags? global = null, int? startEpisode = null, bool seasonFolder = false)
        => NameBuilder.Build([file], new NamingOptions(mode, global ?? MediaTags.Empty, startEpisode, seasonFolder))[0].RelativePath;

    public static NamePreview[] Build(WorkMode mode, params MediaFile[] files)
        => NameBuilder.Build(files, new NamingOptions(mode, MediaTags.Empty));
}

/// <summary>测试结束后自动删除的临时目录。</summary>
internal sealed class TemporaryDirectory : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("seiri-tests-");
    private readonly DirectoryInfo _directory;

    // 视频所在文件夹的名称会参与匹配，而随机名称偶尔恰好像季或特别篇（"seiri-tests-vuigxoia.sp4"），所以里面再建一层固定名称的。
    public TemporaryDirectory() => _directory = _root.CreateSubdirectory("files");

    // macOS 的临时目录经过符号链接，统一成真实路径便于比较。
    public string FullName => _directory.FullName;

    public string this[string name] => Path.Combine(FullName, name);

    public string Write(string name, string? content = null)
    {
        string path = this[name];
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content ?? $"内容：{name}");
        return path;
    }

    /// <summary>目录里的所有文件，在任何系统上都用 "/" 分隔文件夹。</summary>
    public string[] Names() => [.. Directory.GetFiles(FullName, "*", SearchOption.AllDirectories)
        .Select(path => Path.GetRelativePath(FullName, path).Replace(Path.DirectorySeparatorChar, '/')).Order(StringComparer.Ordinal)];

    public void Dispose() => _root.Delete(recursive: true);
}
