using SeiriTUI.Models;
using SeiriTUI.Services;
using SeiriTUI.ViewModels;
using SeiriTUI.Views.Controls;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace SeiriTUI.Views;

/// <summary>
/// 参数表格：每列一个参数，三行分别是全局、此文件和自动识别的值，对应命名时的优先级；下方显示选中文件的完整名称。
/// </summary>
public sealed class TagPanel : View
{
    private const int LabelWidth = 8;
    private const int Gap = 1;
    private const int BlockHeight = 4;
    private const int InfoHeight = 3;

    private readonly MainViewModel _viewModel;
    private readonly List<Column> _columns = [];
    private readonly Label[] _rowLabels;
    private readonly Label _originalName = Theme.PlainLabel();
    private readonly Label _targetName = Theme.PlainLabel();
    private readonly Label _note = Theme.PlainLabel();
    private MediaFile? _shownFile;
    private bool _isUpdating;

    public TagPanel(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        Theme.AsSection(this, "参数（此文件 > 全局 > 识别到）");
        Height = Dim.Func(_ => 1 + TableHeight(SuperView?.Viewport.Width ?? 0) + InfoHeight);

        _rowLabels = [.. new[] { "全局", "此文件", "识别到", "全局", "此文件", "识别到" }.Select(Muted)];
        for (int i = 0; i < _rowLabels.Length; i++)
        {
            _rowLabels[i].X = 1;
            _rowLabels[i].Y = i / 3 * BlockHeight + i % 3 + 1;
        }
        Add(_rowLabels);
        foreach (var field in TagField.All) AddColumn(field);

        Label[] captions = [Muted("原名"), Muted("目标"), Muted("说明")];
        Label[] values = [_originalName, _targetName, _note];
        for (int i = 0; i < values.Length; i++)
        {
            int row = i;
            captions[i].X = 1;
            values[i].X = LabelWidth;
            values[i].Width = Dim.Fill();
            values[i].Height = 1;
            captions[i].Y = values[i].Y = Pos.Func(_ => TableHeight(Viewport.Width) + row);
        }
        Add(captions);
        Add(values);

        viewModel.FilesChanged += Refresh;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedFile)) Refresh();
            if (e.PropertyName == nameof(MainViewModel.Mode)) ApplyMode();
        };
        ApplyMode();
        Refresh();
    }

    private sealed record Column(TagField Field, View Global, View File, Label Detected, View[] Views);

    // ---------- 创建 ----------

    private void AddColumn(TagField field)
    {
        var header = Muted(field.Header);
        var detected = Muted("");
        var global = CreateEditor(field, GetGlobal(field), value => SetGlobal(field, value));
        var file = CreateEditor(field, null, value => SetFileOverride(field, value));
        if (field == TagField.Episode && global is InputField start) start.Title = "起始集";

        View[] views = [header, global, file, detected];
        for (int i = 0; i < views.Length; i++)
        {
            int row = i;
            views[i].X = Pos.Func(_ => PositionOf(field, Viewport.Width).X);
            views[i].Y = Pos.Func(_ => PositionOf(field, Viewport.Width).Block * BlockHeight + row);
            views[i].Width = Dim.Func(_ => WidthOf(field, Viewport.Width));
            views[i].Height = 1;
        }
        Add(views);
        _columns.Add(new Column(field, global, file, detected, views));
    }

    private View CreateEditor(TagField field, string? value, Action<string?> onChanged)
    {
        if (field.Options is not null)
        {
            var button = new ChoiceButton(field.Options) { Choice = value };
            button.ChoiceChanged += onChanged;
            return button;
        }
        var text = new InputField { Text = value ?? "" };
        text.TextChanged += (_, _) =>
        {
            if (!_isUpdating) onChanged(string.IsNullOrWhiteSpace(text.Text) ? null : text.Text.Trim());
        };
        return text;
    }

    private static Label Muted(string text) => Theme.PlainLabel(text, Theme.Muted);

    // ---------- 读写参数 ----------

    // 全局的"集"含义不同：它是起始集，后面的文件依次递增。
    private string? GetGlobal(TagField field)
        => field == TagField.Episode ? _viewModel.StartEpisode?.ToString() : field.Get(_viewModel.GlobalTags);

    private void SetGlobal(TagField field, string? value)
    {
        if (field == TagField.Episode) _viewModel.StartEpisode = TagField.ParseNumber(value);
        else _viewModel.GlobalTags = WithDefaultChannel(field, _viewModel.GlobalTags, field.Set(_viewModel.GlobalTags, value));
    }

    private void SetFileOverride(TagField field, string? value)
    {
        if (_viewModel.SelectedFile is not { } file) return;
        var overrides = field.Set(file.Overrides, value);
        // 已经从文件内容读到真实声道数时，不再用常见值猜测。
        if (file.Probed.AudioChannel is null) overrides = WithDefaultChannel(field, file.Overrides, overrides);
        _viewModel.SetOverrides(file, overrides);
    }

    /// <summary>选择音频编码时带出常见声道数，但不覆盖用户自己选的声道。</summary>
    private static MediaTags WithDefaultChannel(TagField field, MediaTags before, MediaTags after)
    {
        if (field != TagField.AudioCodec || before.AudioChannel != MainViewModel.DefaultChannelFor(before.AudioCodec)) return after;
        return after with { AudioChannel = MainViewModel.DefaultChannelFor(after.AudioCodec) };
    }

    // ---------- 布局 ----------

    private bool FitsOneBlock(int width)
        => LabelWidth + VisibleFields().Sum(field => field.Width + Gap) <= width || !VisibleFields().Any(field => field.IsTechnical);

    private int TableHeight(int width) => FitsOneBlock(width) ? BlockHeight : BlockHeight * 2;

    private IEnumerable<TagField> VisibleFields() => TagField.All.Where(field => field.IsVisibleIn(_viewModel.Mode));

    private (int X, int Block) PositionOf(TagField field, int width)
    {
        bool secondBlock = field.IsTechnical && !FitsOneBlock(width);
        int x = LabelWidth;
        foreach (var other in VisibleFields())
        {
            if (other == field) break;
            if (!secondBlock || other.IsTechnical) x += WidthOf(other, width) + Gap;
        }
        return (x, secondBlock ? 1 : 0);
    }

    /// <summary>名称列占用所在行的剩余空间，其余列宽度固定。</summary>
    private int WidthOf(TagField field, int width)
    {
        if (field != TagField.ShowName) return field.Width;
        bool oneBlock = FitsOneBlock(width);
        int others = VisibleFields().Where(other => other != field && (oneBlock || !other.IsTechnical)).Sum(other => other.Width + Gap);
        return Math.Max(field.Width, width - LabelWidth - others - Gap);
    }

    private void ApplyMode()
    {
        foreach (var column in _columns)
        {
            foreach (var view in column.Views) view.Visible = column.Field.IsVisibleIn(_viewModel.Mode);
            // 字幕按各自的集数匹配视频，不使用起始集。
            if (column.Field == TagField.Episode && _viewModel.Mode == WorkMode.Subtitle) column.Global.Visible = false;
        }
        SetNeedsLayout();
        SuperView?.SetNeedsLayout();
    }

    protected override void OnSubViewLayout(LayoutEventArgs args)
    {
        bool oneBlock = FitsOneBlock(Viewport.Width);
        for (int i = 3; i < _rowLabels.Length; i++) _rowLabels[i].Visible = !oneBlock;
        base.OnSubViewLayout(args);
    }

    // ---------- 刷新 ----------

    private void Refresh()
    {
        var file = _viewModel.SelectedFile;
        // 正在输入的文本可能尚不完整（如 "1-"），只在换了文件时才重新填入，否则会打断输入。
        bool refill = !ReferenceEquals(file, _shownFile);
        _shownFile = file;

        var detected = file is null ? MediaTags.Empty : NameBuilder.Detect(_viewModel.Files)[IndexOf(file)];
        if (_viewModel.Mode == WorkMode.Movie && file?.MovieTitle is { } title) detected = detected with { ShowName = title };

        _isUpdating = true;
        try
        {
            foreach (var column in _columns)
            {
                column.Detected.Text = column.Field.Get(detected) ?? "-";
                column.File.Enabled = file is not null;
                if (column.Global is ChoiceButton global) global.Choice = GetGlobal(column.Field);
                string? value = file is null ? null : column.Field.Get(file.Overrides);
                if (column.File is ChoiceButton choice) choice.Choice = value;
                else if (refill) column.File.Text = value ?? "";
            }
        }
        finally
        {
            _isUpdating = false;
        }

        _originalName.Text = file?.Archive is { } archive ? $"{archive.Location}/{file.Name}" : file?.Name ?? "";
        _targetName.Text = file?.Preview.RelativePath ?? "";
        var (note, level) = Describe(file);
        _note.Text = note;
        _note.SetScheme(Theme.ForStatus(level));
    }

    private int IndexOf(MediaFile file)
    {
        for (int i = 0; i < _viewModel.Files.Count; i++)
            if (ReferenceEquals(_viewModel.Files[i], file)) return i;
        return 0;
    }

    private (string Text, StatusLevel Level) Describe(MediaFile? file) => file switch
    {
        null => ("", StatusLevel.Info),
        { State: FileState.Failed } => ($"失败：{file.StateMessage}", StatusLevel.Error),
        { State: FileState.Skipped } => ($"已跳过：{file.StateMessage}", StatusLevel.Warning),
        { State: FileState.Done } => ("已完成", StatusLevel.Success),
        { Conflict: { } conflict } => ($"冲突：{conflict}", StatusLevel.Error),
        { IsInPlace: true } => ("已在目标位置，无需处理", StatusLevel.Info),
        { Preview.EpisodeAssumed: true } => ("没有识别到集数，暂按第 1 集命名，请确认", StatusLevel.Warning),
        { Preview.SeasonWithoutVideo: not null } => ("这里没有这一季（或特别篇）的视频，不解压。需要时在“此文件”填写参数", StatusLevel.Info),
        { Preview: { SeasonAssumed: true, MatchedVideo: { } unknown } } => ($"视频没写季，暂按第 1 季匹配；不对时在“全局”填写季。{unknown.Name}", StatusLevel.Info),
        _ when _viewModel.Mode == WorkMode.Subtitle => file.Preview.MatchedVideo is { } video
            ? ($"匹配视频 {video.Name}", StatusLevel.Info)
            : file.Preview.VideoAmbiguous
                ? ("无法判断属于哪一部动画，请在“此文件”的“名称”填写视频的片名", StatusLevel.Warning)
                : ("没有匹配到同一季、同一集的视频，按剧集格式命名", StatusLevel.Warning),
        _ => ("", StatusLevel.Info)
    };
}
