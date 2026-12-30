using SeiriTUI.Models;
using SeiriTUI.ViewModels;
using SeiriTUI.Views.Controls;
using System.Drawing;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;
using Color = Terminal.Gui.Drawing.Color;

namespace SeiriTUI.Views;

/// <summary>
/// 源文件与命名预览的双栏列表。两栏画在同一个控件里，选择和滚动天然一致。
/// 字幕模式下每个文件占两行：匹配到的视频和目标字幕名。
/// </summary>
public sealed class FileTableView : View
{
    private const int CheckWidth = 4;
    private const int DividerWidth = 3;
    private const int HorizontalStep = 4;

    private readonly MainViewModel _viewModel;
    private int _horizontalOffset;

    public FileTableView(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        CanFocus = true;
        ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar;
        viewModel.FilesChanged += Refresh;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedFile)) SetNeedsDraw();
        };
        ViewportChanged += (_, _) => KeepInRange();
    }

    /// <summary>右栏相对于控件左边缘的起始列，供表头对齐。</summary>
    public int PreviewColumn => CheckWidth + NameWidth + DividerWidth;

    public int HorizontalOffset => _horizontalOffset;

    private int NameWidth => Math.Max(0, (Viewport.Width - CheckWidth - DividerWidth) / 2);
    private int PreviewWidth => Math.Max(0, Viewport.Width - PreviewColumn);
    private int RowsPerFile => _viewModel.Mode == WorkMode.Subtitle ? 2 : 1;

    private int SelectedIndex
    {
        get
        {
            for (int i = 0; i < _viewModel.VisibleFiles.Count; i++)
                if (ReferenceEquals(_viewModel.VisibleFiles[i], _viewModel.SelectedFile)) return i;
            return -1;
        }
    }

    // ---------- 导航 ----------

    protected override bool OnKeyDown(Key key)
    {
        int page = Math.Max(1, Viewport.Height / RowsPerFile);
        if (key == Key.CursorUp) return MoveBy(-1);
        if (key == Key.CursorDown) return MoveBy(1);
        if (key == Key.PageUp) return MoveBy(-page);
        if (key == Key.PageDown) return MoveBy(page);
        if (key == Key.Home) return MoveBy(-_viewModel.VisibleFiles.Count);
        if (key == Key.End) return MoveBy(_viewModel.VisibleFiles.Count);
        if (key == Key.CursorLeft) return ScrollHorizontally(-HorizontalStep);
        if (key == Key.CursorRight) return ScrollHorizontally(HorizontalStep);
        if (key == Key.Space) return Toggle(_viewModel.SelectedFile);
        if (key == Key.A.WithCtrl)
        {
            _viewModel.CheckAll();
            return true;
        }
        if (key == Key.U.WithCtrl)
        {
            _viewModel.UncheckAll();
            return true;
        }
        return base.OnKeyDown(key);
    }

    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (mouse.Flags.HasFlag(MouseFlags.WheeledDown)) return ScrollBy(RowsPerFile);
        if (mouse.Flags.HasFlag(MouseFlags.WheeledUp)) return ScrollBy(-RowsPerFile);
        if (mouse.Flags.HasFlag(MouseFlags.WheeledRight)) return ScrollHorizontally(HorizontalStep);
        if (mouse.Flags.HasFlag(MouseFlags.WheeledLeft)) return ScrollHorizontally(-HorizontalStep);
        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) || mouse.Position is not { } position)
            return base.OnMouseEvent(mouse);

        SetFocus();
        int index = (Viewport.Y + position.Y) / RowsPerFile;
        if (index >= _viewModel.VisibleFiles.Count) return true;
        var file = _viewModel.VisibleFiles[index];
        _viewModel.SelectedFile = file;
        if (position.X < CheckWidth - 1) Toggle(file);
        return true;
    }

    private bool MoveBy(int count)
    {
        if (_viewModel.VisibleFiles.Count == 0) return true;
        int index = Math.Clamp(SelectedIndex + count, 0, _viewModel.VisibleFiles.Count - 1);
        _viewModel.SelectedFile = _viewModel.VisibleFiles[index];
        EnsureVisible(index);
        return true;
    }

    private bool Toggle(MediaFile? file)
    {
        if (file is not null) _viewModel.SetChecked(file, !file.IsChecked);
        return true;
    }

    private bool ScrollBy(int rows)
    {
        SetTop(Viewport.Y + rows);
        return true;
    }

    private bool ScrollHorizontally(int columns)
    {
        // 至少保留一部分内容可见，否则会滚动到一片空白。
        int longest = _viewModel.VisibleFiles.Count == 0 ? 0 : _viewModel.VisibleFiles
            .Max(file => PreviewLines(file).Select(line => line.Text).Append(file.Name).Append(OriginOf(file))
                .Max(text => Terminal.Gui.Text.StringExtensions.GetColumns(text)));
        int limit = Math.Max(0, longest - Math.Min(NameWidth, PreviewWidth));
        _horizontalOffset = Math.Clamp(_horizontalOffset + columns, 0, limit);
        SetNeedsDraw();
        return true;
    }

    private void EnsureVisible(int index)
    {
        int first = index * RowsPerFile, last = first + RowsPerFile;
        if (first < Viewport.Y) SetTop(first);
        else if (last > Viewport.Y + Viewport.Height) SetTop(last - Viewport.Height);
    }

    private void SetTop(int row)
    {
        int limit = Math.Max(0, _viewModel.VisibleFiles.Count * RowsPerFile - Viewport.Height);
        int top = Math.Clamp(row, 0, limit);
        if (top != Viewport.Y) Viewport = Viewport with { Y = top };
        SetNeedsDraw();
    }

    private void KeepInRange()
    {
        int limit = Math.Max(0, _viewModel.VisibleFiles.Count * RowsPerFile - Viewport.Height);
        if (Viewport.Y > limit) SetTop(limit);
    }

    private int _rowsPerFile = 1;

    private void Refresh()
    {
        bool layoutChanged = _rowsPerFile != RowsPerFile;
        _rowsPerFile = RowsPerFile;
        SetContentSize(new Size(Math.Max(1, Viewport.Width), Math.Max(1, _viewModel.VisibleFiles.Count * RowsPerFile)));
        KeepInRange();
        // 切换模式后每个文件的行数不同，原来的滚动位置没有意义。
        if (layoutChanged && SelectedIndex >= 0) EnsureVisible(SelectedIndex);
        SetNeedsDraw();
    }

    // ---------- 绘制 ----------

    protected override bool OnDrawingContent(DrawContext? context)
    {
        for (int y = 0; y < Viewport.Height; y++) DrawRow(y, Viewport.Y + y);
        if (_viewModel.VisibleFiles.Count == 0) DrawPlaceholder();
        return true;
    }

    private void DrawRow(int y, int row)
    {
        int index = row / RowsPerFile, line = row % RowsPerFile;
        if (index >= _viewModel.VisibleFiles.Count)
        {
            SetAttribute(GetAttributeForRole(VisualRole.Normal));
            AddStr(0, y, new string(' ', Viewport.Width));
            return;
        }

        var file = _viewModel.VisibleFiles[index];
        bool selected = ReferenceEquals(file, _viewModel.SelectedFile);
        var normal = GetAttributeForRole(!selected ? VisualRole.Normal : HasFocus ? VisualRole.Focus : VisualRole.Active);
        var dimmed = selected ? normal : new Attribute(Color.DarkGray, normal.Background);
        var baseAttribute = file.IsChecked ? normal : dimmed;

        SetAttribute(baseAttribute);
        AddStr(0, y, line > 0 ? new string(' ', CheckWidth) : file.IsChecked ? "[x] " : "[ ] ");
        if (line > 0) SetAttribute(dimmed);
        AddStr(CheckWidth, y, TextColumns.Slice(line > 0 ? OriginOf(file) : file.Name, _horizontalOffset, NameWidth));
        SetAttribute(dimmed);
        AddStr(CheckWidth + NameWidth, y, " | ");

        var (text, color) = PreviewLines(file)[line];
        // 选中行的背景较亮，保持统一的前景色才能看清；状态仍由文字前缀表明。
        SetAttribute(selected || !file.IsChecked || color is null ? baseAttribute : new Attribute(color.Value, normal.Background));
        AddStr(PreviewColumn, y, TextColumns.Slice(text, _horizontalOffset, PreviewWidth));
    }

    /// <summary>左栏第二行：字幕所在的压缩包和文件夹。不同文件夹里的字幕经常同名，靠它区分。</summary>
    private static string OriginOf(MediaFile file) => file.Archive is { } archive ? $"压缩包 {archive.Location}" : "";

    /// <summary>右栏内容。状态同时用文字和颜色表示，不依赖颜色也能分辨。</summary>
    private (string Text, Color? Color)[] PreviewLines(MediaFile file)
    {
        (string Prefix, Color? Color) state = file switch
        {
            { State: FileState.Failed } => ("[失败] ", Color.BrightRed),
            { State: FileState.Done } => ("[完成] ", Color.BrightGreen),
            { State: FileState.Skipped } => ("[跳过] ", Color.BrightYellow),
            { Conflict: not null } => ("[冲突] ", Color.BrightRed),
            { Preview.SeasonWithoutVideo: not null } => ("[不解压] ", Color.DarkGray),
            { IsInPlace: true } => ("[无需改名] ", Color.DarkGray),
            { Preview.EpisodeAssumed: true } => ("[集数?] ", Color.BrightYellow),
            _ => ("", null)
        };
        if (_viewModel.Mode != WorkMode.Subtitle) return [($"{state.Prefix}{file.Preview.RelativePath}", state.Color)];

        if (file.Preview.SeasonWithoutVideo is { } season)
            return [($"视频 没有{(season == 0 ? "特别篇" : $"第 {season} 季")}的视频", Color.DarkGray), ($"字幕 {state.Prefix}{file.Preview.FileName}", state.Color)];
        return file.Preview.MatchedVideo is { } video
            ? [($"视频 {video.Name}", Color.Gray), ($"字幕 {state.Prefix}{file.Preview.FileName}", state.Color)]
            : [(file.Preview.VideoAmbiguous ? "视频 未匹配，同一集有几部动画，请填写名称" : "视频 未匹配，请检查季和集", Color.BrightYellow), ($"字幕 {state.Prefix}{file.Preview.FileName}", state.Color ?? Color.BrightYellow)];
    }

    private void DrawPlaceholder()
    {
        SetAttribute(new Attribute(Color.Gray, Color.Black));
        string text = _viewModel.Files.Count == 0 ? "没有文件。填写源目录后按 F5 扫描。" : "目录和压缩包中没有字幕文件。";
        AddStr(1, 0, TextColumns.Slice(text, 0, Math.Max(0, Viewport.Width - 1)));
    }
}
