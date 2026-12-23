using SeiriTUI.Models;
using SeiriTUI.Services;
using SeiriTUI.ViewModels;
using SeiriTUI.Views.Controls;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace SeiriTUI.Views;

/// <summary>源目录、输出目录、工作模式和勾选操作。</summary>
public sealed class SourcePanel : View
{
    private const int LabelWidth = 8;
    private const int BaseHeight = 4;

    public SourcePanel(MainViewModel viewModel)
    {
        Theme.AsSection(this, "目录");
        // 字幕模式多一行，用来填写其他位置的压缩包。
        Height = Dim.Func(_ => viewModel.Mode == WorkMode.Subtitle ? BaseHeight + 1 : BaseHeight);

        var sourceField = new PathField { X = LabelWidth, Y = 0, Width = Dim.Fill(11) };
        sourceField.SetPath(viewModel.SourceDirectory);
        sourceField.TextChanged += (_, _) => viewModel.SourceDirectory = sourceField.Text;
        // 输入路径后直接回车即可扫描。
        sourceField.Accepted += (_, _) => viewModel.Scan();

        var scanButton = new Button { Text = "扫描", X = Pos.AnchorEnd(9), Y = 0, ShadowStyle = null };
        scanButton.Accepted += (_, _) => viewModel.Scan();

        var targetField = new PathField { X = LabelWidth, Y = 1, Width = Dim.Fill(11) };
        targetField.SetPath(viewModel.TargetRoot);
        targetField.TextChanged += (_, _) => viewModel.TargetRoot = targetField.Text;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SourceDirectory) && sourceField.Text != viewModel.SourceDirectory)
                sourceField.SetPath(viewModel.SourceDirectory);
            if (e.PropertyName == nameof(MainViewModel.TargetRoot) && targetField.Text != viewModel.TargetRoot)
                targetField.SetPath(viewModel.TargetRoot);
        };

        var archiveLabel = Caption("字幕包", 3);
        var archiveField = new PathField(SubtitleArchive.IsArchive) { X = LabelWidth, Y = 3, Width = Dim.Fill(11) };
        archiveField.Title = "可选：别处的 zip、7z、rar 或所在目录，源目录里的会自动读取";
        archiveField.TextChanged += (_, _) => viewModel.ArchivePath = archiveField.Text;
        archiveField.Accepted += (_, _) => viewModel.Scan();
        archiveLabel.Visible = archiveField.Visible = viewModel.Mode == WorkMode.Subtitle;

        var modeSelector = new OptionSelector
        {
            X = LabelWidth,
            Y = 2,
            Orientation = Orientation.Horizontal,
            Labels = ["剧集", "电影", "字幕"],
            Value = (int)viewModel.Mode
        };
        var seasonFolder = new CheckBox { Text = "Season 文件夹", X = Pos.Right(modeSelector) + 3, Y = 2 };
        modeSelector.ValueChanged += (_, _) =>
        {
            if (modeSelector.Value is { } mode) viewModel.Mode = (WorkMode)mode;
        };
        seasonFolder.ValueChanged += (_, _) => viewModel.UseSeasonFolder = seasonFolder.Value == CheckState.Checked;

        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainViewModel.Mode)) return;
            modeSelector.Value = (int)viewModel.Mode;
            seasonFolder.Visible = viewModel.Mode == WorkMode.Series;
            archiveLabel.Visible = archiveField.Visible = viewModel.Mode == WorkMode.Subtitle;
            SetNeedsLayout();
            SuperView?.SetNeedsLayout();
        };

        var checkAll = new Button { Text = "全选", X = Pos.AnchorEnd(29), Y = 2, ShadowStyle = null };
        var uncheckAll = new Button { Text = "全不选", X = Pos.Right(checkAll) + 1, Y = 2, ShadowStyle = null };
        var invert = new Button { Text = "反选", X = Pos.Right(uncheckAll) + 1, Y = 2, ShadowStyle = null };
        checkAll.Accepted += (_, _) => viewModel.CheckAll();
        uncheckAll.Accepted += (_, _) => viewModel.UncheckAll();
        invert.Accepted += (_, _) => viewModel.InvertChecked();

        Add(Caption("源目录", 0), sourceField, scanButton,
            Caption("输出到", 1), targetField,
            Caption("模式", 2), modeSelector, seasonFolder, checkAll, uncheckAll, invert,
            archiveLabel, archiveField);
    }

    private static Label Caption(string text, int row)
    {
        var label = Theme.PlainLabel(text, Theme.Muted);
        label.X = 1;
        label.Y = row;
        return label;
    }
}
