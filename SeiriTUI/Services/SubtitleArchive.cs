using SeiriTUI.Models;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;
using System.Text;
using System.Text.RegularExpressions;

namespace SeiriTUI.Services;

/// <summary>压缩包中的一个文件。</summary>
/// <param name="ArchivePath">压缩包的路径</param>
/// <param name="Key">压缩包里的原始名称，只用来重新找到这个文件，可能是乱码</param>
/// <param name="Folder">所在的文件夹，以 "/" 分隔，在最外层时为空</param>
public sealed record ArchiveEntry(string ArchivePath, string Key, string Folder)
{
    /// <summary>同一个压缩包里的可执行文件（其中一个的名称），没有时为 null。字幕包里不应该有程序，用来提醒用户。</summary>
    public string? Program { get; init; }

    /// <summary>用于显示的位置，如 "字幕.zip/简体"。</summary>
    public string Location => Folder.Length == 0 ? Path.GetFileName(ArchivePath) : $"{Path.GetFileName(ArchivePath)}/{Folder}";
}

/// <summary>读取 zip、7z、rar 压缩包里的字幕。只读取，从不修改压缩包。</summary>
public static partial class SubtitleArchive
{
    /// <summary>图形字幕（sup）也很少超过 100 MB，超出很多的只可能是损坏或恶意的压缩包。</summary>
    private const long MaxSize = 512L << 20;

    /// <summary>超过这个大小才检查压缩率。</summary>
    private const long LargeSize = 256L << 20;

    /// <summary>文本字幕一般能压缩到几分之一到几十分之一，“解压炸弹”则在一千倍左右或更高。</summary>
    private const int MaxRatio = 100;

    /// <summary>一千多集、几种语言的长篇动画也只有几千个字幕。</summary>
    private const int MaxSubtitles = 10_000;

    // 分卷 rar 只需要打开第一卷，其余的会自动找到。
    [GeneratedRegex(@"\.part0*(?:[2-9]|1\d)\d*\.rar\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LaterVolume();

    // 在 Windows、macOS 或 Linux 上双击后会运行的文件。
    [GeneratedRegex(@"\.(?:exe|com|scr|pif|cpl|dll|msi|msix|appx|bat|cmd|ps1|vb[es]|jse?|ws[fh]|hta|lnk|reg|jar|app|command|pkg|dmg|sh|run|desktop|appimage|deb|rpm)[\s.]*\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProgramName();

    // 第1-2季、第一至三季、1-3季、全二季：里面有好几季。S1-S3 这样的写法由 FileNameParser 识别。
    [GeneratedRegex(@"第?\s*(?<first>[1-9一二三四五六七八九])\s*季?\s*[-~～—至到+＋&、和]\s*第?\s*[1-9一二三四五六七八九]\s*季|全\s*[1-9一二两三四五六七八九]\s*季", RegexOptions.CultureInvariant)]
    private static partial Regex SeasonRange();

    // 单独写成文件夹名的 "第2期"、"二期"。在文件名里，第 2 期也可能是综艺节目的一集。
    [GeneratedRegex(@"\A\s*第?\s*(?<season>[1-9一二三四五六七八九])\s*期\s*\z", RegexOptions.CultureInvariant)]
    private static partial Regex SeasonFolder();

    // SP、SPs、特典、NC、"第二季 SP"。"TV+SP" 里面还有正片，不算在内。
    [GeneratedRegex(@"\A(?:.*[^\s+＋&＆][\s_]+)?(?:sps?|specials?|ovas?|oads?|oavs?|nc|特典(?:映像)?|番外[篇編编]?|特[别別][篇編编]|スペシャル)\s*\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SpecialFolder();

    public static bool IsArchive(string path)
        => Path.GetExtension(path).ToLowerInvariant() is ".zip" or ".7z" or ".rar"
            && !Path.GetFileName(path).StartsWith("._", StringComparison.Ordinal)
            && !LaterVolume().IsMatch(path);

    /// <summary>列出目录（不含子目录）中的压缩包。</summary>
    public static List<string> Find(string directory)
        => [.. Directory.EnumerateFiles(directory).Where(IsArchive).OrderBy(path => Path.GetFileName(path), NaturalStringComparer.Instance)];

    /// <summary>列出压缩包中的字幕，包括各级文件夹。没有字幕（如字体包）时返回空列表；无法读取时抛出异常。</summary>
    /// <param name="programs">收集压缩包里可执行文件的名称。它们从不解压</param>
    public static List<MediaFile> Read(string archivePath, ICollection<string>? programs = null)
    {
        var undeclared = new HashSet<string>();
        using var archive = Open(archivePath, undeclared);
        var entries = archive.Entries.Where(entry => !entry.IsDirectory && !string.IsNullOrEmpty(entry.Key)).DistinctBy(entry => entry.Key).ToList();

        var legacyKeys = entries.Select(entry => entry.Key!).Where(undeclared.Contains).Select(Encoding.Latin1.GetBytes).ToList();
        var encoding = legacyKeys.Count == 0 ? null : LegacyEncoding.Detect(legacyKeys);

        RejectBomb(archivePath, archive);

        var subtitles = new List<(ArchiveEntry Entry, string[] Parts)>();
        string? program = null;
        foreach (var entry in entries)
        {
            string key = entry.Key!;
            string name = undeclared.Contains(key) ? encoding!.GetString(Encoding.Latin1.GetBytes(key)) : key;
            // 有些 Windows 工具用反斜杠分隔文件夹。文件夹只用于识别和显示，从不用来决定解压位置。
            string[] parts = [.. name.Split('/', '\\').Select(RemoveHiddenCharacters).Where(part => part.Length > 0)];
            if (parts.Length == 0 || parts[^1].StartsWith("._", StringComparison.Ordinal)) continue;
            // macOS 的程序是一个名称以 .app 结尾的文件夹。
            string? found = ProgramName().IsMatch(parts[^1]) ? parts[^1] : Array.Find(parts, part => part.EndsWith(".app", StringComparison.OrdinalIgnoreCase));
            if (found is not null)
            {
                program ??= found;
                if (programs?.Contains(found) == false) programs.Add(found);
                continue;
            }
            if (MediaScanner.GetKind(parts[^1]) != MediaKind.Subtitle) continue;
            if (entry.IsEncrypted) throw new CryptographicException("encrypted");
            if (subtitles.Count == MaxSubtitles) throw new IOException($"里面有超过 {MaxSubtitles} 个字幕，不像是正常的字幕包，没有读取");
            subtitles.Add((new ArchiveEntry(archivePath, key, string.Join('/', parts[..^1])), parts));
        }
        return MediaScanner.ResolveLeadingNumbers([.. subtitles.Select(item => Load(item.Entry with { Program = program }, item.Parts))
            .OrderBy(file => file.Archive!.Folder, NaturalStringComparer.Instance).ThenBy(file => file.Name, NaturalStringComparer.Instance)]);
    }

    private static MediaFile Load(ArchiveEntry entry, string[] parts)
    {
        var parsed = FileNameParser.Parse(parts[^1], MediaKind.Subtitle);
        var tags = parsed.Tags;
        // 字幕包常把语言、季和字幕组写在文件夹或压缩包的名称上，里面只有 "01.ass"。离文件越近的越可靠。
        List<Container> containers = [.. parts[..^1].Reverse().Select(folder => ParseContainer(folder, isFolder: true)),
            ParseContainer(RemoveHiddenCharacters(Path.GetFileNameWithoutExtension(entry.ArchivePath)), isFolder: false)];
        foreach (var (outer, _, _) in containers)
        {
            tags = tags with { Season = tags.Season ?? outer.Season, ReleaseGroup = tags.ReleaseGroup ?? outer.ReleaseGroup };
            // 双语标签必须与语言代码来自同一处。
            if (tags.Language is null) tags = tags with { Language = outer.Language, BilingualLabel = outer.BilingualLabel };
        }
        // 文件夹的名称常常不是片名（"字幕"、"TV"），不用来命名，只用来与视频的片名比较。
        tags = tags with { ShowName = tags.ShowName ?? containers[^1].Tags.ShowName };
        return new MediaFile(Path.Combine(entry.ArchivePath, parts[^1]), MediaKind.Subtitle, tags, parsed.MovieTitle)
        {
            Archive = entry,
            IsAlternateVersion = parsed.IsAlternateVersion,
            IsExtra = parsed.IsExtra || (tags.Episode is null && containers.Exists(container => container.IsExtra)),
            LeadingNumber = parsed.LeadingNumber,
            Titles = [.. new[] { parsed.Tags.ShowName }.Concat(containers.Select(container => container.Title)).OfType<string>().Distinct()]
        };
    }

    /// <param name="Title">完整的片名，包括续作编号（"Chihayafuru 2"）</param>
    /// <param name="IsExtra">里面都是花絮</param>
    private readonly record struct Container(MediaTags Tags, string? Title, bool IsExtra = false);

    // 专门放花絮的文件夹
    [GeneratedRegex(@"\A(?:pvs?|cms?|menus?|nc(?:op|ed)s?|trailers?|previews?|[予预預]告[編编篇片]?|花絮)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExtraFolder();

    /// <summary>文件夹名称写明的季，特别篇为 0。</summary>
    public static int? SeasonOfFolder(string name) => ParseContainer(name, isFolder: true).Tags.Season;

    /// <summary>读取文件夹或压缩包名称上的语言、季、字幕组和片名。</summary>
    private static Container ParseContainer(string name, bool isFolder)
    {
        name = name.Trim();
        // 单独一个字在文件名里容易误判，作为文件夹名称时含义很明确。
        if (name is "简" or "簡") return new Container(MediaTags.Empty with { Language = "zh-Hans" }, null);
        if (name is "繁") return new Container(MediaTags.Empty with { Language = "zh-Hant" }, null);

        // 写明有好几季时，没有写季的字幕是其中的第一季。
        name = SeasonRange().Replace(name, match => $" 第{(match.Groups["first"] is { Success: true } first ? first.Value : "1")}季 ");
        name = SeasonFolder().Replace(name, "第${season}季");
        // "03 - OVA" 开头的是排列顺序。"86 - Eighty Six" 的编号却是片名，所以只用来判断文件夹的类别，片名仍然保留编号。
        string category = (isFolder ? FileNameParser.WithoutOrderPrefix(name) : null) ?? name;
        var parsed = FileNameParser.Parse(name + ".ass", MediaKind.Subtitle);
        var tags = parsed.Tags;
        // 文件夹不会只有一集，末尾的数字是续作编号，不是集数。
        string? title = tags.Season is null && tags.EpisodeEnd is null ? parsed.MovieTitle ?? tags.ShowName : tags.ShowName;
        if (isFolder && SpecialFolder().IsMatch(category)) tags = tags with { Season = 0 };
        else if (tags.Season is null && title is not null) tags = tags with { Season = FileNameParser.SequelNumber(title) };
        return new Container(tags, title, isFolder && ExtraFolder().IsMatch(category.Trim()));
    }

    /// <summary>
    /// 依次读出指定的文件。7z 和 solid 格式的 rar 把所有文件压缩在一起，逐个打开时每次都要从头解压，
    /// 因此按压缩包内的顺序只读一遍。
    /// </summary>
    /// <param name="read">参数为原始名称，以及把内容完整写入流的方法；返回 false 时不再继续</param>
    public static void ReadEntries(string archivePath, IReadOnlySet<string> keys, Func<string, Action<Stream>, bool> read)
    {
        using var archive = Open(archivePath);
        // 扫描之后压缩包可能被换掉，因此解压前再检查一次。
        RejectBomb(archivePath, archive);
        if (archive.IsSolid || archive.Type == ArchiveType.SevenZip)
        {
            using var reader = archive.ExtractAllEntries();
            while (reader.MoveToNextEntry())
            {
                if (IsWanted(reader.Entry) && !read(reader.Entry.Key!, output => Copy(reader.Entry, reader.OpenEntryStream, output))) return;
            }
            return;
        }
        foreach (var entry in archive.Entries)
        {
            if (IsWanted(entry) && !read(entry.Key!, output => Copy(entry, entry.OpenEntryStream, output))) return;
        }

        bool IsWanted(IEntry entry) => !entry.IsDirectory && entry.Key is { } key && keys.Contains(key);
    }

    /// <summary>
    /// 拒绝“解压炸弹”：很小的压缩包，解压后却能占满硬盘。跳过的文件也要计算在内，7z 必须先解压它们才能读到后面的字幕。
    /// </summary>
    private static void RejectBomb(string archivePath, IArchive archive)
    {
        decimal total = archive.Entries.Sum(entry => (decimal)Math.Max(0, entry.Size));
        if (total > LargeSize && total / Math.Max(1, new FileInfo(archivePath).Length) > MaxRatio)
            throw new IOException($"解压后有 {total / (1 << 20):0} MB，远超正常的压缩率，可能是恶意压缩包，没有读取");
    }

    /// <summary>
    /// 确认内容是字幕后才写入，并核对大小和校验值。下载不完整的压缩包有时能正常解压，得到的内容却是错的。
    /// </summary>
    private static void Copy(IEntry entry, Func<Stream> open, Stream output)
    {
        if (entry.Size > MaxSize) throw new IOException($"解压后有 {entry.Size >> 20} MB，不像是字幕，未解压");
        using var input = open();
        var buffer = new byte[SubtitleContent.HeadSize];
        int count = input.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        string extension = Path.GetExtension(entry.Key!);
        if (!SubtitleContent.IsSubtitle(extension, buffer.AsSpan(0, count))) throw NotSubtitle();
        bool isText = !extension.Equals(".sup", StringComparison.OrdinalIgnoreCase);
        byte[] start = buffer[..2];

        long total = 0;
        uint crc = uint.MaxValue;
        for (; count > 0; count = input.Read(buffer))
        {
            if (isText && SubtitleContent.HasBinaryData(start, buffer.AsSpan(0, count))) throw NotSubtitle();
            total += count;
            if (total > entry.Size) break;
            crc = UpdateCrc(crc, buffer.AsSpan(0, count));
            output.Write(buffer, 0, count);
        }
        // 有的压缩包没有记录校验值，这时读到的是 0。
        if (total != entry.Size || (entry.Crc != 0 && (uint)entry.Crc != ~crc)) throw new InvalidFormatException("checksum");

        static IOException NotSubtitle() => new("内容不是字幕，可能已损坏或是伪装的文件，没有解压");
    }

    private static readonly uint[] CrcTable = [.. Enumerable.Range(0, 256).Select(i =>
    {
        uint value = (uint)i;
        for (int bit = 0; bit < 8; bit++) value = (value & 1) != 0 ? 0xEDB88320 ^ (value >> 1) : value >> 1;
        return value;
    })];

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte value in data) crc = CrcTable[(byte)(crc ^ value)] ^ (crc >> 8);
        return crc;
    }

    /// <summary>把读取压缩包时的异常转换成用户能看懂的原因。</summary>
    public static string Describe(Exception exception) => exception switch
    {
        CryptographicException => "压缩包有密码，请先手动解压",
        MultiVolumeExtractionException or MultipartStreamRequiredException or IncompleteArchiveException => "分卷压缩包不完整",
        FileNotFoundException or DirectoryNotFoundException => "找不到压缩包",
        IOException or UnauthorizedAccessException => exception.Message,
        // 解压库遇到损坏的数据时会抛出各种异常，具体类型对用户没有意义。
        _ => "压缩包已损坏，或不是支持的格式"
    };

    /// <param name="undeclared">收集没有写明编码的名称。这些名称先按 Latin-1 保留原始字节，之后再统一判断编码</param>
    private static IArchive Open(string path, HashSet<string>? undeclared = null) => ArchiveFactory.OpenArchive(new FileInfo(path), new ReaderOptions
    {
        ArchiveEncoding = new ArchiveEncoding
        {
            CustomDecoder = (bytes, index, count, type) =>
            {
                if (type == EncodingType.UTF8) return Encoding.UTF8.GetString(bytes, index, count);
                string raw = Encoding.Latin1.GetString(bytes, index, count);
                undeclared?.Add(raw);
                return raw;
            }
        }
    });

    /// <summary>
    /// 去掉看不见的字符：控制字符能改变终端的显示；反转文字方向的字符能把 "ssa.exe" 显示成 "exe.ass"。
    /// </summary>
    private static string RemoveHiddenCharacters(string text) => text.Any(IsHidden) ? string.Concat(text.Where(c => !IsHidden(c))) : text;

    private static bool IsHidden(char c) => char.IsControl(c)
        || c is '\u061C' or '\u200B' or '\u200E' or '\u200F' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\uFEFF';
}
