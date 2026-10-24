using SeiriTUI.Models;
using SeiriTUI.ViewModels;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Terminal.Gui.Configuration;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace SeiriTUI.Views;

public class MainWindow : Window
{
    static MainWindow()
    {
        // Button 在构造时缓存字形，需先设置控制台字体普遍支持的 ASCII 标记。
        GlyphSettings.Current = GlyphSettings.Current with
        {
            LeftBracket = new Rune('['),
            RightBracket = new Rune(']'),
            LeftDefaultIndicator = new Rune('<'),
            RightDefaultIndicator = new Rune('>'),
            CheckStateChecked = new Rune('x'),
            CheckStateUnChecked = new Rune('-'),
            CheckStateNone = new Rune('?')
        };
    }

    public readonly MainViewModel ViewModel;

    private MediaListView _leftListView;
    private MediaListView _rightListView;
    private Label _emptyPreviewLabel;
    private bool _isSyncing; // 滚动同步护卫标志，防止循环触发
    private bool _isUpdatingDetails;
    private bool _isRefreshing;

    // Detail fields - required
    private TextField _detailSeasonField;
    private TextField _detailEpisodeField;
    private TextField _detailLanguageField;
    private Button _detailResolutionBtn;
    private Button _detailQualityBtn;

    // Detail fields - optional (可选项参数区)
    private Button _detailVideoCodecBtn;
    private Button _detailBitDepthBtn;
    private Button _detailAudioCodecBtn;
    private Button _detailAudioChannelBtn;
    private TextField _detailReleaseGroupField;

    // Detail fields - Readonly labels for name preview
    private Label _detailOriginalNameLabel;
    private Label _detailTargetNameLabel;
    private Label _detailMatchedVideoLabel;

    // Frame references for dynamic title updates
    private FrameView _leftFrame;
    private FrameView _rightFrame;

    // Status area
    private Label _statusMsgLabel;

    private readonly List<string> _resolutions = new() { "(无)", "2160p", "1080p", "720p", "480p" };
    private readonly List<string> _qualities = new() { "(无)", "WEBDL", "WEBRip", "BD", "BDRip", "HDTV", "DVD" };
    private readonly List<string> _videoCodecs = new() { "(无)", "x264", "x265", "AV1" };
    private readonly List<string> _bitDepths = new() { "(无)", "8bit", "10bit" };
    private readonly List<string> _audioCodecs = new() { "(无)", "AAC", "FLAC", "AC-3", "E-AC-3", "TrueHD", "DTS", "OPUS", "MP3" };
    private readonly List<string> _audioChannels = new() { "(无)", "2.0", "2.1", "5.1", "7.1" };

    public MainWindow()
    {
        Title = "SeiriTUI · Modern Edition";
        ShadowStyle = null;
        var fileOpsService = new Services.FileOperationService();
        ViewModel = new MainViewModel(fileOpsService);

        // 自定义现代化暗黑主题色 (类 VSCode/JetBrains 纯黑背景)
        SetScheme(new Scheme()
        {
            Normal = new Terminal.Gui.Drawing.Attribute(Color.White, Color.Black),
            Focus = new Terminal.Gui.Drawing.Attribute(Color.White, Color.DarkGray),
            Editable = new Terminal.Gui.Drawing.Attribute(Color.White, Color.DarkGray),
            HotNormal = new Terminal.Gui.Drawing.Attribute(Color.BrightCyan, Color.Black),
            HotFocus = new Terminal.Gui.Drawing.Attribute(Color.BrightCyan, Color.DarkGray)
        });

        BuildUi();

        // 提取系统被打包时写入的版本号 (Github Actions 中通过 -p:Version=x.y.z 注入)
        string ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "dev";
        if (ver.EndsWith(".0"))
        {
            var parts = ver.Split('.');
            if (parts.Length > 2) ver = $"{parts[0]}.{parts[1]}.{parts[2]}";
        }

        var btnAbout = new Button
        {
            Text = "关于",
            ShadowStyle = null,
            X = Pos.AnchorEnd(10),
            Y = 0
        };
        btnAbout.SetScheme(new Scheme() { Normal = new Terminal.Gui.Drawing.Attribute(Color.Gray, Color.Black) });

        btnAbout.Accepted += (_, _) =>
        {
            string aboutText =
$@"Seiri-TUI · 现代化终端刮削辅助工具

当前版本: v{ver}

开发者: Gladtbam
开源仓库: https://github.com/Gladtbam/Seiri-TUI";

            MessageBox.Query(App!, "关于 (About)", aboutText, "确定");
        };

        Add(btnAbout);
        UpdateFrameTitles();
    }

    // 字幕模式每个文件占两行；保留 ListView 的搜索、翻页、鼠标及横向滚动行为。
    private sealed class MediaListView : ListView
    {
        public int RowsPerItem { get; set; } = 1;
        public Func<int, bool>? IsWarningRow { get; set; }

        public MediaListView()
        {
            AddCommand(Command.Down, () => MoveFile(true));
            AddCommand(Command.Up, () => MoveFile(false));
            AddCommand(Command.DownExtend, () => MoveFile(true, true));
            AddCommand(Command.UpExtend, () => MoveFile(false, true));
            AddCommand(Command.PageDown, () => MovePage(true));
            AddCommand(Command.PageUp, () => MovePage(false));
            AddCommand(Command.PageDownExtend, () => MovePage(true, true));
            AddCommand(Command.PageUpExtend, () => MovePage(false, true));
            KeyBindings.Remove(Key.CursorLeft);
            KeyBindings.Remove(Key.CursorRight);
            KeyBindings.Add(Key.CursorLeft, Command.ScrollLeft);
            KeyBindings.Add(Key.CursorRight, Command.ScrollRight);
            ValueChanged += (_, _) => EnsureFileVisible();
        }

        private bool MoveFile(bool forward, bool extend = false)
        {
            if (RowsPerItem == 1) return forward ? MoveDown(extend) : MoveUp(extend);
            if (Source is not { Count: > 0 }) return false;
            if (Value is int row && (forward ? row / RowsPerItem == (Source.Count - 1) / RowsPerItem : row / RowsPerItem == 0))
            {
                EnsureFileVisible();
                return false;
            }

            bool moved = false;
            for (int i = 0; i < RowsPerItem; i++)
                moved |= forward ? MoveDown(extend) : MoveUp(extend);
            return moved;
        }

        private bool MovePage(bool forward, bool extend = false)
        {
            bool moved = forward ? MovePageDown(extend) : MovePageUp(extend);
            EnsureFileVisible();
            return moved;
        }

        private void EnsureFileVisible()
        {
            if (RowsPerItem == 1 || Value is not int row || Viewport.Height < RowsPerItem) return;
            int firstRow = row / RowsPerItem * RowsPerItem;
            int top = Viewport.Y;
            if (firstRow < top) top = firstRow;
            else if (firstRow + RowsPerItem > Viewport.Bottom) top = firstRow + RowsPerItem - Viewport.Height;
            if (top != Viewport.Y) Viewport = Viewport with { Y = top };
        }

        public override void OnRowRender(ListViewRowEventArgs args)
        {
            base.OnRowRender(args);
            if (RowsPerItem == 1) return;
            bool selected = Value is int row && row / RowsPerItem == args.Row / RowsPerItem;
            var attribute = GetAttributeForRole(selected ? HasFocus ? VisualRole.Focus : VisualRole.Active : VisualRole.Normal);
            if (IsWarningRow?.Invoke(args.Row) == true)
                attribute = attribute with { Foreground = Color.BrightYellow };
            args.RowAttribute = attribute;
        }
    }

    // 所有勾选命令都经 IListDataSource.SetMark，直接绑定显示项，避免筛选后索引错位。
    private sealed class MediaListSource : ListWrapper<string>, IListDataSource
    {
        private readonly IReadOnlyList<MediaFileItem> _items;
        private readonly int _rowsPerItem;

        public MediaListSource(ObservableCollection<string> source, IReadOnlyList<MediaFileItem> items, int rowsPerItem) : base(source)
        {
            _items = items;
            _rowsPerItem = rowsPerItem;
        }

        void IListDataSource.SetMark(int index, bool value)
        {
            if (index < 0 || index >= Count) return;
            int item = index / _rowsPerItem;
            for (int row = 0; row < _rowsPerItem; row++)
                base.SetMark(item * _rowsPerItem + row, value);
            _items[item].IsSelected = value;
        }

        bool IListDataSource.RenderMark(ListView list, int item, int row, bool isMarked, bool markMultiple)
        {
            if (item % _rowsPerItem == 0) return false;
            list.Move(0, row);
            list.AddStr("  ");
            return true;
        }
    }

    private class CycleButton : Button
    {
        public Action? CycleNext { get; set; }
        public Action? CyclePrev { get; set; }

        public CycleButton(string text) { Text = text; ShadowStyle = null; }

        protected override bool OnMouseEvent(Mouse me)
        {
            if (me.Flags.HasFlag(MouseFlags.WheeledDown))
            {
                CycleNext?.Invoke();
                return true;
            }
            if (me.Flags.HasFlag(MouseFlags.WheeledUp))
            {
                CyclePrev?.Invoke();
                return true;
            }
            return base.OnMouseEvent(me);
        }
    }

    private Button CreateCycleButton(List<string> options, string currentValue, Action<string> onValueChanged)
    {
        string text = string.IsNullOrEmpty(currentValue) ? "(无)" : currentValue;
        if (!options.Contains(text)) text = "(无)";
        
        var btn = new CycleButton(text);
        
        btn.CycleNext = () =>
        {
            var current = btn.Text.ToString();
            int idx = options.IndexOf(current ?? "");
            idx = (idx + 1) % options.Count;
            btn.Text = options[idx];
            onValueChanged(options[idx] == "(无)" ? "" : options[idx]);
        };

        btn.CyclePrev = () =>
        {
            var current = btn.Text.ToString();
            int idx = options.IndexOf(current ?? "");
            idx = (idx - 1 + options.Count) % options.Count;
            btn.Text = options[idx];
            onValueChanged(options[idx] == "(无)" ? "" : options[idx]);
        };

        btn.Accepted += (_, _) => btn.CycleNext?.Invoke();
        
        return btn;
    }

    [MemberNotNull(nameof(_leftListView), nameof(_rightListView), nameof(_detailSeasonField),
        nameof(_detailEpisodeField), nameof(_detailLanguageField), nameof(_detailResolutionBtn),
        nameof(_detailQualityBtn), nameof(_detailVideoCodecBtn), nameof(_detailBitDepthBtn),
        nameof(_detailAudioCodecBtn), nameof(_detailAudioChannelBtn), nameof(_detailReleaseGroupField),
        nameof(_detailOriginalNameLabel), nameof(_detailTargetNameLabel), nameof(_detailMatchedVideoLabel),
        nameof(_leftFrame), nameof(_rightFrame), nameof(_statusMsgLabel), nameof(_emptyPreviewLabel))]
    private void BuildUi()
    {
        Action? updateVisibility = null;

        // ======================= 顶部全局控制区 =======================
        var topFrame = new FrameView
        {
            Title = "全局设置",
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = 10,
            BorderStyle = LineStyle.Rounded
        };

        var lblShowName = new Label { Text = "名称 (Show):", X = 1, Y = 0 };
        var txtShowName = new TextField { Text = ViewModel.GlobalShowName, X = 16, Y = 0, Width = 28 };
        txtShowName.TextChanged += (_, _) =>
        {
            ViewModel.GlobalShowName = txtShowName.Text.ToString() ?? "";
            RefreshLists();
        };

        var lblSeason = new Label { Text = "季:", X = 47, Y = 0 };
        var txtSeason = new TextField { Text = ViewModel.GlobalSeason.ToString(), X = 56, Y = 0, Width = 5 };
        txtSeason.TextChanged += (_, _) =>
        {
            if (int.TryParse(txtSeason.Text.ToString(), out int s)) ViewModel.GlobalSeason = s;
            RefreshLists();
        };

        var lblStartEp = new Label { Text = "起始集数:", X = 65, Y = 0 };
        var txtStartEp = new TextField { Text = "", X = 76, Y = 0, Width = 5 };
        txtStartEp.TextChanged += (_, _) =>
        {
            if (int.TryParse(txtStartEp.Text.ToString(), out int ep)) ViewModel.StartEpisode = ep; else ViewModel.StartEpisode = null;
            RefreshLists();
        };

        // ========= 新增的全局分辨率与质量 =========
        var lblGlobalRes = new Label { Text = "全局分辨率:", X = 1, Y = 1 };
        var btnGlobalRes = CreateCycleButton(_resolutions, ViewModel.GlobalResolution, val => { ViewModel.GlobalResolution = val; RefreshLists(); });
        btnGlobalRes.X = Pos.Right(lblGlobalRes) + 1; btnGlobalRes.Y = 1;

        var lblGlobalQa = new Label { Text = "全局质量:", X = Pos.Right(btnGlobalRes) + 2, Y = 1 };
        var btnGlobalQa = CreateCycleButton(_qualities, ViewModel.GlobalQuality, val => { ViewModel.GlobalQuality = val; RefreshLists(); });
        btnGlobalQa.X = Pos.Right(lblGlobalQa) + 1; btnGlobalQa.Y = 1;

        var lblGlobalLang = new Label { Text = "默认字幕语言:", X = Pos.Right(btnGlobalQa) + 2, Y = 1 };
        var txtGlobalLang = new TextField { Text = ViewModel.DefaultSubtitleLanguage, X = Pos.Right(lblGlobalLang) + 1, Y = 1, Width = 8 };
        txtGlobalLang.TextChanged += (_, _) =>
        {
            ViewModel.DefaultSubtitleLanguage = txtGlobalLang.Text.ToString() ?? "";
            RefreshLists();
        };
        // ===========================================

        // ========= 新增的全局补充参数 (Y=2) =========
        var lblGlobalVC = new Label { Text = "视频编码:", X = 1, Y = 2 };
        var btnGlobalVC = CreateCycleButton(_videoCodecs, ViewModel.GlobalVideoCodec, val => { ViewModel.GlobalVideoCodec = val; RefreshLists(); });
        btnGlobalVC.X = Pos.Right(lblGlobalVC) + 1; btnGlobalVC.Y = 2;

        var lblGlobalBD = new Label { Text = "色深:", X = Pos.Right(btnGlobalVC) + 2, Y = 2 };
        var btnGlobalBD = CreateCycleButton(_bitDepths, ViewModel.GlobalBitDepth, val => { ViewModel.GlobalBitDepth = val; RefreshLists(); });
        btnGlobalBD.X = Pos.Right(lblGlobalBD) + 1; btnGlobalBD.Y = 2;

        var lblGlobalAC = new Label { Text = "音频编码:", X = Pos.Right(btnGlobalBD) + 2, Y = 2 };
        
        // 我们需要先声明 btnGlobalACh，以便在 AC 发生变化时能更新它
        Button btnGlobalACh = null!;
        var btnGlobalAC = CreateCycleButton(_audioCodecs, ViewModel.GlobalAudioCodec, val => 
        { 
            ViewModel.GlobalAudioCodec = val;
            string? autoChannel = MainViewModel.GetDefaultChannelForCodec(val);
            if (autoChannel != null)
            {
                btnGlobalACh.Text = autoChannel;
                ViewModel.GlobalAudioChannel = autoChannel;
            }
            RefreshLists(); 
        });
        btnGlobalAC.X = Pos.Right(lblGlobalAC) + 1; btnGlobalAC.Y = 2;

        var lblGlobalACh = new Label { Text = "声道:", X = Pos.Right(btnGlobalAC) + 2, Y = 2 };
        btnGlobalACh = CreateCycleButton(_audioChannels, ViewModel.GlobalAudioChannel, val => { ViewModel.GlobalAudioChannel = val; RefreshLists(); });
        btnGlobalACh.X = Pos.Right(lblGlobalACh) + 1; btnGlobalACh.Y = 2;

        var lblGlobalRG = new Label { Text = "全局发布组:", X = Pos.Right(btnGlobalACh) + 2, Y = 2 };
        var txtGlobalRG = new TextField { Text = ViewModel.GlobalReleaseGroup, X = Pos.Right(lblGlobalRG) + 1, Y = 2, Width = 15 };
        txtGlobalRG.TextChanged += (_, _) => { ViewModel.GlobalReleaseGroup = txtGlobalRG.Text.ToString() ?? ""; RefreshLists(); };
        // ===========================================

        var lblSourcePath = new Label { Text = "扫描源目录:", X = 1, Y = 4 };
        var txtSourcePath = new TextField { Text = Directory.GetCurrentDirectory(), X = 16, Y = 4, Width = 45 };
        SetupPathAutocomplete(txtSourcePath);

        var lblTargetPath = new Label { Text = "输出根路径:", X = 1, Y = 5 };
        var txtTargetPath = new TextField { Text = Directory.GetCurrentDirectory(), X = 16, Y = 5, Width = 45 };
        SetupPathAutocomplete(txtTargetPath);

        var btnScan = new Button { ShadowStyle = null, Text = "执行扫描", X = 65, Y = 4 };
        btnScan.Accepted += (_, _) =>
        {
            string sourcePath = txtSourcePath.Text.ToString() ?? "";
            ViewModel.LoadMediaFilesFromDirectory(sourcePath);
            ViewModel.TargetRootPath = sourcePath; // 自动将目标目录设为源目录
            txtTargetPath.Text = sourcePath;       // 同步更新 UI 输入框
            txtTargetPath.InsertionPoint = 0;
            RefreshLists();
        };

        txtTargetPath.TextChanged += (_, _) =>
        {
            ViewModel.TargetRootPath = txtTargetPath.Text.ToString() ?? "";
            RefreshLists();
        };

        var cbAutoSeason = new CheckBox { Text = "自动创建 Season 文件夹", Value = ViewModel.AutoCreateSeasonFolder ? CheckState.Checked : CheckState.UnChecked, X = 65, Y = 5 };
        cbAutoSeason.ValueChanged += (_, _) =>
        {
            ViewModel.AutoCreateSeasonFolder = (cbAutoSeason.Value == CheckState.Checked);
            RefreshLists();
        };

        var cbSelectionMode = new CheckBox { Text = "启用部分勾选模式", Value = ViewModel.SelectionModeEnabled ? CheckState.Checked : CheckState.UnChecked, X = 95, Y = 5 };

        // 工作模式切换
        var lblWorkMode = new Label { Text = "工作模式:", X = 95, Y = 4 };
        var btnWorkMode = CreateCycleButton(new List<string> { "常规", "电影", "字幕" }, "常规", val =>
        {
            ViewModel.MovieMode = val == "电影";
            ViewModel.SubtitleMatchingMode = val == "字幕";
            UpdateFrameTitles();
            RefreshLists();
            updateVisibility?.Invoke();
        });
        btnWorkMode.X = Pos.Right(lblWorkMode) + 1; btnWorkMode.Y = 4;

        var btnSelectAll = new Button { ShadowStyle = null, Text = "全选", X = 65, Y = 6, Visible = false };
        var btnDeselectAll = new Button { ShadowStyle = null, Text = "全不选", X = 77, Y = 6, Visible = false };
        var btnInvertSel = new Button { ShadowStyle = null, Text = "反选", X = 91, Y = 6, Visible = false };

        btnSelectAll.Accepted += (_, _) => { ViewModel.SelectAll(); RefreshLists(); };
        btnDeselectAll.Accepted += (_, _) => { ViewModel.DeselectAll(); RefreshLists(); };
        btnInvertSel.Accepted += (_, _) => { ViewModel.InvertSelection(); RefreshLists(); };

        cbSelectionMode.ValueChanged += (_, _) =>
        {
            ViewModel.SelectionModeEnabled = (cbSelectionMode.Value == CheckState.Checked);
            _leftListView!.ShowMarks = cbSelectionMode.Value == CheckState.Checked;
            _leftListView.MarkMultiple = _leftListView.ShowMarks;
            btnSelectAll.Visible = (cbSelectionMode.Value == CheckState.Checked);
            btnDeselectAll.Visible = (cbSelectionMode.Value == CheckState.Checked);
            btnInvertSel.Visible = (cbSelectionMode.Value == CheckState.Checked);
            RefreshLists();
        };

        // 执行操作面板
        var btnPanel = new View() { CanFocus = true, X = 1, Y = 7, Width = Dim.Fill(), Height = 1 };
        var btnMove = new Button { ShadowStyle = null, Text = "重命名(移动)", X = 0, Y = 0 };
        var btnCopy = new Button { ShadowStyle = null, Text = "拷贝", X = 20, Y = 0 };
        var btnLink = new Button { ShadowStyle = null, Text = "硬链接", X = 32, Y = 0 };
        var btnExit = new Button { ShadowStyle = null, Text = "退出", X = 48, Y = 0 };
        btnExit.Accepted += (_, _) => App?.RequestStop();

        // 绑定实际的 IO 处理命令与刷新操作
        btnMove.Accepted += async (_, _) =>
        {
            await ViewModel.ProcessMoveCommand.ExecuteAsync(null);
            InvokeOnUiThread(() => { RefreshLists(); });
        };
        btnCopy.Accepted += async (_, _) =>
        {
            await ViewModel.ProcessCopyCommand.ExecuteAsync(null);
            InvokeOnUiThread(() => { RefreshLists(); });
        };
        btnLink.Accepted += async (_, _) =>
        {
            await ViewModel.ProcessHardLinkCommand.ExecuteAsync(null);
            InvokeOnUiThread(() => { RefreshLists(); });
        };

        btnPanel.Add(btnMove, btnCopy, btnLink, btnExit);

        topFrame.Add(lblShowName, txtShowName, lblSeason, txtSeason, lblStartEp, txtStartEp);
        topFrame.Add(lblGlobalRes, btnGlobalRes, lblGlobalQa, btnGlobalQa, lblGlobalLang, txtGlobalLang);
        topFrame.Add(lblGlobalVC, btnGlobalVC, lblGlobalBD, btnGlobalBD, lblGlobalAC, btnGlobalAC, lblGlobalACh, btnGlobalACh, lblGlobalRG, txtGlobalRG);
        topFrame.Add(lblSourcePath, txtSourcePath, btnScan);
        topFrame.Add(lblTargetPath, txtTargetPath, cbAutoSeason, cbSelectionMode, lblWorkMode, btnWorkMode, btnSelectAll, btnDeselectAll, btnInvertSel, btnPanel);


        // ======================= 中部对比列表 =======================
        var listContainer = new View() { CanFocus = true, X = 0, Y = Pos.Bottom(topFrame), Width = Dim.Fill(), Height = Dim.Fill(12) };

        _leftFrame = new FrameView
        {
            Title = "源文件 (0)",
            X = 0,
            Y = 0,
            Width = Dim.Percent(50),
            Height = Dim.Fill(),
            BorderStyle = LineStyle.Rounded
        };
        _leftListView = new MediaListView() { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), ShowMarks = false };
        _leftFrame.Add(_leftListView);

        _rightFrame = new FrameView
        {
            Title = "命名预览 (0)",
            X = Pos.Right(_leftFrame),
            Y = 0,
            Width = Dim.Percent(50),
            Height = Dim.Fill(),
            BorderStyle = LineStyle.Rounded
        };
        _rightListView = new MediaListView() { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), ShowMarks = false };
        _emptyPreviewLabel = new Label
        {
            Text = "暂无字幕文件\n扫描目录后在此查看匹配结果",
            X = 1, Y = 1, Width = Dim.Fill(1), Height = 2, Visible = false
        };
        _rightFrame.Add(_rightListView, _emptyPreviewLabel);

        listContainer.Add(_leftFrame, _rightFrame);

        // v2 的 ValueChanged 使用可空索引，ViewportChanged 直接通知滚动位置变化。
        _leftListView.ValueChanged += (_, e) => SelectItem(e.NewValue);
        _rightListView.ValueChanged += (_, e) => SelectItem(e.NewValue);
        _leftListView.ViewportChanged += (_, _) => SyncScroll(_leftListView, _rightListView);
        _rightListView.ViewportChanged += (_, _) => SyncScroll(_rightListView, _leftListView);

        // ======================= 底部单体参数修改区 (中下部参数区) =======================
        var detailFrame = new FrameView
        {
            Title = "文件参数",
            X = 0,
            Y = Pos.Bottom(listContainer),
            Width = Dim.Fill(),
            Height = 9,
            BorderStyle = LineStyle.Rounded
        };

        // ---- 必须项参数区 (第 0 行): 季 / 集 / 分辨率 / 质量 / 语言 ----
        var lblDetSeason = new Label { Text = "季:", X = 1, Y = 0 };
        _detailSeasonField = new TextField { Text = "", X = Pos.Right(lblDetSeason) + 1, Y = 0, Width = 4 };
        _detailSeasonField.TextChanged += (_, _) => UpdateSelectedItemProperty(prop => prop.Season = int.TryParse(_detailSeasonField.Text.ToString(), out int val) ? val : null);

        var lblDetEp = new Label { Text = "集:", X = Pos.Right(_detailSeasonField) + 2, Y = 0 };
        _detailEpisodeField = new TextField { Text = "", X = Pos.Right(lblDetEp) + 1, Y = 0, Width = 8 };
        _detailEpisodeField.TextChanged += (_, _) => UpdateSelectedItemProperty(prop =>
        {
            string text = _detailEpisodeField.Text.ToString() ?? "";
            if (text.Contains('-'))
            {
                var parts = text.Split('-', 2);
                prop.Episode = int.TryParse(parts[0].Trim(), out int s) ? s : null;
                prop.EpisodeEnd = int.TryParse(parts[1].Trim(), out int en) ? en : null;
            }
            else
            {
                prop.Episode = int.TryParse(text, out int val) ? val : null;
                prop.EpisodeEnd = null;
            }
        });

        var lblDetRes = new Label { Text = "分辨率:", X = Pos.Right(_detailEpisodeField) + 2, Y = 0 };
        _detailResolutionBtn = CreateCycleButton(_resolutions, "", val => UpdateSelectedItemProperty(prop => prop.Resolution = val));
        _detailResolutionBtn.X = Pos.Right(lblDetRes) + 1; _detailResolutionBtn.Y = 0;

        var lblDetQa = new Label { Text = "质量:", X = Pos.Right(_detailResolutionBtn) + 2, Y = 0 };
        _detailQualityBtn = CreateCycleButton(_qualities, "", val => UpdateSelectedItemProperty(prop => prop.Quality = val));
        _detailQualityBtn.X = Pos.Right(lblDetQa) + 1; _detailQualityBtn.Y = 0;

        var lblDetLang = new Label { Text = "语言:", X = Pos.Right(_detailQualityBtn) + 2, Y = 0 };
        _detailLanguageField = new TextField { Text = "", X = Pos.Right(lblDetLang) + 1, Y = 0, Width = 8 };
        _detailLanguageField.TextChanged += (_, _) => UpdateSelectedItemProperty(prop => prop.Language = _detailLanguageField.Text.ToString());

        // ---- 可选项参数区 (第 1 行): 视频编码 / 色彩深度 / 音频编码 / 音频声道 / 发布组 ----
        var lblDetVC = new Label { Text = "视频编码:", X = 1, Y = 2 };
        _detailVideoCodecBtn = CreateCycleButton(_videoCodecs, "", val => UpdateSelectedItemProperty(prop => prop.VideoCodec = val));
        _detailVideoCodecBtn.X = Pos.Right(lblDetVC) + 1; _detailVideoCodecBtn.Y = 2;

        var lblDetBD = new Label { Text = "色深:", X = Pos.Right(_detailVideoCodecBtn) + 2, Y = 2 };
        _detailBitDepthBtn = CreateCycleButton(_bitDepths, "", val => UpdateSelectedItemProperty(prop => prop.BitDepth = val));
        _detailBitDepthBtn.X = Pos.Right(lblDetBD) + 1; _detailBitDepthBtn.Y = 2;

        var lblDetAC = new Label { Text = "音频编码:", X = Pos.Right(_detailBitDepthBtn) + 2, Y = 2 };
        _detailAudioCodecBtn = CreateCycleButton(_audioCodecs, "", val => 
        {
            UpdateSelectedItemProperty(prop => 
            {
                prop.AudioCodec = val;
                string? autoChannel = MainViewModel.GetDefaultChannelForCodec(val);
                if (autoChannel != null)
                {
                    prop.AudioChannel = autoChannel;
                    _detailAudioChannelBtn!.Text = autoChannel;
                }
            });
        });
        _detailAudioCodecBtn.X = Pos.Right(lblDetAC) + 1; _detailAudioCodecBtn.Y = 2;

        var lblDetACh = new Label { Text = "声道:", X = Pos.Right(_detailAudioCodecBtn) + 2, Y = 2 };
        _detailAudioChannelBtn = CreateCycleButton(_audioChannels, "", val => UpdateSelectedItemProperty(prop => prop.AudioChannel = val));
        _detailAudioChannelBtn.X = Pos.Right(lblDetACh) + 1; _detailAudioChannelBtn.Y = 2;

        var lblDetRG = new Label { Text = "发布组:", X = Pos.Right(_detailAudioChannelBtn) + 2, Y = 2 };
        _detailReleaseGroupField = new TextField { Text = "", X = Pos.Right(lblDetRG) + 1, Y = 2, Width = 15 };
        _detailReleaseGroupField.TextChanged += (_, _) => UpdateSelectedItemProperty(prop => prop.ReleaseGroup = _detailReleaseGroupField.Text.ToString());

        _detailOriginalNameLabel = new Label { Text = "", X = 1, Y = 4, Width = Dim.Fill() - 1 };
        _detailMatchedVideoLabel = new Label { Text = "", X = 1, Y = 5, Width = Dim.Fill() - 1, Visible = false };
        _detailTargetNameLabel = new Label { Text = "", X = 1, Y = 6, Width = Dim.Fill() - 1 };

        detailFrame.Add(lblDetSeason, _detailSeasonField, lblDetEp, _detailEpisodeField, lblDetRes, _detailResolutionBtn, lblDetQa, _detailQualityBtn, lblDetLang, _detailLanguageField);
        detailFrame.Add(lblDetVC, _detailVideoCodecBtn, lblDetBD, _detailBitDepthBtn, lblDetAC, _detailAudioCodecBtn, lblDetACh, _detailAudioChannelBtn, lblDetRG, _detailReleaseGroupField);
        detailFrame.Add(_detailOriginalNameLabel, _detailMatchedVideoLabel, _detailTargetNameLabel);

        // ======================= 最底部状态栏 =======================
        var statusFrame = new FrameView
        {
            Title = "Status",
            X = 0,
            Y = Pos.Bottom(detailFrame),
            Width = Dim.Fill(),
            Height = 3,
            BorderStyle = LineStyle.Rounded
        };

        var errorTheme = new Scheme()
        {
            Normal = new Terminal.Gui.Drawing.Attribute(Color.Red, Color.Black),
            HotNormal = new Terminal.Gui.Drawing.Attribute(Color.BrightRed, Color.Black)
        };
        var normalTheme = new Scheme()
        {
            Normal = new Terminal.Gui.Drawing.Attribute(Color.Gray, Color.Black),
            HotNormal = new Terminal.Gui.Drawing.Attribute(Color.White, Color.Black)
        };

        _statusMsgLabel = new Label { Text = "Status: Ready", X = 1, Y = 0, Width = Dim.Fill() - 1 };
        _statusMsgLabel.SetScheme(normalTheme);

        // CTRL-Q 快捷键提示标签
        var lblShortcut = new Label { Text = "CTRL-Q 退出", X = Pos.AnchorEnd(14), Y = 0 };

        lblShortcut.SetScheme(normalTheme);
        statusFrame.Add(_statusMsgLabel, lblShortcut);

        // 绑定全局快捷键
        KeyDown += (_, e) =>
        {
            if (e == Key.Q.WithCtrl)
            {
                App?.RequestStop();
                e.Handled = true;
            }
        };

        ViewModel.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.GlobalStatusMessage))
            {
                InvokeOnUiThread(() =>
                {
                    string msg = ViewModel.GlobalStatusMessage;
                    _statusMsgLabel.Text = msg;

                    if (msg.Contains("Error", StringComparison.OrdinalIgnoreCase) || msg.Contains("失败") || msg.Contains("异常"))
                        _statusMsgLabel.SetScheme(errorTheme);
                    else
                        _statusMsgLabel.SetScheme(normalTheme);

                    statusFrame.SetNeedsDraw();
                });
            }
            else if (e.PropertyName == nameof(MainViewModel.SelectedItem))
            {
                InvokeOnUiThread(() =>
                {
                    var curItem = ViewModel.SelectedItem;
                    if (curItem != null)
                    {
                        if (curItem.HasError)
                        {
                            // 选中的文件包含出错信息，立即投射到底部状态区
                            ViewModel.GlobalStatusMessage = $"[选定单项错误] {curItem.StatusMessage}";
                        }
                    }
                    statusFrame.SetNeedsDraw();
                });
            }
        };
        updateVisibility = () =>
        {
            bool isMovie = ViewModel.MovieMode;
            bool isSub = ViewModel.SubtitleMatchingMode;

            bool showSE = !isMovie;
            lblSeason.Visible = showSE;
            txtSeason.Visible = showSE;
            lblStartEp.Visible = showSE;
            txtStartEp.Visible = showSE;
            lblDetSeason.Visible = showSE;
            _detailSeasonField.Visible = showSE;
            lblDetEp.Visible = showSE;
            _detailEpisodeField.Visible = showSE;

            cbAutoSeason.Visible = (!isMovie && !isSub);

            bool showTech = !isSub;
            lblGlobalRes.Visible = showTech;
            btnGlobalRes.Visible = showTech;
            lblGlobalQa.Visible = showTech;
            btnGlobalQa.Visible = showTech;
            lblGlobalVC.Visible = showTech;
            btnGlobalVC.Visible = showTech;
            lblGlobalBD.Visible = showTech;
            btnGlobalBD.Visible = showTech;
            lblGlobalAC.Visible = showTech;
            btnGlobalAC.Visible = showTech;
            lblGlobalACh.Visible = showTech;
            btnGlobalACh.Visible = showTech;

            lblDetRes.Visible = showTech;
            _detailResolutionBtn.Visible = showTech;
            lblDetQa.Visible = showTech;
            _detailQualityBtn.Visible = showTech;
            lblDetVC.Visible = showTech;
            _detailVideoCodecBtn.Visible = showTech;
            lblDetBD.Visible = showTech;
            _detailBitDepthBtn.Visible = showTech;
            lblDetAC.Visible = showTech;
            _detailAudioCodecBtn.Visible = showTech;
            lblDetACh.Visible = showTech;
            _detailAudioChannelBtn.Visible = showTech;
        };
        updateVisibility.Invoke();

        Add(topFrame, listContainer, detailFrame, statusFrame);
    }

    private void UpdateSelectedItemProperty(Action<MediaFileItem> updateAction)
    {
        if (!_isUpdatingDetails && ViewModel.SelectedItem != null)
        {
            updateAction(ViewModel.SelectedItem);
            ViewModel.RecalculateTargetFileName(ViewModel.SelectedItem);
            RefreshLists();
        }
    }

    private void SelectItem(int? index)
    {
        if (_isSyncing || _isRefreshing) return;
        var displayItems = GetDisplayItems();
        if (index is not int row || row < 0) return;
        int selected = row / _leftListView.RowsPerItem;
        if (selected >= displayItems.Count) return;

        _isSyncing = true;
        _isUpdatingDetails = true;
        try
        {
            _leftListView.Value = row;
            _rightListView.Value = row;
            var item = displayItems[selected];
            if (ReferenceEquals(ViewModel.SelectedItem, item)) return;
            ViewModel.SelectedItem = item;
            // 必须项
            _detailSeasonField.Text = item.Season?.ToString() ?? "";
            // 集数显示：多集显示为 "1-3"，单集显示为 "1"
            string epDisplay = item.Episode.HasValue
                ? (item.EpisodeEnd.HasValue ? $"{item.Episode}-{item.EpisodeEnd}" : item.Episode.ToString()!)
                : "";
            _detailEpisodeField.Text = epDisplay;
            _detailLanguageField.Text = item.Language ?? "";

            // Sync Res Button
            _detailResolutionBtn.Text = string.IsNullOrEmpty(item.Resolution) ? "(无)" : item.Resolution;

            // Sync Quality Button
            _detailQualityBtn.Text = string.IsNullOrEmpty(item.Quality) ? "(无)" : item.Quality;

            // 可选项同步
            _detailVideoCodecBtn.Text = string.IsNullOrEmpty(item.VideoCodec) ? "(无)" : item.VideoCodec;
            _detailBitDepthBtn.Text = string.IsNullOrEmpty(item.BitDepth) ? "(无)" : item.BitDepth;
            _detailAudioCodecBtn.Text = string.IsNullOrEmpty(item.AudioCodec) ? "(无)" : item.AudioCodec;
            _detailAudioChannelBtn.Text = string.IsNullOrEmpty(item.AudioChannel) ? "(无)" : item.AudioChannel;

            _detailReleaseGroupField.Text = item.ReleaseGroup ?? "";

            UpdateDetailLabels();
        }
        finally
        {
            _isUpdatingDetails = false;
            _isSyncing = false;
        }
    }

    private void SyncScroll(ListView source, ListView target)
    {
        if (_isSyncing || _isRefreshing) return;
        _isSyncing = true;
        try
        {
            target.Viewport = target.Viewport with { Y = source.Viewport.Y };
        }
        finally { _isSyncing = false; }
    }

    private void InvokeOnUiThread(Action action)
    {
        if (App is { } app) app.Invoke(action);
        else action();
    }

    private void UpdateDetailLabels()
    {
        var item = ViewModel.SelectedItem;
        if (item == null)
        {
            _detailOriginalNameLabel.Text = "";
            _detailTargetNameLabel.Text = "";
            _detailMatchedVideoLabel.Text = "";
            return;
        }

        _detailOriginalNameLabel.Text = $"原名: {item.OriginalFileName}";

        if (ViewModel.SubtitleMatchingMode)
        {
            string videoName = item.AssociatedVideoItem != null ? Path.GetFileName(item.AssociatedVideoItem.TargetFileName) : "(未匹配视频)";
            _detailMatchedVideoLabel.Text = $"匹配视频: {videoName}";
            _detailMatchedVideoLabel.Visible = true;
            _detailTargetNameLabel.Text = $"目标字幕: {Path.GetFileName(item.TargetFileName)}";
            _detailMatchedVideoLabel.Y = 5;
            _detailTargetNameLabel.Y = 6;
        }
        else
        {
            _detailMatchedVideoLabel.Visible = false;
            _detailTargetNameLabel.Text = $"目标名称: {Path.GetFileName(item.TargetFileName)}";
            _detailTargetNameLabel.Y = 5;
        }
    }

    public void RefreshLists()
    {
        if (_isRefreshing) return;
        var displayItems = GetDisplayItems();
        int selectedIndex = ViewModel.SelectedItem is { } item ? displayItems.IndexOf(item) : -1;
        int previousRowsPerItem = _leftListView.RowsPerItem;
        int rowsPerItem = ViewModel.SubtitleMatchingMode ? 2 : 1;
        int? selection = displayItems.Count == 0 ? null
            : selectedIndex >= 0 ? selectedIndex
            : Math.Clamp((_leftListView.Value ?? 0) / previousRowsPerItem, 0, displayItems.Count - 1);
        var leftViewport = _leftListView.Viewport;
        var rightViewport = _rightListView.Viewport;

        _isRefreshing = true;
        try
        {
            var leftSource = new ObservableCollection<string>();
            var rightSource = new ObservableCollection<string>();
            foreach (var file in displayItems)
            {
                leftSource.Add(file.OriginalFileName);
                if (rowsPerItem == 1)
                {
                    rightSource.Add(file.TargetFileName);
                    continue;
                }
                bool matched = file.AssociatedVideoItem != null;
                leftSource.Add(matched ? "  已匹配" : "  未匹配，请检查季/集");
                rightSource.Add(matched
                    ? $"匹配视频: {file.AssociatedVideoItem!.OriginalFileName}"
                    : "匹配视频: 未匹配，请检查季/集");
                rightSource.Add($"目标字幕: {(matched ? "" : "[回退命名] ")}{Path.GetFileName(file.TargetFileName)}");
            }

            _leftListView.RowsPerItem = _rightListView.RowsPerItem = rowsPerItem;
            _leftListView.IsWarningRow = row => row / rowsPerItem < displayItems.Count
                && row % rowsPerItem == 1 && displayItems[row / rowsPerItem].AssociatedVideoItem == null;
            _rightListView.IsWarningRow = row => row / rowsPerItem < displayItems.Count
                && displayItems[row / rowsPerItem].AssociatedVideoItem == null;
            _leftListView.Source = new MediaListSource(leftSource, displayItems, rowsPerItem);
            _rightListView.SetSource(rightSource);
            for (int i = 0; i < displayItems.Count; i++)
                _leftListView.Source.SetMark(i * rowsPerItem, displayItems[i].IsSelected);

            _leftListView.Value = selection * rowsPerItem;
            _rightListView.Value = selection * rowsPerItem;
            _leftListView.Viewport = leftViewport with
            {
                Y = previousRowsPerItem == rowsPerItem ? leftViewport.Y : leftViewport.Y / previousRowsPerItem * rowsPerItem
            };
            _rightListView.Viewport = rightViewport with
            {
                Y = previousRowsPerItem == rowsPerItem ? rightViewport.Y : rightViewport.Y / previousRowsPerItem * rowsPerItem
            };
            _emptyPreviewLabel.Visible = ViewModel.SubtitleMatchingMode && displayItems.Count == 0;
        }
        finally { _isRefreshing = false; }

        // 编辑中的文本可能仍是 "1-" 等未完成输入；只在选中对象变化时回填参数。
        if (selection is int selected && !ReferenceEquals(ViewModel.SelectedItem, displayItems[selected]))
            SelectItem(selected * rowsPerItem);
        else if (!selection.HasValue)
            ViewModel.SelectedItem = null;
        UpdateFrameTitles();
        UpdateDetailLabels();
    }

    /// <summary>
    /// 根据当前模式返回显示在左侧列表中的文件子集
    /// </summary>
    private List<MediaFileItem> GetDisplayItems()
    {
        if (ViewModel.SubtitleMatchingMode)
        {
            // 字幕模式：仅显示字幕文件
            return ViewModel.MediaFiles
                .Where(f => f.FileType == MediaFileType.Subtitle)
                .ToList();
        }
        return ViewModel.MediaFiles.ToList();
    }

    /// <summary>
    /// 根据工作模式动态更新左右栏标题
    /// </summary>
    private void UpdateFrameTitles()
    {
        var displayItems = GetDisplayItems();
        int count = displayItems.Count;

        if (ViewModel.SubtitleMatchingMode)
        {
            _leftFrame.Title = $"字幕文件 ({count})";
            int matched = displayItems.Count(item => item.AssociatedVideoItem != null);
            _rightFrame.Title = $"字幕匹配预览 (已匹配 {matched}/{count})";
        }
        else
        {
            _leftFrame.Title = $"源文件 ({count})";
            _rightFrame.Title = $"命名预览 ({count})";
        }
    }

    /// <summary>
    /// 为 TextField 绑定文件路径补全能力 (支持键盘和点击选取)
    /// </summary>
    private void SetupPathAutocomplete(TextField textField)
    {
        // 初次显示从盘符/根目录开始；用户输入时仍由 TextField 正常跟随光标滚动。
        textField.InsertionPoint = 0;
        // 确保使用弹窗样式的自动补全 (默认包含)
        if (textField.Autocomplete != null)
        {
            var generator = new SingleWordSuggestionGenerator();
            textField.Autocomplete.SuggestionGenerator = generator;

            // 监听输入动态生成候选项
            textField.TextChanged += (_, _) =>
            {
                try
                {
                    string currentText = textField.Text.ToString() ?? "";
                    if (string.IsNullOrWhiteSpace(currentText)) return;

                    string dir = Path.GetDirectoryName(currentText) ?? "";
                    string prefix = Path.GetFileName(currentText);

                    if (string.IsNullOrEmpty(dir))
                    {
                        // 处理当前位于根目录或无路径符的情况
                        if (!currentText.Contains(Path.DirectorySeparatorChar) && !currentText.Contains(Path.AltDirectorySeparatorChar))
                        {
                            dir = Directory.GetCurrentDirectory();
                            prefix = currentText;
                        }
                        else
                        {
                            dir = currentText; // 例如输入了 "D:\" 此时 prefix==""
                        }
                    }

                    if (Directory.Exists(dir))
                    {
                        // 防止出现带有无效字符（如 ":"）引发 ArgumentException 的情况
                        // 即用户输入 "D:" 时，不作为前缀去当前目录搜索
                        if (prefix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                        {
                            return;
                        }

                        var directories = Directory.GetDirectories(dir, prefix + "*")
                            .Select(d => Path.GetFileName(d) + Path.DirectorySeparatorChar)
                            .ToList();

                        generator.AllSuggestions = directories;
                    }
                }
                catch
                {
                    // 忽略驱动器未就绪或无权限异常
                }
            };
        }
    }
}
