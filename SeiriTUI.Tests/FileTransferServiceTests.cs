using FluentAssertions;
using SeiriTUI.Models;
using SeiriTUI.Services;

namespace SeiriTUI.Tests;

/// <summary>
/// 在临时目录里操作真实文件。误删和覆盖只有在真实文件系统上才能暴露，用模拟对象测不出来。
/// </summary>
public sealed class FileTransferServiceTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly FileTransferService _service = new();
    private readonly FileTransferService _acrossVolumes = new((_, _) => false);

    public void Dispose() => _directory.Dispose();

    public static TheoryData<TransferMode> Modes => [TransferMode.Move, TransferMode.Copy, TransferMode.HardLink];

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task SameSourceAndDestinationNeverDeletesTheFile(TransferMode mode)
    {
        string path = _directory.Write("a.mkv", "原始内容");

        foreach (var service in new[] { _service, _acrossVolumes })
        {
            try { await service.TransferAsync(path, path, mode); }
            catch (IOException) { /* 报错或什么都不做都可以，文件必须还在 */ }
            File.ReadAllText(path).Should().Be("原始内容");
        }
        _directory.Names().Should().Equal("a.mkv");
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task ExistingTargetIsKept(TransferMode mode)
    {
        string source = _directory.Write("a.mkv", "源"), target = _directory.Write("b.mkv", "目标");

        foreach (var service in new[] { _service, _acrossVolumes })
        {
            var transfer = () => service.TransferAsync(source, target, mode);
            await transfer.Should().ThrowAsync<IOException>();
        }

        File.ReadAllText(source).Should().Be("源");
        File.ReadAllText(target).Should().Be("目标");
        _directory.Names().Should().Equal("a.mkv", "b.mkv");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MoveCreatesDirectoriesAndRemovesTheSource(bool acrossVolumes)
    {
        string source = _directory.Write("a.mkv", "内容");

        await (acrossVolumes ? _acrossVolumes : _service).TransferAsync(source, _directory["Season 01/b.mkv"], TransferMode.Move);

        _directory.Names().Should().Equal("Season 01/b.mkv");
        File.ReadAllText(_directory["Season 01/b.mkv"]).Should().Be("内容");
    }

    [Fact]
    public async Task CopyKeepsTheSourceAndLeavesNoTemporaryFile()
    {
        string source = _directory.Write("a.mkv", "内容");

        await _service.TransferAsync(source, _directory["b.mkv"], TransferMode.Copy);

        _directory.Names().Should().Equal("a.mkv", "b.mkv");
        File.AppendAllText(source, "改动");
        File.ReadAllText(_directory["b.mkv"]).Should().Be("内容");
    }

    [Fact]
    public async Task HardLinkSharesContentWithTheSource()
    {
        string source = _directory.Write("a [01].mkv", "内容");

        await _service.TransferAsync(source, _directory["名称 带空格 & 'quotes'.mkv"], TransferMode.HardLink);

        File.AppendAllText(source, "改动");
        File.ReadAllText(_directory["名称 带空格 & 'quotes'.mkv"]).Should().Be("内容改动");
    }

    /// <summary>Windows 上超过 260 个字符的路径需要特殊处理。</summary>
    [Theory]
    [MemberData(nameof(Modes))]
    public async Task LongPathsWork(TransferMode mode)
    {
        string folder = string.Join('/', Enumerable.Repeat(new string('a', 100), 3));
        string source = _directory.Write($"{folder}/a.mkv", "内容");

        await _service.TransferAsync(Path.GetFullPath(source), Path.GetFullPath(_directory[$"{folder}/b.mkv"]), mode);

        File.ReadAllText(_directory[$"{folder}/b.mkv"]).Should().Be("内容");
        File.Exists(source).Should().Be(mode != TransferMode.Move);
    }

    [Theory]
    [InlineData(@"D:\番剧\a.mkv", @"\\?\D:\番剧\a.mkv")]
    [InlineData(@"\\nas\media\a.mkv", @"\\?\UNC\nas\media\a.mkv")]
    [InlineData(@"\\?\D:\a.mkv", @"\\?\D:\a.mkv")]
    public void WindowsPathsCanExceedTheLengthLimit(string path, string expected) => FileTransferService.WithoutLengthLimit(path).Should().Be(expected);

    [Fact]
    public async Task MoveCanChangeOnlyLetterCase()
    {
        string source = _directory.Write("show.mkv", "内容");

        await _service.TransferAsync(source, _directory["Show.mkv"], TransferMode.Move);

        _directory.Names().Should().Equal("Show.mkv");
        File.ReadAllText(_directory["Show.mkv"]).Should().Be("内容");
    }

    [Fact]
    public async Task MissingSourceIsReported()
    {
        var transfer = () => _service.TransferAsync(_directory["none.mkv"], _directory["b.mkv"], TransferMode.Move);
        await transfer.Should().ThrowAsync<FileNotFoundException>();
        _directory.Names().Should().BeEmpty();
    }

    /// <summary>从扫描到执行的完整流程：顺延一集时，每个文件的内容都要跟着正确的名称走。</summary>
    [Fact]
    public async Task ShiftingEpisodesOnDiskLosesNothing()
    {
        for (int i = 1; i <= 3; i++) _directory.Write($"Show - S01E0{i}.mkv", $"第 {i} 集");
        var files = MediaScanner.Scan(_directory.FullName);
        var previews = NameBuilder.Build(files, new NamingOptions(WorkMode.Series, MediaTags.Empty, StartEpisode: 2));
        for (int i = 0; i < files.Count; i++) files[i].Preview = previews[i];

        var plan = TransferPlan.Create(files, _directory.FullName, TransferMode.Move);
        foreach (var item in plan.Ready) await _service.TransferAsync(item.File.Path, item.Destination, plan.Mode);

        _directory.Names().Should().Equal("Show - S01E02.mkv", "Show - S01E03.mkv", "Show - S01E04.mkv");
        for (int i = 1; i <= 3; i++) File.ReadAllText(_directory[$"Show - S01E0{i + 1}.mkv"]).Should().Be($"第 {i} 集");
    }

    [Fact]
    public void ScanListsSupportedFilesInNaturalOrder()
    {
        foreach (string name in new[] { "Show 10.mkv", "Show 2.mkv", "Show 2.ass", "._Show 2.mkv", "cover.jpg", ".seiri-0.part", "sub/Show 3.mkv" })
            _directory.Write(name);

        MediaScanner.Scan(_directory.FullName).Select(file => file.Name).Should().BeEquivalentTo(["Show 2.ass", "Show 2.mkv", "Show 10.mkv"]);
        MediaScanner.Scan(_directory.FullName)[^1].Name.Should().Be("Show 10.mkv");
    }
}
