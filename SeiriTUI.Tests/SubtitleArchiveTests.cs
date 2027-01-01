using FluentAssertions;
using SeiriTUI.Models;
using SeiriTUI.Services;
using SeiriTUI.ViewModels;
using SeiriTUI.Views;
using System.IO.Compression;
using System.Text;

namespace SeiriTUI.Tests;

/// <summary>读取和解压真实的压缩包，确认只写入目标文件、不覆盖、不改动压缩包。</summary>
public sealed class SubtitleArchiveTests : IDisposable
{
    // 内容相同：繁體/[Grp] Show [01].ass、繁體/[Grp] Show [02].ass 和 a.ttf。
    // .NET 不能创建这两种格式，因此直接保存。7z 把三个文件压缩在一起；rar 是 RAR5，只存储不压缩。
    private const string SevenZip =
        "N3q8ryccAAPaDUio0gAAAAAAAAAiAAAAAAAAAPKAlvUALZTIy0eJ8uvnJMnF5sIdLF9WSo1Zcg/q9Sem1kN98UZJLW7WxDqWEMGxnLhFv//sWQAAAACBMweuD9E9XiygkKB3sP6Th+GqHydqLU+FVDVFzKTEcO7tmg0P7PyK5XsZxdnm4L3Ut1y90JtJivcpg4GU2Y5qotkTxG35YxraCWvXVzBMeTfdAHz3ijkG7aaX+2wEVqPs6h4S7GjGoJQLpqmP/65BUZoTjWZTqENbAlCAk769r9qi7XKUqdIBI+EgDf0rzJ3cGBn+iSaf//SE0AAXBjQBCYCeAAcLAQABIwMBAQVdAACAAAyBAwoBDlBuvQAA";
    private const string Rar =
        "UmFyIRoHAQDFGjMyAwEAAD0Wl+8nAgIbBBsgcEaI8AABGue5gemrlC9bR3JwXSBTaG93IFswMV0uYXNzW1NjcmlwdCBJbmZvXQpUaXRsZTogZmlyc3QKF1WVticCAhwEHCBhuoaNAAEa57mB6auUL1tHcnBdIFNob3cgWzAyXS5hc3NbU2NyaXB0IEluZm9dClRpdGxlOiBzZWNvbmQKomX14BICAgQEBCDSCJTQAAEFYS50dGZmb250GbI6NQMFAAA=";

    static SubtitleArchiveTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private readonly TemporaryDirectory _directory = new();
    private readonly FileTransferService _service = new();

    public void Dispose() => _directory.Dispose();

    private static string Content(string entry) => $"[Script Info]\nTitle: {entry}\n";

    /// <summary>创建指定内容的压缩包，用来模拟恶意文件。样本只有文件头，不能运行。</summary>
    private string ZipBytes(string name, params (string Entry, byte[] Content)[] entries)
    {
        using var zip = new ZipArchive(File.Create(_directory[name]), ZipArchiveMode.Create);
        foreach (var (entry, content) in entries)
        {
            using var stream = zip.CreateEntry(entry).Open();
            stream.Write(content);
        }
        return _directory[name];
    }

    /// <param name="encoding">不是 UTF-8 时，zip 里不会写明文件名的编码，与中文 Windows 上的旧工具相同</param>
    private string Zip(string name, string? encoding, params string[] entries)
    {
        using var zip = new ZipArchive(File.Create(_directory[name]), ZipArchiveMode.Create, leaveOpen: false, encoding is null ? null : Encoding.GetEncoding(encoding));
        foreach (string entry in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry, CompressionLevel.NoCompression).Open());
            writer.Write(Content(entry));
        }
        return _directory[name];
    }

    private async Task<Dictionary<string, string?>> Extract(string archive, Func<MediaFile, string?> destination)
    {
        var files = SubtitleArchive.Read(archive).Where(file => destination(file) is not null).ToList();
        var results = new Dictionary<string, string?>();
        await _service.ExtractAsync(archive, files.ToDictionary(file => file.Archive!.Key, file => _directory[destination(file)!]),
            (key, error) => results.Add(files.Single(file => file.Archive!.Key == key).Name, error), TestContext.Current.CancellationToken);
        return results;
    }

    // ---------- 读取 ----------

    [Theory]
    [InlineData("gb18030", "[某字幕组] 某动画 第01集.ass", "简体/第02集.ass")]
    [InlineData("gb18030", "[某字幕組] 億萬個優勝們 第01話.ass", "這個價錢/第02話.ass")] // 简体系统上打包的繁体名称
    [InlineData("big5", "[某字幕組] 某動畫 第01話.ass", "繁體中文/第02話.ass")]
    [InlineData("shift_jis", "アニメ 第01話「はじまり」.ass", "日本語字幕/第02話.ass")]
    [InlineData("utf-8", "[某字幕组] 某动画 第01集.ass", "简体/第02集.ass")]
    [InlineData(null, "Show 01.ass", "简体/繁體/日本語 02.ass")]
    public void NamesAreReadableWhateverTheEncoding(string? encoding, string first, string second)
    {
        var files = SubtitleArchive.Read(Zip("a.zip", encoding, first, second));

        files.Select(file => $"{file.Archive!.Location}/{file.Name}").Should().Equal($"a.zip/{first}", $"a.zip/{second}");
        files.Select(file => file.Parsed.Episode).Should().Equal(1, 2);
    }

    [Theory]
    [InlineData("a.7z", SevenZip)]
    [InlineData("a.rar", Rar)]
    public async Task ReadsSevenZipAndRar(string name, string content)
    {
        File.WriteAllBytes(_directory[name], Convert.FromBase64String(content));

        var files = SubtitleArchive.Read(_directory[name]);
        files.Select(file => file.Name).Should().Equal("[Grp] Show [01].ass", "[Grp] Show [02].ass");
        files.Should().OnlyContain(file => file.Parsed.Language == "zh-Hant" && file.Archive!.Folder == "繁體");

        // 只要第 2 个，确认跳过前面的文件后内容仍然正确。
        (await Extract(_directory[name], file => file.Parsed.Episode == 2 ? "out.ass" : null)).Values.Should().Equal([null]);
        File.ReadAllText(_directory["out.ass"]).Should().Be("[Script Info]\nTitle: second\n");
    }

    [Theory]
    [InlineData("简体/01.ass", "zh-Hans", null, null)]
    [InlineData("繁/01.ass", "zh-Hant", null, null)]
    [InlineData("CHS&JPN/01.ass", "zh-Hans", "简日双语", null)]
    [InlineData("S2/BIG5/01.ass", "zh-Hant", null, 2)]
    [InlineData("第二季/简体/S03E01.cht.ass", "zh-Hant", null, 3)] // 文件自己写明的优先
    [InlineData("字幕/01.ass", null, null, null)]
    [InlineData("第2期/01.ass", null, null, 2)]
    [InlineData("二期/01.ass", null, null, 2)]
    [InlineData("第1-2季/01.ass", null, null, 1)]
    [InlineData("第1-2季/第二季/01.ass", null, null, 2)]
    [InlineData("第二季/SP/01.ass", null, null, 0)]
    [InlineData("第二季 SP/01.ass", null, null, 0)]
    [InlineData("S1/SPs/01.ass", null, null, 0)]
    [InlineData("特典/01.ass", null, null, 0)]
    [InlineData("TV+SP/01.ass", null, null, null)] // 里面还有正片
    [InlineData("Show 2/01.ass", null, null, 2)]
    [InlineData("[Sub] Show III [01-12][CHS]/01.ass", "zh-Hans", null, 3)]
    [InlineData("Disc 2/01.ass", null, null, null)]
    [InlineData("Vol.2/01.ass", null, null, null)]
    public void FoldersSupplyWhatTheFileNameOmits(string entry, string? language, string? label, int? season)
    {
        var tags = SubtitleArchive.Read(Zip("subs.zip", null, entry)).Single().Parsed;
        (tags.Language, tags.BilingualLabel, tags.Season).Should().Be((language, label, season));
    }

    [Theory]
    [InlineData("影之实力者 第1-2季.zip")]
    [InlineData("影之实力者 第一至三季.zip")]
    [InlineData("影之实力者 全二季.zip")]
    [InlineData("影之实力者 S1+S2.zip")]
    public void SeasonRangeIsNotPartOfTheTitle(string archive)
    {
        var tags = SubtitleArchive.Read(Zip(archive, null, "01.ass")).Single().Parsed;
        (tags.ShowName, tags.Season).Should().Be(("影之实力者", 1));
    }

    [Fact]
    public void ArchiveNameSuppliesTheShowGroupSeasonAndLanguage()
    {
        var tags = SubtitleArchive.Read(Zip("[SweetSub] Some Show S2 [BDRip][CHS].zip", null, "01.ass")).Single().Parsed;
        (tags.ShowName, tags.ReleaseGroup, tags.Season, tags.Episode, tags.Language).Should().Be(("Some Show", "SweetSub", 2, 1, "zh-Hans"));
    }

    [Fact]
    public void OnlySubtitlesAreListed()
        => SubtitleArchive.Read(Zip("a.zip", null, "Show 10.ass", "Show 2.srt", "Fonts/a.ttf", "Show 01.mkv", "说明.txt", "__MACOSX/._Show 2.srt"))
            .Select(file => file.Name).Should().Equal("Show 2.srt", "Show 10.ass");

    [Theory]
    [InlineData("a.zip", true)]
    [InlineData("a.7Z", true)]
    [InlineData("a.part1.rar", true)]
    [InlineData("a.part01.rar", true)]
    [InlineData("a.part2.rar", false)]
    [InlineData("a.part10.rar", false)]
    [InlineData("._a.zip", false)]
    [InlineData("a.mkv", false)]
    public void OnlyTheFirstVolumeIsOpened(string name, bool expected) => SubtitleArchive.IsArchive(name).Should().Be(expected);

    // ---------- 解压 ----------

    /// <summary>压缩包里的路径可能指向上级目录，解压位置只能由程序决定。</summary>
    [Fact]
    public async Task HostilePathsCannotEscapeTheDestination()
    {
        string archive = Zip("a.zip", null, "../../Evil 01.ass", "/etc/Evil 02.ass", "..\\Evil 03.ass");
        byte[] before = File.ReadAllBytes(archive);

        var results = await Extract(archive, file => $"out/{file.Parsed.Episode}.ass");

        results.Should().HaveCount(3).And.OnlyContain(result => result.Value == null);
        _directory.Names().Should().Equal("a.zip", "out/1.ass", "out/2.ass", "out/3.ass");
        File.ReadAllBytes(archive).Should().Equal(before, "压缩包不应改动");
    }

    [Fact]
    public async Task ExistingFilesAreKept()
    {
        _directory.Write("1.ass", "已有的内容");
        var results = await Extract(Zip("a.zip", null, "Show 01.ass", "Show 02.ass"), file => $"{file.Parsed.Episode}.ass");

        results["Show 01.ass"].Should().Contain("已有同名文件");
        results["Show 02.ass"].Should().BeNull();
        File.ReadAllText(_directory["1.ass"]).Should().Be("已有的内容");
        File.ReadAllText(_directory["2.ass"]).Should().Be(Content("Show 02.ass"));
        _directory.Names().Should().Equal("1.ass", "2.ass", "a.zip");
    }

    /// <summary>没有压缩的内容即使损坏也能读出来，只有核对校验值才能发现。</summary>
    [Fact]
    public async Task DamagedContentIsReportedAndLeavesNothingBehind()
    {
        string archive = Zip("a.zip", null, "Show 01.ass", "Show 02.ass");
        byte[] bytes = File.ReadAllBytes(archive);
        bytes[bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes("Title: Show 01"))] ^= 1;
        File.WriteAllBytes(archive, bytes);

        var results = await Extract(archive, file => $"{file.Parsed.Episode}.ass");

        results["Show 01.ass"].Should().Contain("损坏");
        results["Show 02.ass"].Should().BeNull();
        _directory.Names().Should().Equal("2.ass", "a.zip");
    }

    [Fact]
    public async Task CancellingStopsBeforeTheNextFile()
    {
        string archive = Zip("a.zip", null, "Show 01.ass", "Show 02.ass", "Show 03.ass");
        using var cancellation = new CancellationTokenSource();
        var done = new List<string>();
        await _service.ExtractAsync(archive, SubtitleArchive.Read(archive).ToDictionary(file => file.Archive!.Key, file => _directory[file.Name]), (key, _) =>
        {
            done.Add(key);
            cancellation.Cancel();
        }, cancellation.Token);

        done.Should().Equal("Show 01.ass");
        _directory.Names().Should().Equal("Show 01.ass", "a.zip");
    }

    // ---------- 恶意压缩包 ----------

    private const string Srt = "1\r\n00:00:01,000 --> 00:00:02,000\r\n你好\r\n";

    public static TheoryData<string, byte[]> Disguised => new()
    {
        { "Show 01.ass", [.. "MZ\u0090\0\u0003"u8, .. new byte[200]] },
        { "Show 01.srt", [.. "\u007fELF"u8, .. new byte[200]] },
        { "Show 01.sup", [.. "MZ"u8, .. new byte[200]] },
        { "Show 01.ass", "PK\u0003\u0004"u8.ToArray() },
        { "Show 01.ass", "#!/bin/sh\necho hi\n"u8.ToArray() },
        { "Show 01.srt", "<html><!-- x --><script>1</script></html>"u8.ToArray() },
        { "Show 01.vtt", "powershell -enc AAAA"u8.ToArray() },
        { "Show 01.ass", "/etc/passwd"u8.ToArray() }, // 符号链接在压缩包里的内容就是它指向的路径
        { "Show 01.ass", [] },
        { "Show 01.ass", [.. "[Script Info]\n"u8, .. new byte[8]] },
        { "Show 01.ass", [.. "[Script Info]\n"u8, .. Enumerable.Repeat((byte)'a', 200_000), .. "MZ\0\0"u8] } // 程序藏在后面
    };

    [Theory]
    [MemberData(nameof(Disguised))]
    public async Task DisguisedFilesAreNotExtracted(string entry, byte[] content)
    {
        string archive = ZipBytes("a.zip", (entry, content), ("Show 02.ass", Encoding.UTF8.GetBytes(Content("ok"))));

        var results = await Extract(archive, file => $"{file.Parsed.Episode}{file.Extension}");

        results[entry].Should().Contain("内容不是字幕");
        results["Show 02.ass"].Should().BeNull("其他字幕不受影响");
        _directory.Names().Should().Equal("2.ass", "a.zip");
    }

    public static TheoryData<string, byte[]> Genuine => new()
    {
        { "a.ass", "\uFEFF[Script Info]\r\nTitle: x"u8.ToArray() },
        { "a.ass", "; 注释\n[V4+ Styles]\n[events]\nDialogue: 0,0:00:01.00"u8.ToArray() },
        { "a.srt", Encoding.UTF8.GetBytes(Srt) },
        { "a.srt", "1\n0:0:1,0-->0:0:2,0\nx"u8.ToArray() },
        { "a.ass", Encoding.UTF8.GetBytes(Srt) }, // 扩展名写错，播放器仍能识别
        { "a.srt", [.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes(Srt)] },
        { "a.srt", [.. Encoding.BigEndianUnicode.Preamble, .. Encoding.BigEndianUnicode.GetBytes(Srt)] },
        { "a.srt", CodePagesEncodingProvider.Instance.GetEncoding("gb18030")!.GetBytes(Srt) },
        { "a.srt", CodePagesEncodingProvider.Instance.GetEncoding("big5")!.GetBytes(Srt) },
        { "a.vtt", "WEBVTT\n\nNOTE x"u8.ToArray() },
        { "a.SUP", [.. "PG"u8, 0, 0, 0, 0, 0, 0] },
        { "a.ass", Encoding.UTF8.GetBytes("[Script Info]\n" + new string('字', 200_000)) }
    };

    [Theory]
    [MemberData(nameof(Genuine))]
    public async Task GenuineSubtitlesAreExtractedUnchanged(string entry, byte[] content)
    {
        (await Extract(ZipBytes("a.zip", (entry, content)), _ => "out")).Values.Should().Equal([null]);
        File.ReadAllBytes(_directory["out"]).Should().Equal(content);
    }

    [Theory]
    [InlineData("setup.exe", "setup.exe")]
    [InlineData("Show 02.ass.exe", "Show 02.ass.exe")]
    [InlineData("Show 02\u202Essa.scr", "Show 02ssa.scr")] // 反转文字方向后看起来像 rcs.ass
    [InlineData("zimuku.com/字体/安装.BAT ", "安装.BAT ")]
    [InlineData("Player.app/Contents/MacOS/Player", "Player.app")]
    [InlineData("zimuku.com/readme.txt", null)]
    [InlineData("更多字幕.url", null)]
    [InlineData("__MACOSX/._setup.exe", null)]
    public async Task ProgramsAreNeverExtractedAndTheUserIsWarned(string entry, string? program)
    {
        _directory.Write("Show 01.mkv");
        Zip("a.zip", null, "Show 01.ass", entry);
        var viewModel = await ScanAsync();
        var plan = viewModel.TryCreatePlan(TransferMode.Copy)!;

        viewModel.VisibleFiles.Select(file => file.Name).Should().Equal("Show 01.ass");
        viewModel.VisibleFiles[0].Archive!.Program.Should().Be(program);
        if (program is null)
        {
            viewModel.Status.Text.Should().NotContain("可执行文件");
            Dialogs.Summarize(plan).Should().NotContain("可执行文件");
        }
        else
        {
            viewModel.Status.Level.Should().Be(StatusLevel.Warning);
            viewModel.Status.Text.Should().StartWith($"注意：a.zip 里有可执行文件 {program}");
            Dialogs.Summarize(plan).Should().Contain($"注意：a.zip 里有可执行文件 {program}");
        }

        await viewModel.ExecuteAsync(plan);
        _directory.Names().Should().Equal("Show 01.ass", "Show 01.mkv", "a.zip");
    }

    /// <summary>名称中的控制字符能改变终端显示，方向字符能伪装扩展名，都不应出现在界面或新文件名中。</summary>
    [Fact]
    public void HiddenCharactersAreRemovedFromNames()
    {
        var file = SubtitleArchive.Read(Zip("a.zip", null, "\u001b]0;x\u0007简\u202E体/[Gr\u202Eoup\u200B] Show 01.ass")).Single();
        (file.Name, file.Archive!.Folder, file.Parsed.ReleaseGroup).Should().Be(("[Group] Show 01.ass", "]0;x简体", "Group"));
    }

    [Theory]
    [InlineData("Show 01.ass")]
    [InlineData("字体/a.ttf")] // 7z 必须先解压前面的文件，因此不是字幕也不行
    public void DecompressionBombsAreRefused(string entry)
    {
        string path = _directory["bomb.zip"];
        using (var zip = new ZipArchive(File.Create(path), ZipArchiveMode.Create))
        {
            using var stream = zip.CreateEntry(entry, CompressionLevel.Fastest).Open();
            var chunk = new byte[1 << 20];
            for (int i = 0; i < 257; i++) stream.Write(chunk);
        }

        foreach (Action read in new Action[] { () => SubtitleArchive.Read(path), () => SubtitleArchive.ReadEntries(path, new HashSet<string> { entry }, (_, _) => true) })
            read.Should().Throw<IOException>().WithMessage("*257 MB*恶意压缩包*");
    }

    [Fact]
    public void FloodsOfEntriesAreRefused()
    {
        string archive = Zip("a.zip", null, [.. Enumerable.Range(0, 10_001).Select(i => $"{i}.ass")]);
        FluentActions.Invoking(() => SubtitleArchive.Read(archive)).Should().Throw<IOException>().WithMessage("*10000*");
    }

    // ---------- 流程 ----------

    private async Task<MainViewModel> ScanAsync(string archivePath = "")
    {
        var viewModel = new MainViewModel(_service) { SourceDirectory = _directory.FullName, TargetRoot = _directory.FullName, Mode = WorkMode.Subtitle, ArchivePath = archivePath };
        viewModel.Scan();
        await viewModel.ProbeTask;
        return viewModel;
    }

    [Theory]
    [InlineData(TransferMode.Move)]
    [InlineData(TransferMode.Copy)]
    [InlineData(TransferMode.HardLink)]
    public async Task ArchivedSubtitlesAreMatchedAndExtractedNextToTheVideos(TransferMode mode)
    {
        _directory.Write("[VCB-Studio] Show [01][Ma10p_1080p].mkv");
        _directory.Write("[VCB-Studio] Show [02][Ma10p_1080p].mkv");
        string archive = Zip("[SweetSub] Show.zip", "gb18030", "简体/第01集.ass", "简体/第02集.ass", "繁体/第01集.ass", "字体/a.ttf");
        var viewModel = await ScanAsync();
        viewModel.VisibleFiles.Should().HaveCount(3).And.OnlyContain(file => file.Preview.MatchedVideo != null);
        viewModel.SetChecked(viewModel.VisibleFiles[1], false);

        var plan = viewModel.TryCreatePlan(mode)!;
        MainViewModel.NameOf(plan).Should().Be("解压");
        await viewModel.ExecuteAsync(plan);

        viewModel.Status.Text.Should().Be("解压完成：成功 2");
        _directory.Names().Should().BeEquivalentTo(
        [
            "[SweetSub] Show.zip", "[VCB-Studio] Show [01][Ma10p_1080p].mkv", "[VCB-Studio] Show [02][Ma10p_1080p].mkv",
            "[VCB-Studio] Show [01][Ma10p_1080p].SweetSub.zh-Hans.ass", "[VCB-Studio] Show [01][Ma10p_1080p].SweetSub.zh-Hant.ass"
        ]);
        File.ReadAllText(_directory["[VCB-Studio] Show [01][Ma10p_1080p].SweetSub.zh-Hant.ass"]).Should().Be(Content("繁体/第01集.ass"));
        viewModel.VisibleFiles.Should().OnlyContain(file => file.Archive!.ArchivePath == archive, "解压后列表仍指向压缩包");

        // 再执行一次，已经解压的不会重复处理。
        await viewModel.ExecuteAsync(viewModel.TryCreatePlan(mode)!);
        viewModel.Status.Text.Should().Contain("成功 0").And.Contain("跳过 2");
    }

    /// <summary>字幕包里有好几季、这里只有其中一季的视频：只解压这一季的，不留下用不上的文件。</summary>
    [Theory]
    [InlineData("[VCB-Studio] Show [01].mkv", "第一季/01.ass")] // 第 1 季的视频通常不写季
    [InlineData("[VCB-Studio] Show S2 [01].mkv", "第二季/01.ass")]
    [InlineData("[VCB-Studio] Show III [01].mkv", "Show 3/01.ass")]
    public async Task OnlyTheSeasonOfTheVideosIsExtracted(string video, string entry)
    {
        _directory.Write(video);
        Zip("[Sub] 某动画 [CHS].zip", null, "第一季/01.ass", "第二季/01.ass", "第二季/SP/01.ass", "Show 3/01.ass");
        var viewModel = await ScanAsync();
        viewModel.VisibleFiles.Should().OnlyContain(file => file.Conflict == null, "其他季的字幕不是冲突");

        var plan = viewModel.TryCreatePlan(TransferMode.Copy)!;
        await viewModel.ExecuteAsync(plan);

        string extracted = Path.GetFileNameWithoutExtension(video) + ".Sub.zh-Hans.ass";
        _directory.Names().Should().Contain(extracted).And.HaveCount(3);
        File.ReadAllText(_directory[extracted]).Should().Be(Content(entry));
        plan.Rejected.Should().HaveCount(3).And.OnlyContain(item => item.Status == TransferStatus.Unneeded);
    }

    /// <summary>特别篇以前会配到没写季的第 1 集，与正片重名后两个都跳过。</summary>
    [Fact]
    public async Task SpecialsDoNotTakeTheFirstEpisode()
    {
        _directory.Write("[VCB-Studio] Show [01].mkv");
        Zip("[Sub] Show [CHS].zip", null, "[Sub] Show [01].ass", "[Sub] Show [SP01].ass", "OVA/01.ass");
        var viewModel = await ScanAsync();
        viewModel.TryCreatePlan(TransferMode.Copy)!.Items.Select(item => (item.File.Name, item.Status)).Should().BeEquivalentTo(
            [("[Sub] Show [01].ass", TransferStatus.Ready), ("[Sub] Show [SP01].ass", TransferStatus.Unneeded), ("01.ass", TransferStatus.Unneeded)]);

        _directory.Write("[VCB-Studio] Show [SP01].mkv");
        viewModel = await ScanAsync();
        viewModel.VisibleFiles.Single(file => file.Name == "[Sub] Show [SP01].ass").Preview.MatchedVideo!.Name.Should().Be("[VCB-Studio] Show [SP01].mkv");
    }

    private async Task<List<(string Folder, string? Video, TransferStatus Status)>> PlanAsync()
    {
        var viewModel = await ScanAsync();
        return [.. viewModel.TryCreatePlan(TransferMode.Copy)!.Items.Select(item => (item.File.Archive!.Folder, item.File.Preview.MatchedVideo?.Name, item.Status))];
    }

    /// <summary>来自真实发布的目录结构：外传、剧场版和正片各有片名，编号都从 1 开始，字幕组也可能不同。</summary>
    [Theory]
    [InlineData("01.ass")]
    [InlineData("[Sub] 某动画 [01][CHS].ass")] // 文件名上的片名都一样，只有文件夹不同
    public async Task SpinOffsInTheSamePackAreLeftAlone(string name)
    {
        const string main = "[DMG&VCB-Studio] Shoujo Kageki Revue Starlight [Ma10p_1080p]", spinOff = "[VCB-Studio] Shoujo Conte All Starlight [Ma10p_1080p]";
        const string root = "[VCB-Studio] Shoujo Kageki Revue Starlight";
        Zip("[Sub] Shoujo Kageki Revue Starlight [TV + MOVIE Fin].zip", null, $"{root}/{main}/{name}", $"{root}/{spinOff}/{name}", $"{root}/{spinOff}/{name.Replace("01", "13")}");
        _directory.Write("[DMG&VCB-Studio] Shoujo Kageki Revue Starlight [01][Ma10p_1080p][x265_flac].mkv");

        (await PlanAsync()).Should().BeEquivalentTo(
        [
            ($"{root}/{main}", "[DMG&VCB-Studio] Shoujo Kageki Revue Starlight [01][Ma10p_1080p][x265_flac].mkv", TransferStatus.Ready),
            ($"{root}/{spinOff}", null, TransferStatus.Unneeded), ($"{root}/{spinOff}", (string?)null, TransferStatus.Unneeded)
        ]);
    }

    [Fact]
    public async Task PunctuationInFolderNamesTellsSeasonsApart()
    {
        Zip("[Sub] Okusama ga Seitokaichou! [S1+S2+OAD Fin].zip", null, "Okusama ga Seitokaichou!/01.ass", "Okusama ga Seitokaichou!+!/01.ass");
        const string video = "[VCB-Studio] Okusama ga Seitokaichou!+! [01].mkv";
        _directory.Write(video);

        (await PlanAsync()).Should().BeEquivalentTo([("Okusama ga Seitokaichou!", null, TransferStatus.Unneeded), ("Okusama ga Seitokaichou!+!", (string?)video, TransferStatus.Ready)]);
    }

    /// <summary>真实的合集字幕包：每部作品前面有排列编号，既有 TV 版又有剧场版和 PV。编号以前被当成集数，剧场版匹配不上，TV 版第 1 集却配了上来。</summary>
    [Theory]
    [InlineData("planetarian ~Hoshi no Hito~ - [BDRip-1080p][FLAC 2.0][x265 10bit]-VCB-Studio.mkv", "02")]
    [InlineData("planetarian ~Hoshi no Hito~ (2016) [1080p].mkv", "02")]
    [InlineData("[VCB-Studio] planetarian ~Yuki Kenkyuu (Snow Globe)~ [Ma10p_1080p].mkv", "03")]
    [InlineData("[VCB-Studio] planetarian ~Chiisana Hoshi no Yume~ [{0}][Ma10p_1080p].mkv", "01")]
    public async Task NumbersInFrontOfTheGroupAreOnlyTheOrder(string video, string expected)
    {
        const string root = "[XKsub] Planetarian Collection [CHS_JPN]";
        Zip("[XKsub] Planetarian Collection [BDRip][Subtitles].zip", "utf-8",
            $"{root}/00 - PV/00 - [XKsub]「planetarian ～ちいさなほしのゆめ～」PV.sc_jp.ass",
            $"{root}/00 - PV/00 - [XKsub]「劇場版 planetarian ～星の人～」第二弾予告編.sc_jp.ass",
            $"{root}/01 - Planetarian ~Chiisana Hoshi no Yume~/01 - [XKsub] Planetarian ~Chiisana Hoshi no Yume~ [01].sc_jp.ass",
            $"{root}/01 - Planetarian ~Chiisana Hoshi no Yume~/01 - [XKsub] Planetarian ~Chiisana Hoshi no Yume~ [02].sc_jp.ass",
            $"{root}/02 - Planetarian ~Hoshi no Hito~/02 - [XKsub] Planetarian ~Hoshi no Hito~.sc_jp.ass",
            $"{root}/03 - Planetarian ~Yuki Kenkyuu (Snow Globe)~/03 - [XKsub] Planetarian ~Yuki Kenkyuu (Snow Globe)~.sc_jp.ass");
        string[] videos = [.. new[] { string.Format(video, "01"), string.Format(video, "02") }.Distinct()];
        foreach (string name in videos) _directory.Write(name);

        var viewModel = await ScanAsync();
        var plan = viewModel.TryCreatePlan(TransferMode.Copy)!;
        plan.Ready.Should().OnlyContain(item => item.File.Name.StartsWith($"{expected} - [XKsub]") && !item.File.Preview.EpisodeAssumed);
        plan.Ready.Select(item => item.File.Preview.RelativePath).Should().Equal(videos.Select(name => $"{Path.GetFileNameWithoutExtension(name)}.简日双语(XKsub).zh-Hans.ass"));
        plan.Rejected.Should().HaveCount(6 - videos.Length).And.OnlyContain(item => item.Status == TransferStatus.Unneeded);
    }

    /// <summary>文件名没有片名时，看文件夹上的。开头的编号不算片名，"86 - Eighty Six" 的却是。</summary>
    [Theory]
    [InlineData("02 - Tenki no Ko/字幕.chs.ass", "Tenki no Ko (2019) [1080p].mkv")]
    [InlineData("3. Suzume no Tojimari/字幕.chs.ass", "Suzume no Tojimari (2022) [1080p].mkv")]
    [InlineData("86 - Eighty Six/字幕.chs.ass", "86 - Eighty Six [1080p].mkv")]
    public void OrderInFolderNamesIsIgnored(string entry, string video)
    {
        var subtitle = SubtitleArchive.Read(Zip("Collection.zip", "utf-8", entry)).Single();
        MediaFile[] videos = [.. new[] { "Tenki no Ko (2019) [1080p].mkv", "Suzume no Tojimari (2022) [1080p].mkv", "86 - Eighty Six [1080p].mkv" }.Select(TestFiles.Parsed)];
        NameBuilder.Build([subtitle, .. videos], new NamingOptions(WorkMode.Subtitle, MediaTags.Empty))[0].MatchedVideo?.Name.Should().Be(video);
    }

    /// <summary>不同字幕组的译名不同，放在同一个文件夹里时两个都要。</summary>
    [Fact]
    public async Task OtherGroupsInTheSameFolderAreKept()
    {
        Zip("Show.zip", null, "Show/[A] Show [01][CHS].ass", "Show/[B] 某动画 [01][CHS].ass");
        _directory.Write("[X] Show [01].mkv");
        (await PlanAsync()).Should().HaveCount(2).And.OnlyContain(item => item.Status == TransferStatus.Ready && item.Video == "[X] Show [01].mkv");
    }

    /// <summary>视频的文件名没有写季时，看它所在的目录。</summary>
    [Theory]
    [InlineData("Season 1", 1)]
    [InlineData("Season 2 WGP", 2)]
    [InlineData("某动画 第三季", 3)]
    public void FolderOfTheVideosTellsTheSeason(string folder, int season)
    {
        var video = MediaScanner.Load(Path.Combine(TestFiles.Root, folder, "[AI-Raws] 爆走兄弟 WGP #01 (BD).mkv"));
        var subtitles = SubtitleArchive.Read(Zip("Bakusou Kyoudai Season 1-3.zip", null, "Season 1/01.ass", "Season 2/01.ass", "Season 3/01.ass"));
        NameBuilder.Build([.. subtitles, video], new NamingOptions(WorkMode.Subtitle, MediaTags.Empty)).Take(3)
            .Select(preview => preview.MatchedVideo is not null).Should().Equal(season == 1, season == 2, season == 3);
    }

    /// <summary>一季分成两部分发布时，文件夹写成 S03P01、S03P02，集数接着往下编。</summary>
    [Fact]
    public async Task PartsOfASeasonBelongToThatSeason()
    {
        Zip("Show (Season 1+2+3).zip", null, "Show S01/01.ass", "Show S03P01/01.ass", "Show S03P02/13.ass");
        _directory.Write("Show S03E01.mkv");
        _directory.Write("Show S03E13.mkv");
        (await PlanAsync()).Should().BeEquivalentTo([("Show S01", null, TransferStatus.Unneeded), ("Show S03P01", (string?)"Show S03E01.mkv", TransferStatus.Ready), ("Show S03P02", (string?)"Show S03E13.mkv", TransferStatus.Ready)]);
    }

    /// <summary>只扫描 SPs 目录时，正片的字幕不能配上特别篇或花絮。</summary>
    [Fact]
    public void VideosInTheSpecialsFolderAreSpecials()
    {
        var subtitles = SubtitleArchive.Read(Zip("[Sub] Machikado Mazoku.zip", null, "01.ass", "SPs/01.ass"));
        MediaFile[] videos = [.. new[] { "Machikado Mazoku Mini [01]", "Machikado Mazoku [CM01]" }.Select(name => MediaScanner.Load(Path.Combine(TestFiles.Root, "SPs", $"[VCB-Studio] {name}[Ma10p_1080p].mkv")))];
        NameBuilder.Build([.. subtitles, .. videos], new NamingOptions(WorkMode.Subtitle, MediaTags.Empty)).Take(2)
            .Select(preview => preview.MatchedVideo).Should().Equal(subtitles.Select(file => file.Archive!.Folder == "SPs" ? videos[0] : null));
    }

    /// <summary>压缩包名称里的 "+ OAD/OVA" 说明还有特别篇，不是说里面全是特别篇。</summary>
    [Theory]
    [InlineData("Show [S1-S2 + OAD_OVA Fin].zip", 1)]
    [InlineData("Show [TV + OAD_OVA Fin].zip", null)]
    [InlineData("Show [OVA Fin].zip", 0)]
    public void PacksWithSpecialsAreNotSpecials(string archive, int? season)
        => SubtitleArchive.Read(Zip(archive, null, "01.ass")).Single().Parsed.Season.Should().Be(season);

    /// <summary>用户为其他季的字幕填写了参数，说明确实需要它；一个都匹配不到时则只是想解压和改名。</summary>
    [Fact]
    public async Task SubtitlesOfOtherSeasonsAreExtractedOnRequest()
    {
        string archive = Zip("[Sub] 某动画 [CHS].zip", null, "第一季/01.ass", "第二季/01.ass");
        var viewModel = await ScanAsync();
        viewModel.TryCreatePlan(TransferMode.Copy)!.Ready.Should().HaveCount(2, "这里没有视频");

        _directory.Write("[VCB-Studio] Show [01].mkv");
        viewModel = await ScanAsync();
        viewModel.TryCreatePlan(TransferMode.Copy)!.Ready.Should().ContainSingle();
        viewModel.SetOverrides(viewModel.VisibleFiles[1], new MediaTags { ShowName = "Show" });
        viewModel.TryCreatePlan(TransferMode.Copy)!.Ready.Should().HaveCount(2);
    }

    /// <summary>各季片名不同、没有写季时，用文件夹上的片名区分。</summary>
    [Fact]
    public async Task FolderTitlesTellSeasonsApart()
    {
        const string first = "Kaguya-sama wa Kokurasetai", second = "Kaguya-sama wa Kokurasetai Tensai-tachi no Renai Zunousen";
        _directory.Write($"[VCB-Studio] {first} [01].mkv");
        Zip("[Sub] 辉夜大小姐 [CHS].zip", null, $"{first}/01.ass", $"{second}/01.ass");
        var viewModel = await ScanAsync();
        viewModel.TryCreatePlan(TransferMode.Copy)!.Items.Select(item => (item.File.Archive!.Folder, item.Status))
            .Should().BeEquivalentTo([(first, TransferStatus.Ready), (second, TransferStatus.Unneeded)]);

        _directory.Write($"[VCB-Studio] {second} [01].mkv");
        viewModel = await ScanAsync();
        viewModel.VisibleFiles.Select(file => file.Preview.MatchedVideo!.Name).Should().Equal($"[VCB-Studio] {first} [01].mkv", $"[VCB-Studio] {second} [01].mkv");
    }

    [Fact]
    public async Task OtherModesIgnoreArchivedSubtitles()
    {
        _directory.Write("Show 01.mkv");
        _directory.Write("Show 02.mkv");
        Zip("a.zip", null, "Aaa 01.ass", "Show 01.ass");
        var viewModel = await ScanAsync();

        viewModel.Mode = WorkMode.Series;
        viewModel.StartEpisode = 13;
        viewModel.VisibleFiles.Select(file => file.Preview.FileName).Should().Equal("Show - S01E13.mkv", "Show - S01E14.mkv");
        viewModel.TryCreatePlan(TransferMode.Move)!.Items.Should().HaveCount(2);

        viewModel.Mode = WorkMode.Subtitle;
        viewModel.VisibleFiles.Should().HaveCount(2);
    }

    [Theory]
    [InlineData("a.zip", "Show 01.chs.ass")]
    [InlineData("[SweetSub] Show.zip", "简体/01.ass")]
    [InlineData("[SweetSub] Show.zip", "简日/01.ass")]
    [InlineData("[SweetSub] Show.zip", "01.ass")]
    [InlineData("a.zip", "CHS&JPN/01.ass")]
    [InlineData("a.zip", "01.ass")]
    public async Task RescanningAfterExtractionMarksTheExistingFiles(string archive, string entry)
    {
        _directory.Write("[VCB-Studio] Show [01][Ma10p_1080p][x265_flac].mkv");
        Zip(archive, null, entry);
        var viewModel = await ScanAsync();
        await viewModel.ExecuteAsync(viewModel.TryCreatePlan(TransferMode.Move)!);

        viewModel.Scan();
        await viewModel.ProbeTask;

        viewModel.VisibleFiles.Should().HaveCount(2);
        viewModel.VisibleFiles[0].IsInPlace.Should().BeTrue();
        viewModel.VisibleFiles[1].Conflict.Should().Contain("已有同名文件");
    }

    [Fact]
    public async Task UnreadableArchivesDoNotHideTheRest()
    {
        _directory.Write("Show 01.mkv");
        _directory.Write("broken.rar", "<html>404</html>");
        Zip("good.zip", null, "Show 01.ass");
        string locked = Zip("locked.zip", null, "Show 02.ass");
        byte[] bytes = File.ReadAllBytes(locked);
        bytes[6] |= 1; // 文件头和中央目录里的“已加密”标记
        bytes[bytes.AsSpan().IndexOf("PK\u0001\u0002"u8) + 8] |= 1;
        File.WriteAllBytes(locked, bytes);

        var viewModel = await ScanAsync();

        viewModel.VisibleFiles.Should().ContainSingle().Which.Name.Should().Be("Show 01.ass");
        viewModel.Status.Level.Should().Be(StatusLevel.Warning);
        viewModel.Status.Text.Should().Contain("2 个压缩包无法读取").And.Contain("broken.rar");
        FluentActions.Invoking(() => SubtitleArchive.Read(locked)).Should().Throw<Exception>().Which.Should().Match<Exception>(ex => SubtitleArchive.Describe(ex).Contains("密码"));
    }

    [Fact]
    public async Task ArchivesElsewhereCanBeChosen()
    {
        using var downloads = new TemporaryDirectory();
        _directory.Write("Show 01.mkv");
        File.Move(Zip("My Subs (1).zip", null, "Show 01.ass"), downloads["My Subs (1).zip"]);

        // 完整路径、所在目录，以及拖进终端时带引号或反斜杠的写法。
        string path = downloads["My Subs (1).zip"];
        List<string> inputs = [path, downloads.FullName, $"'{path}'"];
        if (!OperatingSystem.IsWindows()) inputs.Add(path.Replace(" ", "\\ ").Replace("(", "\\(").Replace(")", "\\)"));
        foreach (string input in inputs)
        {
            var viewModel = await ScanAsync(input);
            viewModel.VisibleFiles.Should().ContainSingle("填写 {0}", input).Which.Preview.FileName.Should().Be("Show 01.ass");
        }

        var missing = await ScanAsync(downloads["none.zip"]);
        missing.Files.Should().ContainSingle();
        missing.Status.Text.Should().Contain("找不到填写的字幕包");
    }

    [Fact]
    public async Task AnArchiveRemovedAfterScanningIsReported()
    {
        _directory.Write("Show 01.mkv");
        string archive = Zip("a.zip", null, "Show 01.ass");
        var viewModel = await ScanAsync();
        File.Delete(archive);

        await viewModel.ExecuteAsync(viewModel.TryCreatePlan(TransferMode.Move)!);

        viewModel.VisibleFiles.Single().State.Should().Be(FileState.Failed);
        viewModel.VisibleFiles.Single().StateMessage.Should().Contain("找不到压缩包");
    }
}
