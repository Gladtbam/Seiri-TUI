using FluentAssertions;
using SeiriTUI.Models;
using SeiriTUI.Services;
using SeiriTUI.ViewModels;
using static SeiriTUI.Tests.TestFiles;

namespace SeiriTUI.Tests;

/// <summary>只记录调用、不接触磁盘的文件服务。</summary>
internal sealed class FakeTransferService : IFileTransferService
{
    public List<(string Source, string Destination, TransferMode Mode)> Transfers { get; } = [];

    /// <summary>对这些源文件名模拟磁盘错误。</summary>
    public HashSet<string> FailingNames { get; } = [];

    public Action? OnTransfer { get; set; }

    public Task TransferAsync(string source, string destination, TransferMode mode)
    {
        OnTransfer?.Invoke();
        if (FailingNames.Contains(Path.GetFileName(source))) throw new IOException("模拟的磁盘错误");
        Transfers.Add((source, destination, mode));
        return Task.CompletedTask;
    }

    public List<(string Archive, string Key, string Destination)> Extractions { get; } = [];

    public Task ExtractAsync(string archivePath, IReadOnlyDictionary<string, string> destinations, Action<string, string?> report, CancellationToken cancellationToken)
    {
        foreach (var (key, destination) in destinations)
        {
            if (cancellationToken.IsCancellationRequested) break;
            OnTransfer?.Invoke();
            bool fails = FailingNames.Contains(Path.GetFileName(key));
            if (!fails) Extractions.Add((archivePath, key, destination));
            report(key, fails ? "模拟的磁盘错误" : null);
        }
        return Task.CompletedTask;
    }
}

internal sealed class FakeProbe(Func<string, CancellationToken, Task<MediaTags?>> read) : IMediaProbe
{
    public string ToolName => "fakeprobe";
    public Task<MediaTags?> ReadAsync(string path, CancellationToken cancellationToken) => read(Path.GetFileName(path), cancellationToken);
}

public class MainViewModelTests
{
    private readonly FakeTransferService _service = new();

    private MainViewModel Create(params MediaFile[] files)
    {
        var viewModel = new MainViewModel(_service) { TargetRoot = "/target" };
        viewModel.Load(files);
        return viewModel;
    }

    private static Task Execute(MainViewModel viewModel, TransferMode mode = TransferMode.Move)
        => viewModel.ExecuteAsync(viewModel.TryCreatePlan(mode)!);

    // ---------- 预览 ----------

    [Fact]
    public void ChangingAnyParameterUpdatesEveryPreview()
    {
        var viewModel = Create(Parsed("Show 01.mkv"), Parsed("Show 02.mkv"));
        int refreshed = 0;
        viewModel.FilesChanged += () => refreshed++;

        viewModel.GlobalTags = new MediaTags { ShowName = "New", Season = 2 };
        viewModel.Files.Select(file => file.Preview.FileName).Should().Equal("New - S02E01.mkv", "New - S02E02.mkv");
        viewModel.StartEpisode = 13;
        viewModel.Files.Select(file => file.Preview.FileName).Should().Equal("New - S02E13.mkv", "New - S02E14.mkv");
        viewModel.UseSeasonFolder = true;
        viewModel.Files[0].Preview.RelativePath.Should().Be(Path.Combine("Season 02", "New - S02E13.mkv"));
        viewModel.SetOverrides(viewModel.Files[0], new MediaTags { ShowName = "Only This" });
        viewModel.Files.Select(file => file.Preview.FileName).Should().Equal("Only This - S02E13.mkv", "New - S02E14.mkv");
        refreshed.Should().Be(4);
    }

    [Fact]
    public void DuplicateTargetsAreMarkedUntilResolved()
    {
        var viewModel = Create(Parsed("[G] Show [NCOP].mkv"), Parsed("[G] Show [NCED].mkv"));
        viewModel.Files.Should().OnlyContain(file => file.Conflict != null);

        viewModel.SetOverrides(viewModel.Files[1], new MediaTags { Season = 0, Episode = 2 });
        viewModel.Files.Should().OnlyContain(file => file.Conflict == null);

        viewModel.SetOverrides(viewModel.Files[1], MediaTags.Empty);
        viewModel.SetChecked(viewModel.Files[1], false);
        viewModel.Files.Should().OnlyContain(file => file.Conflict == null, "未勾选的文件不参与处理，也就不冲突");
    }

    [Fact]
    public void SubtitleModeShowsOnlySubtitlesAndKeepsASelection()
    {
        var viewModel = Create(Parsed("Show 01.mkv"), Parsed("Show 01.sc.ass"), Parsed("Show 01.mka"));
        viewModel.SelectedFile.Should().BeSameAs(viewModel.Files[0]);

        viewModel.Mode = WorkMode.Subtitle;
        viewModel.VisibleFiles.Should().Equal(viewModel.Files[1]);
        viewModel.SelectedFile.Should().BeSameAs(viewModel.Files[1]);

        viewModel.Mode = WorkMode.Series;
        viewModel.VisibleFiles.Should().Equal(viewModel.Files);
        viewModel.SelectedFile.Should().BeSameAs(viewModel.Files[1], "切换模式不应丢失选择");
    }

    // ---------- 勾选 ----------

    [Fact]
    public void BulkChecksAffectOnlyVisibleFiles()
    {
        var viewModel = Create(Parsed("Show 01.mkv"), Parsed("Show 01.sc.ass"), Parsed("Show 01.tc.ass"));
        viewModel.Mode = WorkMode.Subtitle;

        viewModel.UncheckAll();
        viewModel.Files.Select(file => file.IsChecked).Should().Equal(true, false, false);
        viewModel.SetChecked(viewModel.Files[1], true);
        viewModel.InvertChecked();
        viewModel.Files.Select(file => file.IsChecked).Should().Equal(true, false, true);
        viewModel.CheckAll();
        viewModel.Files.Should().OnlyContain(file => file.IsChecked);
    }

    // ---------- 执行 ----------

    [Fact]
    public async Task ProcessesOnlyCheckedFiles()
    {
        var viewModel = Create(Parsed("Show 01.mkv"), Parsed("Show 02.mkv"));
        viewModel.SetChecked(viewModel.Files[0], false);

        await Execute(viewModel, TransferMode.HardLink);

        _service.Transfers.Should().ContainSingle();
        Path.GetFileName(_service.Transfers[0].Source).Should().Be("Show 02.mkv");
        _service.Transfers[0].Destination.Should().Be(Path.GetFullPath("/target/Show - S01E02.mkv"));
        _service.Transfers[0].Mode.Should().Be(TransferMode.HardLink);
    }

    [Fact]
    public async Task SubtitleModeDoesNotTouchVideosOrAudio()
    {
        var viewModel = Create(Parsed("Video 01.mkv"), Parsed("Sub 01.sc.ass"), Parsed("Video 01.mka"));
        viewModel.Mode = WorkMode.Subtitle;

        await Execute(viewModel);

        _service.Transfers.Should().ContainSingle().Which.Destination.Should().Be(Path.GetFullPath("/target/Video 01.zh-Hans.ass"));
    }

    [Theory]
    [InlineData(TransferMode.Move)]
    [InlineData(TransferMode.HardLink)]
    public async Task OneFailureDoesNotStopTheBatch(TransferMode mode)
    {
        var viewModel = Create([.. Enumerable.Range(1, 5).Select(i => Parsed($"Show 0{i}.mkv"))]);
        _service.FailingNames.UnionWith(["Show 02.mkv", "Show 04.mkv"]);

        await Execute(viewModel, mode);

        _service.Transfers.Should().HaveCount(3);
        viewModel.Files.Select(file => file.State).Should().Equal(FileState.Done, FileState.Failed, FileState.Done, FileState.Failed, FileState.Done);
        viewModel.Files[1].StateMessage.Should().Be("模拟的磁盘错误");
        viewModel.Status.Level.Should().Be(StatusLevel.Error);
        viewModel.Status.Text.Should().Contain("成功 3").And.Contain("失败 2");
        viewModel.IsTransferring.Should().BeFalse();
    }

    /// <summary>旧版在这里会静默覆盖，最后只剩一个文件，却报告全部成功。</summary>
    [Fact]
    public async Task ConflictingFilesAreSkippedAndReported()
    {
        var viewModel = Create(Parsed("[G] Show [NCOP].mkv"), Parsed("[G] Show [NCED].mkv"), Parsed("[G] Show [02].mkv"));

        await Execute(viewModel);

        _service.Transfers.Should().ContainSingle();
        viewModel.Files.Select(file => file.State).Should().Equal(FileState.Skipped, FileState.Skipped, FileState.Done);
        viewModel.Status.Level.Should().Be(StatusLevel.Warning);
        viewModel.Status.Text.Should().Contain("成功 1").And.Contain("跳过 2");
    }

    /// <summary>VCB-Studio 的正片目录里常有 [11.5] 这样的总集篇，不能连累真正的第 1 集。</summary>
    [Fact]
    public async Task HalfEpisodesDoNotBlockTheFirstEpisode()
    {
        const string tags = "[Ma10p_1080p][x265_flac].mkv";
        var viewModel = Create(Parsed($"[VCB-Studio] Hyouka [01]{tags}"), Parsed($"[VCB-Studio] Hyouka [11.5]{tags}"), Parsed($"[VCB-Studio] Hyouka [NCOP]{tags}"));
        viewModel.Files.Select(file => file.Conflict is null).Should().Equal(true, false, false);

        await Execute(viewModel);

        viewModel.Files.Select(file => file.State).Should().Equal(FileState.Done, FileState.Skipped, FileState.Skipped);
        viewModel.Files[1].StateMessage.Should().Contain("没有识别到集数");
    }

    /// <summary>VCB-Studio 的无字幕版 [23(Non Telop Ver.)] 与 [23] 放在同一个目录里。</summary>
    [Fact]
    public async Task AlternateVersionDoesNotBlockTheRegularEpisode()
    {
        const string tags = "[Ma10p_1080p][x265_flac].mkv";
        var viewModel = Create(Parsed($"[VCB-Studio] Slime [23(Non Telop Ver.)]{tags}"), Parsed($"[VCB-Studio] Slime [23]{tags}"));

        await Execute(viewModel);

        viewModel.Files.Select(file => file.State).Should().Equal(FileState.Skipped, FileState.Done);
        viewModel.Files[0].StateMessage.Should().Contain("另一个版本");
    }

    /// <summary>整季都写成另一个版本、没有普通正片时，集数照常使用。</summary>
    [Fact]
    public void SeasonOfAlternateVersionsKeepsItsEpisodeNumbers()
        => Create([.. Enumerable.Range(1, 13).Select(i => Parsed($"[VCB-S&philosophy-raws][Date A Live][BDRIP][{i:D2}(BDBOX Ver.)][Hi10P FLAC][1920X1080].mkv"))])
            .Files.Should().OnlyContain(file => file.Conflict == null).And.OnlyContain(file => !file.Preview.EpisodeAssumed);

    [Fact]
    public async Task MovedFileKeepsItsNameTagsAndPreviewInTheList()
    {
        var viewModel = Create(Parsed("[G] Show [01][1080p].mkv"), Parsed("[G] Show [01][1080p].sc.ass"));
        viewModel.Files[0].Probed = new MediaTags { AudioCodec = "FLAC" };
        viewModel.CheckAll();
        string[] previews = [.. viewModel.Files.Select(file => file.Preview.RelativePath)];

        await Execute(viewModel);

        viewModel.Files.Select(file => file.Name).Should().Equal(previews);
        viewModel.Files.Select(file => file.Preview.RelativePath).Should().Equal(previews);
        viewModel.Files.Should().OnlyContain(file => file.State == FileState.Done);
        viewModel.SelectedFile.Should().BeSameAs(viewModel.Files[0]);

        await Execute(viewModel);
        _service.Transfers.Should().HaveCount(2, "已经移动过的文件不应再次处理");
    }

    /// <summary>视频留在原处、字幕已改名后，两者的文件名不再相同，但仍应视为同一组。</summary>
    [Fact]
    public async Task MovedSubtitleKeepsTagsReadFromAVideoThatStayedBehind()
    {
        var viewModel = Create(Parsed("[G] Show [01][1080p].mkv"), Parsed("[G] Show [01][1080p].sc.ass"));
        viewModel.Files[0].Probed = new MediaTags { AudioCodec = "FLAC" };
        viewModel.SetChecked(viewModel.Files[0], false);

        await Execute(viewModel);

        viewModel.Files[1].Name.Should().Be("Show - S01E01 - [1080p][FLAC]-G.zh-Hans.ass");
        viewModel.Files[1].Preview.FileName.Should().Be(viewModel.Files[1].Name);
        viewModel.Files[1].State.Should().Be(FileState.Done);
    }

    [Fact]
    public async Task ChangingAParameterClearsTheOldResult()
    {
        var viewModel = Create(Parsed("Show 01.mkv"));
        await Execute(viewModel, TransferMode.Copy);
        viewModel.Files[0].State.Should().Be(FileState.Done);

        viewModel.GlobalTags = new MediaTags { Season = 3 };
        viewModel.Files[0].State.Should().Be(FileState.Pending);
    }

    [Fact]
    public async Task CancellingStopsAfterTheCurrentFile()
    {
        var viewModel = Create(Parsed("Show 01.mkv"), Parsed("Show 02.mkv"), Parsed("Show 03.mkv"));
        _service.OnTransfer = viewModel.Cancel;

        await Execute(viewModel);

        _service.Transfers.Should().ContainSingle();
        viewModel.Status.Text.Should().Contain("已停止").And.Contain("未处理 2");
    }

    /// <summary>界面每轮循环只能处理一次回调，逐个文件等待界面会让大批量改名非常慢。</summary>
    [Fact]
    public async Task LargeBatchesDoNotWaitForTheInterface()
    {
        var viewModel = Create([.. Enumerable.Range(1, 500).Select(i => Parsed($"Show E{i}.mkv"))]);
        int refreshed = 0;
        viewModel.FilesChanged += () => refreshed++;

        await Execute(viewModel);

        _service.Transfers.Should().HaveCount(500);
        viewModel.Files.Should().OnlyContain(file => file.State == FileState.Done);
        refreshed.Should().BeLessThan(50);
    }

    [Fact]
    public void RefusesToPlanWithoutFilesOrTarget()
    {
        Create().TryCreatePlan(TransferMode.Move).Should().BeNull();

        var viewModel = Create(Parsed("Show 01.mkv"));
        viewModel.UncheckAll();
        viewModel.TryCreatePlan(TransferMode.Move).Should().BeNull();
        viewModel.CheckAll();
        viewModel.TargetRoot = " ";
        viewModel.TryCreatePlan(TransferMode.Move).Should().BeNull();
        viewModel.Status.Level.Should().Be(StatusLevel.Warning);
    }

    // ---------- 扫描 ----------

    [Fact]
    public void TargetFollowsSourceUntilTheUserChangesIt()
    {
        using var first = new TemporaryDirectory();
        using var second = new TemporaryDirectory();
        var viewModel = new MainViewModel(_service) { SourceDirectory = first.FullName };
        viewModel.Scan();
        viewModel.TargetRoot.Should().Be(first.FullName);

        viewModel.TargetRoot = "/elsewhere";
        viewModel.SourceDirectory = second.FullName;
        viewModel.Scan();
        viewModel.TargetRoot.Should().Be("/elsewhere");
    }

    [Fact]
    public void UnreadableDirectoryClearsTheListAndReportsAnError()
    {
        var viewModel = Create(Parsed("Show 01.mkv"));
        viewModel.SourceDirectory = Path.Combine(Path.GetTempPath(), $"seiri-missing-{Guid.NewGuid()}");

        viewModel.Scan();

        viewModel.Files.Should().BeEmpty();
        viewModel.SelectedFile.Should().BeNull();
        viewModel.Status.Level.Should().Be(StatusLevel.Error);
    }

    // ---------- 媒体信息 ----------

    [Fact]
    public async Task ProbedTagsReplaceTheOnesInTheFileName()
    {
        using var directory = new TemporaryDirectory();
        foreach (string name in new[] { "Show 01 [720p x264].mkv", "Show 02 [720p x264].mkv", "Show 02 [720p x264].sc.ass" }) directory.Write(name);
        // 第 2 集读取失败，退回文件名识别。
        var probe = new FakeProbe((name, _) => Task.FromResult(name.Contains("01") ? new MediaTags { Resolution = "1080p", VideoCodec = "x265" } : null));
        var viewModel = new MainViewModel(_service, probe) { SourceDirectory = directory.FullName };

        viewModel.Scan();
        await viewModel.ProbeTask;

        viewModel.Files.Select(file => file.Preview.FileName).Should().BeEquivalentTo(
            ["Show - S01E01 - [1080p][x265].mkv", "Show - S01E02 - [720p][x264].mkv", "Show - S01E02 - [720p][x264].zh-Hans.ass"]);
        viewModel.IsProbing.Should().BeFalse();
        viewModel.Status.Text.Should().Contain("1 个无法读取");
    }

    [Fact]
    public async Task ExecutionWaitsForProbingAndCancellingFallsBackToFileNames()
    {
        using var directory = new TemporaryDirectory();
        directory.Write("Show 01 [720p].mkv");
        directory.Write("Show 02 [720p].mkv");
        var probe = new FakeProbe(async (name, token) =>
        {
            if (name.Contains("02")) await Task.Delay(Timeout.Infinite, token);
            return new MediaTags { Resolution = "1080p" };
        });
        var viewModel = new MainViewModel(_service, probe) { SourceDirectory = directory.FullName };

        viewModel.Scan();
        viewModel.IsProbing.Should().BeTrue();
        viewModel.TryCreatePlan(TransferMode.Move).Should().BeNull("名称还会变化");
        viewModel.Cancel();
        await viewModel.ProbeTask;

        viewModel.IsProbing.Should().BeFalse();
        viewModel.Files.Select(file => file.Preview.FileName).Should().Equal("Show - S01E01 - [720p].mkv", "Show - S01E02 - [720p].mkv");
        viewModel.TryCreatePlan(TransferMode.Move).Should().NotBeNull();
    }

    [Fact]
    public async Task RescanningReplacesTheRunningProbe()
    {
        using var first = new TemporaryDirectory();
        using var second = new TemporaryDirectory();
        first.Write("Old 01.mkv");
        second.Write("New 01.mkv");
        var probe = new FakeProbe(async (name, token) =>
        {
            if (name.StartsWith("Old")) await Task.Delay(Timeout.Infinite, token);
            return new MediaTags { Resolution = "1080p" };
        });
        var viewModel = new MainViewModel(_service, probe) { SourceDirectory = first.FullName };
        viewModel.Scan();
        var abandoned = viewModel.ProbeTask;

        viewModel.SourceDirectory = second.FullName;
        viewModel.Scan();
        await Task.WhenAll(abandoned, viewModel.ProbeTask);

        viewModel.Files.Should().ContainSingle().Which.Preview.FileName.Should().Be("New - S01E01 - [1080p].mkv");
        viewModel.IsProbing.Should().BeFalse();
        viewModel.Status.Level.Should().Be(StatusLevel.Success);
    }
}
