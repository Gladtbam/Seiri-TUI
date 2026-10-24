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
