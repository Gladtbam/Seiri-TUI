using FluentAssertions;
using SeiriTUI.Models;
using SeiriTUI.Services;
using SeiriTUI.ViewModels;
using SeiriTUI.Views;
using SeiriTUI.Views.Controls;
using System.Drawing;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using static SeiriTUI.Tests.TestFiles;

namespace SeiriTUI.Tests;

public sealed class MainWindowTests : IDisposable
{
    private readonly FakeTransferService _service = new();
    private readonly MainViewModel _viewModel;
    private readonly List<TransferPlan> _confirmations = [];
    private readonly MainWindow _window;
    private bool _confirm = true;

    public MainWindowTests()
    {
        _viewModel = new MainViewModel(_service) { TargetRoot = "/target" };
        _window = new MainWindow(_viewModel, plan =>
        {
            _confirmations.Add(plan);
            return _confirm;
        });
        _window.BeginInit();
        _window.EndInit();
        Resize(160, 40);
    }

    public void Dispose() => _window.Dispose();

    private FileTableView Table => Find<FileTableView>().Single();
    private TagPanel Tags => Find<TagPanel>().Single();

    private void Resize(int width, int height)
    {
        _window.Frame = new Rectangle(0, 0, width, height);
        _window.Layout(new Size(width, height));
    }

    private IEnumerable<T> Find<T>(View? root = null) where T : View => Descendants(root ?? _window).OfType<T>();

    private static IEnumerable<View> Descendants(View view) => view.SubViews.SelectMany(child => Descendants(child).Prepend(child));

    /// <summary>参数表格中某一列的编辑控件，第一个是全局，第二个是此文件。</summary>
    private View[] Editors(string header)
    {
        var label = Find<Label>(Tags).Single(view => view.Text == header);
        return [.. Tags.SubViews.Where(view => view is TextField or ChoiceButton && view.Frame.X == label.Frame.X && Math.Abs(view.Frame.Y - label.Frame.Y) <= 2).OrderBy(view => view.Frame.Y)];
    }

    private void Load(params string[] names) => _viewModel.Load(names.Select(Parsed));

    private void LoadEpisodes(int count, string extension = "mkv") => Load([.. Enumerable.Range(1, count).Select(i => $"Show {i:00}.{extension}")]);

    // ---------- 列表 ----------

    [Fact]
    public void KeysMoveTheSelectionAndUpdateTheDetails()
    {
        LoadEpisodes(3);
        Table.NewKeyDownEvent(Key.CursorDown);
        _viewModel.SelectedFile.Should().BeSameAs(_viewModel.Files[1]);
        Find<Label>(Tags).Should().Contain(label => label.Text == "Show 02.mkv").And.Contain(label => label.Text == "Show - S01E02.mkv");

        Table.NewKeyDownEvent(Key.End);
        Table.NewKeyDownEvent(Key.CursorDown);
        _viewModel.SelectedFile.Should().BeSameAs(_viewModel.Files[2]);
        Table.NewKeyDownEvent(Key.Home);
        _viewModel.SelectedFile.Should().BeSameAs(_viewModel.Files[0]);
    }

    [Theory]
    [InlineData(WorkMode.Series)]
    [InlineData(WorkMode.Subtitle)]
    public void SelectedFileStaysFullyVisibleWhileNavigating(WorkMode mode)
    {
        LoadEpisodes(40, "ass");
        _viewModel.Mode = mode;
        int rows = mode == WorkMode.Subtitle ? 2 : 1;
        Resize(160, 23); // 列表区域的高度为奇数，字幕模式下会出现只露出一行的情况

        Key[] keys = [.. Enumerable.Repeat(Key.CursorDown, 15), Key.PageDown, Key.PageDown, Key.PageUp, Key.End, Key.CursorUp, .. Enumerable.Repeat(Key.CursorUp, 15), Key.Home];
        foreach (var key in keys)
        {
            Table.NewKeyDownEvent(key);
            int first = _viewModel.VisibleFiles.ToList().IndexOf(_viewModel.SelectedFile!) * rows;
            first.Should().BeGreaterThanOrEqualTo(Table.Viewport.Y, "按下 {0} 后", key);
            (first + rows).Should().BeLessThanOrEqualTo(Table.Viewport.Bottom, "按下 {0} 后", key);
        }
        Table.Viewport.Y.Should().Be(0);
    }

    [Fact]
    public void WheelScrollsWithoutChangingTheSelection()
    {
        LoadEpisodes(100);
        for (int i = 0; i < 5; i++) Table.NewMouseEvent(new Mouse { Flags = MouseFlags.WheeledDown });

        Table.Viewport.Y.Should().Be(5);
        _viewModel.SelectedFile.Should().BeSameAs(_viewModel.Files[0]);

        _viewModel.CheckAll();
        Table.Viewport.Y.Should().Be(5, "刷新不应改变滚动位置");

        LoadEpisodes(3);
        Table.Viewport.Y.Should().Be(0, "列表变短后不应停在空白处");
    }

    [Fact]
    public void LongNamesScrollHorizontallyButNotIntoEmptySpace()
    {
        Load(new string('长', 100) + " 01.mkv");
        for (int i = 0; i < 3; i++) Table.NewKeyDownEvent(Key.CursorRight);
        Table.HorizontalOffset.Should().Be(12);

        for (int i = 0; i < 200; i++) Table.NewKeyDownEvent(Key.CursorRight);
        Table.HorizontalOffset.Should().BeLessThan(220);
        for (int i = 0; i < 200; i++) Table.NewKeyDownEvent(Key.CursorLeft);
        Table.HorizontalOffset.Should().Be(0);
    }

    [Fact]
    public void KeyboardChecksFilesAndHiddenVideosAreUntouched()
    {
        Load("Show 01.mkv", "Show 01.ass", "Show 02.ass");
        _viewModel.Mode = WorkMode.Subtitle;

        Table.NewKeyDownEvent(Key.Space);
        _viewModel.Files.Select(file => file.IsChecked).Should().Equal(true, false, true);
        Table.NewKeyDownEvent(Key.U.WithCtrl);
        _viewModel.Files.Select(file => file.IsChecked).Should().Equal(true, false, false);
        Table.NewKeyDownEvent(Key.A.WithCtrl);
        _viewModel.Files.Should().OnlyContain(file => file.IsChecked);
    }

    [Theory]
    [InlineData(2)] // 第二个字幕的视频行
    [InlineData(3)] // 第二个字幕的字幕行
    public void ClickingEitherSubtitleLineSelectsTheFileAndTheBoxTogglesIt(int row)
    {
        LoadEpisodes(3, "ass");
        _viewModel.Mode = WorkMode.Subtitle;

        Table.NewMouseEvent(new Mouse { Position = new Point(20, row), Flags = MouseFlags.LeftButtonClicked });
        _viewModel.SelectedFile.Should().BeSameAs(_viewModel.Files[1]);
        _viewModel.Files.Should().OnlyContain(file => file.IsChecked);

        Table.NewMouseEvent(new Mouse { Position = new Point(1, row), Flags = MouseFlags.LeftButtonClicked });
        _viewModel.Files.Select(file => file.IsChecked).Should().Equal(true, false, true);
    }

    [Fact]
    public void HeaderCountsMatchedSubtitlesAndConflicts()
    {
        Load("Show 01.mkv", "Show 01.ass", "Show 99.ass", "Other 01.srt", "Other 01.ass");
        _viewModel.SetChecked(_viewModel.Files[2], false);
        _viewModel.Mode = WorkMode.Subtitle;

        Find<Label>().Should().Contain(label => label.Text == "匹配预览（已匹配 3/4）");
        // Show 01.ass 与视频同名，只有片名不同的 Other 01.ass 让出名称。
        Descendants(_window).Should().Contain(view => view.Title == "文件（3/4 已勾选，1 个冲突）");
    }

    // ---------- 参数 ----------

    [Fact]
    public void ChoiceButtonsCycleWithAcceptAndWheel()
    {
        LoadEpisodes(1);
        var button = (ChoiceButton)Editors("分辨率")[0];

        button.InvokeCommand(Command.Accept);
        _viewModel.GlobalTags.Resolution.Should().Be("2160p");
        button.NewMouseEvent(new Mouse { Flags = MouseFlags.WheeledDown });
        _viewModel.GlobalTags.Resolution.Should().Be("1440p");
        button.NewMouseEvent(new Mouse { Flags = MouseFlags.WheeledUp });
        button.NewMouseEvent(new Mouse { Flags = MouseFlags.WheeledUp });
        _viewModel.GlobalTags.Resolution.Should().BeNull();
        button.Text.Should().Be("自动");
    }

    [Fact]
    public void ChoosingAnAudioCodecFillsTheUsualChannelsButKeepsTheUsersChoice()
    {
        LoadEpisodes(1);
        var codec = (ChoiceButton)Editors("音频编码")[0];
        var channel = (ChoiceButton)Editors("声道")[0];

        codec.InvokeCommand(Command.Accept);
        (_viewModel.GlobalTags.AudioCodec, _viewModel.GlobalTags.AudioChannel).Should().Be(("AAC", "2.0"));
        channel.Text.Should().Be("2.0");

        channel.NewMouseEvent(new Mouse { Flags = MouseFlags.WheeledDown });
        codec.InvokeCommand(Command.Accept);
        (_viewModel.GlobalTags.AudioCodec, _viewModel.GlobalTags.AudioChannel).Should().Be(("FLAC", "2.1"));
    }

    [Fact]
    public void IncompleteEpisodeRangeIsNotRewrittenWhileTyping()
    {
        LoadEpisodes(2);
        var episode = (TextField)Editors("集")[1];

        episode.Text = "1-";
        episode.Text.Should().Be("1-");
        episode.Text = "1-3";

        episode.Text.Should().Be("1-3");
        _viewModel.Files[0].Preview.FileName.Should().Be("Show - S01E01-E03.mkv");
        _viewModel.Files[1].Overrides.Should().Be(MediaTags.Empty);
    }

    [Fact]
    public void FileParametersFollowTheSelectedFile()
    {
        LoadEpisodes(2);
        var name = (TextField)Editors("名称")[1];
        name.Text = "First";

        Table.NewKeyDownEvent(Key.CursorDown);
        name.Text.Should().BeEmpty();
        _viewModel.Files.Select(file => file.Overrides.ShowName).Should().Equal("First", null);

        Table.NewKeyDownEvent(Key.CursorUp);
        name.Text.Should().Be("First");
    }

    /// <summary>视频没写季、字幕有好几季时说明是按第 1 季匹配的，在"全局"填写季以后改用那一季的字幕。</summary>
    [Fact]
    public void FillingInTheGlobalSeasonChoosesTheSeasonOfThePack()
    {
        Load("[B] Kimetsu no Yaiba Yuukaku-hen [01].mkv", "鬼灭之刃 S1 [01].ass", "鬼灭之刃 S3 [01].ass");
        _viewModel.Mode = WorkMode.Subtitle;
        Find<Label>().Should().Contain(label => label.Text == "匹配预览（已匹配 1/2，视频按第 1 季）");
        Descendants(Tags).OfType<Label>().Should().Contain(label => label.Text.Contains("视频没写季，暂按第 1 季匹配"));

        ((TextField)Editors("季")[0]).Text = "3";

        _viewModel.VisibleFiles.Select(file => file.Preview.MatchedVideo is not null).Should().Equal(false, true);
        Find<Label>().Should().Contain(label => label.Text == "匹配预览（已匹配 1/2）");
    }

    /// <summary>目录里有几部动画、片名又对不上时，按提示在"此文件"填写名称就能匹配。</summary>
    [Fact]
    public void FillingInTheShowNameMatchesAnAmbiguousSubtitle()
    {
        Load("[A] Bocchi the Rock [01].mkv", "[B] Sousou no Frieren [01].mkv", "[S] 葬送のフリーレン [01][CHS].ass");
        _viewModel.Mode = WorkMode.Subtitle;
        Descendants(Tags).OfType<Label>().Select(label => label.Text).Should().Contain(text => text.Contains("无法判断属于哪一部动画"));

        ((TextField)Editors("名称")[1]).Text = "Sousou no Frieren";

        _viewModel.VisibleFiles.Single().Preview.MatchedVideo!.Name.Should().Be("[B] Sousou no Frieren [01].mkv");
        Descendants(Tags).OfType<Label>().Select(label => label.Text).Should().NotContain(text => text.Contains("无法判断属于哪一部动画"));
    }

    [Fact]
    public void GlobalEpisodeColumnIsTheStartEpisode()
    {
        LoadEpisodes(2);
        ((TextField)Editors("集")[0]).Text = "13";
        _viewModel.Files.Select(file => file.Preview.FileName).Should().Equal("Show - S01E13.mkv", "Show - S01E14.mkv");
    }

    [Theory]
    [InlineData(WorkMode.Series, true, true)]
    [InlineData(WorkMode.Movie, false, true)]
    [InlineData(WorkMode.Subtitle, true, false)]
    public void OnlyParametersUsedByTheModeAreShown(WorkMode mode, bool episode, bool resolution)
    {
        LoadEpisodes(1, "ass");
        _viewModel.Mode = mode;
        Find<Label>(Tags).Single(label => label.Text == "集").Visible.Should().Be(episode);
        Find<Label>(Tags).Single(label => label.Text == "分辨率").Visible.Should().Be(resolution);
    }

    // ---------- 布局 ----------

    [Theory]
    [InlineData(80, 24)]
    [InlineData(100, 30)]
    [InlineData(160, 40)]
    public void EveryControlFitsAndDoesNotOverlap(int width, int height)
    {
        LoadEpisodes(5);
        foreach (var mode in Enum.GetValues<WorkMode>())
        {
            _viewModel.Mode = mode;
            Resize(width, height);
            foreach (var panel in new View[] { Tags, Find<SourcePanel>().Single() })
            {
                var controls = panel.SubViews.Where(view => view.Visible && view is TextField or Button or CheckBox or OptionSelector).ToList();
                foreach (var control in controls)
                {
                    control.Frame.Right.Should().BeLessThanOrEqualTo(panel.Viewport.Width, "{0} 应在 {1} 列内（{2}）", control, width, mode);
                    controls.Where(other => other != control && other.Frame.IntersectsWith(control.Frame)).Should().BeEmpty("{0} 不应被遮挡（{1}）", control, mode);
                }
            }
            Table.Viewport.Height.Should().BeGreaterThanOrEqualTo(3, "列表至少要能显示几行（{0}）", mode);
        }
    }

    [Fact]
    public void FieldsStandOutFromTheBackground()
    {
        LoadEpisodes(1);
        var background = _window.GetAttributeForRole(VisualRole.Normal).Background;
        foreach (var field in Find<TextField>())
        {
            var editable = field.GetAttributeForRole(VisualRole.Editable);
            editable.Background.Should().NotBe(background);
            editable.Foreground.Should().NotBe(editable.Background);
        }
    }

    [Fact]
    public void ScanningShowsTheBeginningOfALongTargetPath()
    {
        using var directory = new TemporaryDirectory();
        _viewModel.TargetRoot = _viewModel.SourceDirectory;
        var paths = Find<PathField>().ToArray();
        paths[0].Text = directory.FullName;

        Find<Button>().Single(button => button.Text == "扫描").InvokeCommand(Command.Accept);

        paths[1].Text.Should().Be(directory.FullName);
        paths[1].ScrollOffset.Should().Be(0);
    }

    // ---------- 执行 ----------

    private Task Press(Key key)
    {
        Find<Shortcut>().Single(shortcut => shortcut.Key == key).Action!();
        return _viewModel.TransferTask;
    }

    public static TheoryData<Key, TransferMode> Shortcuts => new() { { Key.F6, TransferMode.Move }, { Key.F7, TransferMode.Copy }, { Key.F8, TransferMode.HardLink } };

    [Theory]
    [MemberData(nameof(Shortcuts), DisableDiscoveryEnumeration = true)]
    public async Task ShortcutsAskBeforeTouchingFiles(Key key, TransferMode mode)
    {
        LoadEpisodes(2);
        _confirm = false;
        await Press(key);
        _confirmations.Should().ContainSingle().Which.Mode.Should().Be(mode);
        _service.Transfers.Should().BeEmpty();

        _confirm = true;
        await Press(key);
        _service.Transfers.Should().HaveCount(2).And.OnlyContain(transfer => transfer.Mode == mode);
    }

    [Fact]
    public async Task NothingToDoNeedsNoConfirmation()
    {
        Load("[G] Show [NCOP].mkv", "[G] Show [NCED].mkv");
        await Press(Key.F6);
        _confirmations.Should().BeEmpty();
        _viewModel.Status.Text.Should().Contain("跳过 2");
    }

    [Fact]
    public async Task ConfirmationListsWhatWillBeSkipped()
    {
        Load("[G] Show [NCOP].mkv", "[G] Show [NCED].mkv", "[G] Show [02].mkv");
        await Press(Key.F7);
        Dialogs.Summarize(_confirmations.Single()).Should()
            .Contain("复制 1 个文件到").And.Contain(Path.GetFullPath("/target")).And.Contain("2 个与其他文件的目标名相同");
    }

    [Fact]
    public async Task ConfirmationTellsExtractingFromMoving()
    {
        _viewModel.Mode = WorkMode.Subtitle;
        _viewModel.Load([Parsed("Show 01.mkv"), Parsed("Show 01.sc.ass"), Archived("Show 01.tc.ass"), Archived("Show 02.tc.ass")]);
        await Press(Key.F6);

        Dialogs.Summarize(_confirmations.Single()).Should().Contain("移动 1 个文件，并从压缩包解压 2 个字幕到");
        _service.Transfers.Should().ContainSingle();
        _service.Extractions.Should().HaveCount(2);
        _viewModel.Status.Text.Should().Be("移动和解压完成：成功 3");
    }

    [Fact]
    public void ArchiveFieldAppearsOnlyInSubtitleMode()
    {
        LoadEpisodes(2, "ass");
        var field = Find<PathField>().Last();
        int height = Table.Viewport.Height;
        field.Visible.Should().BeFalse();

        _viewModel.Mode = WorkMode.Subtitle;
        Resize(160, 40);
        field.Visible.Should().BeTrue();
        field.Frame.Bottom.Should().BeLessThanOrEqualTo(Find<SourcePanel>().Single().Viewport.Height, "不应被面板截断");
        field.Text = "/downloads/a.zip";
        _viewModel.ArchivePath.Should().Be("/downloads/a.zip");

        _viewModel.Mode = WorkMode.Series;
        Resize(160, 40);
        field.Visible.Should().BeFalse();
        Table.Viewport.Height.Should().Be(height);
    }

    [Fact]
    public async Task ParametersAreLockedWhileTransferring()
    {
        LoadEpisodes(1);
        bool? enabled = null;
        _service.OnTransfer = () => enabled = Tags.Enabled || Find<SourcePanel>().Single().Enabled;
        await Press(Key.F6);
        enabled.Should().BeFalse();
        Tags.Enabled.Should().BeTrue();
    }

    [Theory]
    [InlineData("中文abc", 0, 6, "中文ab")]
    [InlineData("中文abc", 1, 4, " 文a")]  // 起点落在“中”的后半格
    [InlineData("中文abc", 0, 3, "中 ")]   // 终点落在“文”的前半格
    [InlineData("abc", 0, 5, "abc  ")]
    [InlineData("abc", 9, 2, "  ")]
    public void TextIsCutByDisplayWidth(string text, int start, int width, string expected)
        => TextColumns.Slice(text, start, width).Should().Be(expected);
}
