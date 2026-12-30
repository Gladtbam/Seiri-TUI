using SeiriTUI.Models;
using SeiriTUI.Services;
using SeiriTUI.ViewModels;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace SeiriTUI.Views;

/// <summary>主窗口：组合各面板，处理全局快捷键和执行流程。</summary>
public sealed class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly Func<TransferPlan, bool>? _confirm;
    private readonly View[] _editors;
    private readonly View _filesSection = new();
    private bool _quitRequested;

    static MainWindow() => Theme.ApplyGlyphs();

    /// <param name="confirm">执行前的确认方式；默认弹出对话框，测试中可替换</param>
    public MainWindow(MainViewModel viewModel, Func<TransferPlan, bool>? confirm = null)
    {
        _viewModel = viewModel;
        _confirm = confirm;
        BorderStyle = null;
        ShadowStyle = null;
        SetScheme(Theme.Main);

        var sourcePanel = new SourcePanel(viewModel) { Width = Dim.Fill() };
        var tagPanel = new TagPanel(viewModel) { Width = Dim.Fill() };
        var statusLine = Theme.PlainLabel();
        statusLine.X = 1;
        statusLine.Y = Pos.AnchorEnd(2);
        statusLine.Width = Dim.Fill(1);
        statusLine.Height = 1;
        var shortcuts = new StatusBar(
        [
            new Shortcut(Key.F1, "帮助", () => WhenActive(ShowHelp)),
            new Shortcut(Key.F5, "扫描", () => WhenActive(viewModel.Scan)),
            new Shortcut(Key.F6, "移动", () => WhenActive(() => Execute(TransferMode.Move))),
            new Shortcut(Key.F7, "复制", () => WhenActive(() => Execute(TransferMode.Copy))),
            new Shortcut(Key.F8, "硬链接", () => WhenActive(() => Execute(TransferMode.HardLink))),
            new Shortcut(Key.Q.WithCtrl, "退出", () => WhenActive(Quit))
        ]);
        foreach (var shortcut in shortcuts.SubViews.OfType<Shortcut>())
        {
            // 输入框获得焦点时快捷键也要有效。
            shortcut.BindKeyToApplication = true;
            shortcut.CanFocus = false;
        }

        BuildFilesSection();
        _filesSection.Y = Pos.Bottom(sourcePanel);
        _filesSection.Width = Dim.Fill();
        _filesSection.Height = Dim.Fill(tagPanel);
        tagPanel.Y = Pos.AnchorEnd() - 2;

        Add(sourcePanel, _filesSection, tagPanel, statusLine, shortcuts);
        _editors = [sourcePanel, tagPanel];

        viewModel.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(MainViewModel.Status):
                    ShowStatus();
                    break;
                case nameof(MainViewModel.IsTransferring):
                    // 执行期间修改参数会让列表与正在执行的计划不一致。
                    foreach (var editor in _editors) editor.Enabled = !viewModel.IsTransferring;
                    if (!viewModel.IsTransferring && _quitRequested) App?.RequestStop();
                    break;
            }
        };
        ShowStatus();

        void ShowStatus()
        {
            statusLine.Text = viewModel.Status.Text;
            statusLine.SetScheme(Theme.ForStatus(viewModel.Status.Level));
        }
    }

    private void BuildFilesSection()
    {
        Theme.AsSection(_filesSection, "");
        var table = new FileTableView(_viewModel) { Y = 1, Width = Dim.Fill(), Height = Dim.Fill() };
        var source = Theme.PlainLabel(scheme: Theme.Muted);
        source.X = 4;
        var preview = Theme.PlainLabel(scheme: Theme.Muted);
        preview.X = Pos.Func(_ => table.PreviewColumn);
        preview.Width = Dim.Fill();
        preview.Height = 1;
        _filesSection.Add(table, source, preview);

        _viewModel.FilesChanged += Update;
        Update();

        void Update()
        {
            var files = _viewModel.VisibleFiles;
            int conflicts = files.Count(file => file.Conflict is not null);
            _filesSection.Title = $"文件（{files.Count(file => file.IsChecked)}/{files.Count} 已勾选{(conflicts > 0 ? $"，{conflicts} 个冲突" : "")}）";
            bool subtitles = _viewModel.Mode == WorkMode.Subtitle;
            source.Text = subtitles ? "字幕文件" : "源文件";
            string season = files.Any(file => file.Preview.SeasonAssumed) ? "，视频按第 1 季" : "";
            preview.Text = subtitles ? $"匹配预览（已匹配 {files.Count(file => file.Preview.MatchedVideo is not null)}/{files.Count}{season}）" : "命名预览";
        }
    }

    protected override bool OnKeyDown(Key key)
    {
        // Terminal.Gui 默认按 Esc 退出程序，容易误触；这里只用来停止当前操作。
        if (key != Key.Esc) return base.OnKeyDown(key);
        _viewModel.Cancel();
        return true;
    }

    /// <summary>快捷键绑定在应用级别，对话框打开时也会触发，需要忽略。</summary>
    private void WhenActive(Action action)
    {
        if (App is null || ReferenceEquals(App.TopRunnableView, this)) action();
    }

    private void ShowHelp()
    {
        if (App is { } app) Dialogs.ShowHelp(app, _viewModel.ProbeToolName);
    }

    // 异常都已在 ViewModel 中按文件处理，因此可以不等待。
    private void Execute(TransferMode mode)
    {
        if (_viewModel.TryCreatePlan(mode) is not { } plan) return;
        // 没有需要处理的文件时直接给出跳过原因，不必确认。
        if (plan.Ready.Count == 0 || Confirm(plan)) _ = _viewModel.ExecuteAsync(plan);
    }

    private bool Confirm(TransferPlan plan) => _confirm?.Invoke(plan) ?? (App is { } app && Dialogs.Confirm(app, plan));

    /// <summary>处理文件时第一次按退出只停止后续文件，第二次才立即退出。</summary>
    private void Quit()
    {
        if (!_viewModel.IsTransferring || _quitRequested)
        {
            App?.RequestStop();
            return;
        }
        _quitRequested = true;
        _viewModel.Cancel();
        _viewModel.Status = new("当前文件处理完后退出；再按一次 Ctrl+Q 立即退出", StatusLevel.Warning);
    }
}
