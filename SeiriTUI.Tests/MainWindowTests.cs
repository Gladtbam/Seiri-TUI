using SeiriTUI.Models;
using SeiriTUI.Views;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace SeiriTUI.Tests;

public class MainWindowTests
{
    [Fact]
    public void SelectingEitherListUpdatesBothListsAndDetails()
    {
        using var window = new MainWindow();
        var first = new MediaFileItem { OriginalFileName = "First.mkv" };
        var second = new MediaFileItem { OriginalFileName = "Second.mkv" };
        window.ViewModel.MediaFiles.Add(first);
        window.ViewModel.MediaFiles.Add(second);
        window.RefreshLists();
        var lists = Descendants(window).OfType<ListView>().ToArray();

        lists[1].Value = 1;

        Assert.Equal(1, lists[0].Value);
        Assert.Same(second, window.ViewModel.SelectedItem);

        lists[0].Value = 0;

        Assert.Equal(0, lists[1].Value);
        Assert.Same(first, window.ViewModel.SelectedItem);
    }

    [Fact]
    public void RefreshPreservesSelectionAndItemOverrides()
    {
        using var window = new MainWindow();
        window.ViewModel.MediaFiles.Add(new MediaFileItem { OriginalFileName = "First.mkv" });
        var item = new MediaFileItem { OriginalFileName = "Second.mkv", Season = 3, Episode = 7, Language = "zh-Hans" };
        window.ViewModel.MediaFiles.Add(item);
        window.RefreshLists();
        var lists = Descendants(window).OfType<ListView>().ToArray();
        lists[0].Value = 1;

        window.RefreshLists();

        Assert.All(lists, list => Assert.Equal(1, list.Value));
        Assert.Same(item, window.ViewModel.SelectedItem);
        Assert.Equal(3, item.Season);
        Assert.Equal(7, item.Episode);
        Assert.Equal("zh-Hans", item.Language);
    }

    [Fact]
    public void MarkingFilteredSubtitleDoesNotMarkHiddenVideo()
    {
        using var window = new MainWindow();
        var video = new MediaFileItem { OriginalFileName = "Video.mkv", FileType = MediaFileType.Video, IsSelected = false };
        var subtitle = new MediaFileItem { OriginalFileName = "Subtitle.ass", FileType = MediaFileType.Subtitle, IsSelected = false };
        window.ViewModel.MediaFiles.Add(video);
        window.ViewModel.MediaFiles.Add(subtitle);
        window.ViewModel.SubtitleMatchingMode = true;
        var selectionMode = Descendants(window).OfType<CheckBox>().Single(view => view.Text == "启用部分勾选模式");
        selectionMode.Value = CheckState.Checked;
        var list = Descendants(window).OfType<ListView>().First();
        list.Value = 0;

        list.NewKeyDownEvent(Key.Space);

        Assert.True(subtitle.IsSelected);
        Assert.False(video.IsSelected);
    }

    [Fact]
    public void CycleButtonSupportsAcceptAndMouseWheel()
    {
        using var window = new MainWindow();
        var button = Descendants(window).OfType<Button>().First(view => view.Text == "(无)");

        button.InvokeCommand(Command.Accept);
        Assert.Equal("2160p", window.ViewModel.GlobalResolution);

        button.NewMouseEvent(new Mouse { Flags = MouseFlags.WheeledDown });
        Assert.Equal("1080p", window.ViewModel.GlobalResolution);

        button.NewMouseEvent(new Mouse { Flags = MouseFlags.WheeledUp });
        Assert.Equal("2160p", window.ViewModel.GlobalResolution);
    }

    [Fact]
    public void BulkMarkCommandsUpdateTheDisplayedItems()
    {
        using var window = new MainWindow();
        window.ViewModel.MediaFiles.Add(new MediaFileItem { OriginalFileName = "First.mkv", IsSelected = false });
        window.ViewModel.MediaFiles.Add(new MediaFileItem { OriginalFileName = "Second.mkv", IsSelected = false });
        Descendants(window).OfType<CheckBox>().Single(view => view.Text == "启用部分勾选模式").Value = CheckState.Checked;
        var list = Descendants(window).OfType<ListView>().First();

        list.NewKeyDownEvent(Key.A.WithCtrl);
        Assert.All(window.ViewModel.MediaFiles, item => Assert.True(item.IsSelected));

        list.NewKeyDownEvent(Key.U.WithCtrl);
        Assert.All(window.ViewModel.MediaFiles, item => Assert.False(item.IsSelected));
    }

    [Fact]
    public void ScrollingEitherListKeepsTheOtherListAligned()
    {
        using var window = new MainWindow();
        for (int i = 0; i < 30; i++)
            window.ViewModel.MediaFiles.Add(new MediaFileItem { OriginalFileName = $"Episode{i}.mkv" });
        window.RefreshLists();
        var lists = Descendants(window).OfType<ListView>().ToArray();
        foreach (var list in lists)
            list.Frame = new System.Drawing.Rectangle(0, 0, 40, 5);

        lists[0].ScrollVertical(4);
        Assert.Equal(4, lists[1].Viewport.Y);

        lists[1].ScrollVertical(3);
        Assert.Equal(7, lists[0].Viewport.Y);

        window.RefreshLists();
        Assert.All(lists, list => Assert.Equal(7, list.Viewport.Y));
    }

    [Fact]
    public void ButtonsFitTheExistingSingleRowLayoutAndCanReceiveFocus()
    {
        using var window = new MainWindow();
        window.BeginInit();
        window.EndInit();
        window.Layout(new System.Drawing.Size(180, 50));

        foreach (var button in Descendants(window).OfType<Button>().Where(button => button.Visible))
        {
            Assert.Equal(1, button.Frame.Height);
            Assert.True(button.SetFocus(), button.Text);
        }
    }

    [Fact]
    public void SwitchingToAnEmptyFilteredListClearsTheSelection()
    {
        using var window = new MainWindow();
        window.ViewModel.MediaFiles.Add(new MediaFileItem { OriginalFileName = "Video.mkv", FileType = MediaFileType.Video });
        window.RefreshLists();
        Assert.NotNull(window.ViewModel.SelectedItem);

        window.ViewModel.SubtitleMatchingMode = true;
        window.RefreshLists();

        Assert.Null(window.ViewModel.SelectedItem);
        Assert.All(Descendants(window).OfType<ListView>(), list => Assert.Null(list.Value));
    }

    [Fact]
    public void EditingAnEpisodeRangePreservesIncompleteInputUntilItIsFinished()
    {
        using var window = new MainWindow();
        var item = new MediaFileItem { OriginalFileName = "Episode.mkv", Episode = 1 };
        window.ViewModel.MediaFiles.Add(item);
        window.RefreshLists();
        var details = Descendants(window).OfType<FrameView>().Single(view => view.Title == "文件参数");
        var episode = Descendants(details).OfType<TextField>().ElementAt(1);

        episode.Text = "1-";
        Assert.Equal("1-", episode.Text);

        episode.Text = "1-3";
        Assert.Equal("1-3", episode.Text);
        Assert.Equal(1, item.Episode);
        Assert.Equal(3, item.EpisodeEnd);
    }

    [Fact]
    public void ButtonsUseBracketsSupportedByTheOriginalConsoleFont()
    {
        using var window = new MainWindow();
        window.BeginInit();
        window.EndInit();
        window.Layout(new System.Drawing.Size(180, 50));

        foreach (var button in Descendants(window).OfType<Button>())
        {
            Assert.StartsWith("[", button.TextFormatter.Text);
            Assert.EndsWith("]", button.TextFormatter.Text);
        }
    }

    [Fact]
    public void TextFieldsRemainVisibleAgainstTheWindowBackground()
    {
        using var window = new MainWindow();
        var background = window.GetAttributeForRole(VisualRole.Normal).Background;

        foreach (var field in Descendants(window).OfType<TextField>())
        {
            var editable = field.GetAttributeForRole(VisualRole.Editable);
            Assert.NotEqual(background, editable.Background);
            Assert.NotEqual(editable.Foreground, editable.Background);
        }
    }

    [Fact]
    public void ScanningALongPathShowsTheBeginningOfTheOutputPath()
    {
        var directory = Directory.CreateTempSubdirectory("SeiriTUI-path-preview-");
        try
        {
            using var window = new MainWindow();
            window.BeginInit();
            window.EndInit();
            window.Layout(new System.Drawing.Size(180, 50));
            var paths = Descendants(window).OfType<TextField>()
                .Where(field => field.Text == Directory.GetCurrentDirectory()).ToArray();
            paths[0].Text = directory.FullName;

            Descendants(window).OfType<Button>().Single(button => button.Text == "执行扫描")
                .InvokeCommand(Command.Accept);

            Assert.Equal(directory.FullName, paths[1].Text);
            Assert.Equal(0, paths[1].ScrollOffset);
        }
        finally { directory.Delete(); }
    }

    [Fact]
    public void SubtitlePreviewSeparatesVideoAndTargetNamesIntoAlignedRows()
    {
        using var window = new MainWindow();
        window.ViewModel.MediaFiles.Add(new MediaFileItem
        {
            OriginalFileName = "Video S01E01.mkv", Episode = 1, FileType = MediaFileType.Video
        });
        window.ViewModel.MediaFiles.Add(new MediaFileItem
        {
            OriginalFileName = "Subtitle 01.ass", Episode = 1, Extension = ".ass",
            Language = "zh-Hans", FileType = MediaFileType.Subtitle
        });
        window.ViewModel.MediaFiles.Add(new MediaFileItem
        {
            OriginalFileName = "Subtitle 99.ass", Episode = 99, Extension = ".ass",
            FileType = MediaFileType.Subtitle
        });
        window.ViewModel.SubtitleMatchingMode = true;

        window.RefreshLists();

        var lists = Descendants(window).OfType<ListView>().ToArray();
        Assert.Equal(4, lists[0].Source!.Count);
        var preview = lists[1].Source!.ToList().Cast<string>().ToArray();
        Assert.Equal(4, preview.Length);
        Assert.Equal("匹配视频: Video S01E01.mkv", preview[0]);
        Assert.Equal("目标字幕: Video S01E01.zh-Hans.ass", preview[1]);
        Assert.Contains("未匹配", preview[2]);
        Assert.StartsWith("目标字幕:", preview[3]);
        Assert.Contains("已匹配 1/2", lists[1].SuperView!.Title);
    }

    [Fact]
    public void SubtitlePreviewNavigationSelectsWholeFilesAndEitherLineUpdatesDetails()
    {
        using var window = new MainWindow();
        var subtitles = Enumerable.Range(1, 3).Select(i => new MediaFileItem
        {
            OriginalFileName = $"Subtitle {i}.ass", Episode = i, FileType = MediaFileType.Subtitle
        }).ToArray();
        foreach (var subtitle in subtitles) window.ViewModel.MediaFiles.Add(subtitle);
        window.ViewModel.SubtitleMatchingMode = true;
        window.RefreshLists();
        var lists = Descendants(window).OfType<ListView>().ToArray();

        lists[1].NewKeyDownEvent(Key.CursorDown);
        Assert.Same(subtitles[1], window.ViewModel.SelectedItem);
        Assert.All(lists, list => Assert.Equal(2, list.Value));

        lists[1].Value = 5;
        Assert.Same(subtitles[2], window.ViewModel.SelectedItem);
        Assert.Equal(5, lists[0].Value);

        lists[0].NewKeyDownEvent(Key.CursorUp);
        Assert.Same(subtitles[1], window.ViewModel.SelectedItem);

        window.RefreshLists();
        Assert.Same(subtitles[1], window.ViewModel.SelectedItem);
        Assert.All(lists, list => Assert.Equal(2, list.Value));
    }

    [Fact]
    public void MarkingEitherSubtitleLineMarksOnlyThatFileAndBulkCommandsKeepRowsTogether()
    {
        using var window = new MainWindow();
        var video = new MediaFileItem { OriginalFileName = "Video.mkv", FileType = MediaFileType.Video };
        var first = new MediaFileItem { OriginalFileName = "First.ass", Episode = 1, FileType = MediaFileType.Subtitle };
        var second = new MediaFileItem { OriginalFileName = "Second.ass", Episode = 2, FileType = MediaFileType.Subtitle };
        window.ViewModel.MediaFiles.Add(video);
        window.ViewModel.MediaFiles.Add(first);
        window.ViewModel.MediaFiles.Add(second);
        window.ViewModel.SubtitleMatchingMode = true;
        Descendants(window).OfType<CheckBox>().Single(view => view.Text == "启用部分勾选模式").Value = CheckState.Checked;
        var list = Descendants(window).OfType<ListView>().First();

        list.Value = 1;
        list.NewKeyDownEvent(Key.Space);

        Assert.True(first.IsSelected);
        Assert.False(second.IsSelected);
        Assert.False(video.IsSelected);
        Assert.True(list.Source!.IsMarked(0));
        Assert.True(list.Source.IsMarked(1));

        list.NewKeyDownEvent(Key.A.WithCtrl);
        Assert.True(first.IsSelected);
        Assert.True(second.IsSelected);
        Assert.False(video.IsSelected);
        list.NewKeyDownEvent(Key.U.WithCtrl);
        Assert.False(first.IsSelected);
        Assert.False(second.IsSelected);
    }

    [Fact]
    public void SwitchingOutOfSubtitlePreviewRestoresSingleRowsAndKeepsTheSelectedFile()
    {
        using var window = new MainWindow();
        window.ViewModel.MediaFiles.Add(new MediaFileItem { OriginalFileName = "Video.mkv" });
        var first = new MediaFileItem { OriginalFileName = "First.ass", FileType = MediaFileType.Subtitle };
        var second = new MediaFileItem { OriginalFileName = "Second.ass", FileType = MediaFileType.Subtitle };
        window.ViewModel.MediaFiles.Add(first);
        window.ViewModel.MediaFiles.Add(second);
        window.ViewModel.SubtitleMatchingMode = true;
        window.RefreshLists();
        var lists = Descendants(window).OfType<ListView>().ToArray();
        Assert.Equal(4, lists[0].Source!.Count);
        lists[1].Value = 2;
        Assert.Same(second, window.ViewModel.SelectedItem);

        window.ViewModel.SubtitleMatchingMode = false;
        window.RefreshLists();

        Assert.Same(second, window.ViewModel.SelectedItem);
        Assert.All(lists, list => Assert.Equal(3, list.Source!.Count));
        Assert.All(lists, list => Assert.Equal(2, list.Value));
    }

    [Fact]
    public void SubtitlePreviewHighlightsBothSelectedLinesAndWarnsAboutUnmatchedFiles()
    {
        using var window = new MainWindow();
        window.ViewModel.MediaFiles.Add(new MediaFileItem { OriginalFileName = "Video.mkv", Episode = 1 });
        window.ViewModel.MediaFiles.Add(new MediaFileItem { OriginalFileName = "First.ass", Episode = 1, FileType = MediaFileType.Subtitle });
        window.ViewModel.MediaFiles.Add(new MediaFileItem { OriginalFileName = "Second.ass", Episode = 2, FileType = MediaFileType.Subtitle });
        window.ViewModel.SubtitleMatchingMode = true;
        window.RefreshLists();
        window.BeginInit();
        window.EndInit();
        window.Layout(new System.Drawing.Size(180, 50));
        var preview = Descendants(window).OfType<ListView>().Last();
        preview.SetFocus();

        var video = new ListViewRowEventArgs(0);
        var target = new ListViewRowEventArgs(1);
        var unmatched = new ListViewRowEventArgs(2);
        preview.OnRowRender(video);
        preview.OnRowRender(target);
        preview.OnRowRender(unmatched);

        Assert.Equal(preview.GetAttributeForRole(VisualRole.Focus).Background, video.RowAttribute!.Value.Background);
        Assert.Equal(video.RowAttribute.Value.Background, target.RowAttribute!.Value.Background);
        Assert.Equal(Color.BrightYellow, unmatched.RowAttribute!.Value.Foreground);
    }

    [Fact]
    public void SubtitlePreviewSyncsVerticalScrollingAndKeepsLongNamesHorizontallyScrollable()
    {
        using var window = new MainWindow();
        string name = new string('长', 100);
        for (int i = 0; i < 30; i++)
            window.ViewModel.MediaFiles.Add(new MediaFileItem { OriginalFileName = $"{name}{i}.ass", Episode = i + 1, FileType = MediaFileType.Subtitle });
        window.ViewModel.SubtitleMatchingMode = true;
        window.RefreshLists();
        var lists = Descendants(window).OfType<ListView>().ToArray();
        foreach (var list in lists) list.Frame = new System.Drawing.Rectangle(0, 0, 40, 6);

        lists[0].ScrollVertical(5);
        Assert.Equal(5, lists[1].Viewport.Y);
        for (int i = 0; i < 12; i++) lists[0].NewKeyDownEvent(Key.CursorRight);
        Assert.Equal(12, lists[0].Viewport.X);
        Assert.Equal(0, lists[1].Viewport.X);
        Assert.Contains($"{name}0.ass", lists[0].Source!.ToList().Cast<string>().First());

        window.RefreshLists();
        Assert.All(lists, list => Assert.Equal(5, list.Viewport.Y));
        Assert.Equal(12, lists[0].Viewport.X);
    }

    [Fact]
    public void NavigatingToTheBottomKeepsBothSubtitlePreviewLinesVisible()
    {
        using var window = new MainWindow();
        for (int i = 0; i < 5; i++)
            window.ViewModel.MediaFiles.Add(new MediaFileItem { OriginalFileName = $"Subtitle{i}.ass", FileType = MediaFileType.Subtitle });
        window.ViewModel.SubtitleMatchingMode = true;
        window.RefreshLists();
        var lists = Descendants(window).OfType<ListView>().ToArray();
        foreach (var list in lists) list.Frame = new System.Drawing.Rectangle(0, 0, 40, 5);

        lists[1].NewKeyDownEvent(Key.CursorDown);
        lists[1].NewKeyDownEvent(Key.CursorDown);

        Assert.All(lists, list => Assert.Equal(4, list.Value));
        Assert.All(lists, list => Assert.True(list.Viewport.Bottom > 5, "目标字幕行应与匹配视频行一起可见"));
    }

    [Theory]
    [InlineData(0, 7)]
    [InlineData(18, 0)]
    public void NavigatingAtABoundaryBringsTheSelectedSubtitleBackIntoView(int selectedRow, int scrollRow)
    {
        using var window = new MainWindow();
        for (int i = 0; i < 10; i++)
            window.ViewModel.MediaFiles.Add(new MediaFileItem { OriginalFileName = $"Subtitle{i}.ass", FileType = MediaFileType.Subtitle });
        window.ViewModel.SubtitleMatchingMode = true;
        window.RefreshLists();
        var lists = Descendants(window).OfType<ListView>().ToArray();
        foreach (var list in lists) list.Frame = new System.Drawing.Rectangle(0, 0, 40, 5);
        lists[1].Value = selectedRow;
        lists[1].Viewport = lists[1].Viewport with { Y = scrollRow };

        lists[1].NewKeyDownEvent(selectedRow == 0 ? Key.CursorUp : Key.CursorDown);

        Assert.All(lists, list => Assert.True(list.Viewport.Y <= selectedRow && list.Viewport.Bottom >= selectedRow + 2));
    }

    [Theory]
    [InlineData(true, 0, 4)]
    [InlineData(false, 14, 8)]
    public void PagingKeepsTheEntireSelectedSubtitleVisible(bool forward, int initialRow, int expectedFirstRow)
    {
        using var window = new MainWindow();
        for (int i = 0; i < 10; i++)
            window.ViewModel.MediaFiles.Add(new MediaFileItem { OriginalFileName = $"Subtitle{i}.ass", FileType = MediaFileType.Subtitle });
        window.ViewModel.SubtitleMatchingMode = true;
        window.RefreshLists();
        var lists = Descendants(window).OfType<ListView>().ToArray();
        foreach (var list in lists) list.Frame = new System.Drawing.Rectangle(0, 0, 40, 5);
        lists[1].Value = initialRow;

        lists[1].NewKeyDownEvent(forward ? Key.PageDown : Key.PageUp);

        Assert.All(lists, list => Assert.True(list.Viewport.Y <= expectedFirstRow && list.Viewport.Bottom >= expectedFirstRow + 2));
    }

    private static IEnumerable<View> Descendants(View view)
    {
        foreach (var subView in view.SubViews)
        {
            yield return subView;
            foreach (var descendant in Descendants(subView))
                yield return descendant;
        }
    }
}
