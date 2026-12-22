using CommunityToolkit.Mvvm.ComponentModel;
using SeiriTUI.Models;
using SeiriTUI.Services;
using System.Collections.Concurrent;

namespace SeiriTUI.ViewModels;

/// <summary>
/// 界面状态与业务流程。参数的任何变化都会重新计算整个列表的预览，然后触发 <see cref="FilesChanged"/>。
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private const int ProbeWorkers = 4;

    /// <summary>
    /// 后台处理期间刷新界面的间隔。逐个文件刷新时，每个文件都要等主循环转一圈，几百个文件的改名会慢上百倍。
    /// </summary>
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(200);

    private readonly IFileTransferService _transferService;
    private readonly IMediaProbe? _probe;
    private readonly List<MediaFile> _files = [];
    private string _lastSource;
    private CancellationTokenSource? _probeCancellation;
    private CancellationTokenSource? _transferCancellation;

    /// <param name="probe">读取媒体信息的工具；系统未安装时为 null，仅按文件名识别</param>
    public MainViewModel(IFileTransferService transferService, IMediaProbe? probe = null)
    {
        _transferService = transferService;
        _probe = probe;
        _lastSource = SourceDirectory;
    }

    /// <summary>文件列表、预览、勾选或处理状态发生变化。</summary>
    public event Action? FilesChanged;

    // ---------- 参数 ----------

    [ObservableProperty]
    public partial WorkMode Mode { get; set; }

    [ObservableProperty]
    public partial MediaTags GlobalTags { get; set; } = MediaTags.Empty;

    [ObservableProperty]
    public partial int? StartEpisode { get; set; }

    [ObservableProperty]
    public partial bool UseSeasonFolder { get; set; }

    [ObservableProperty]
    public partial string SourceDirectory { get; set; } = Directory.GetCurrentDirectory();

    [ObservableProperty]
    public partial string TargetRoot { get; set; } = Directory.GetCurrentDirectory();

    partial void OnModeChanged(WorkMode value) => UpdatePreviews();
    partial void OnGlobalTagsChanged(MediaTags value) => UpdatePreviews();
    partial void OnStartEpisodeChanged(int? value) => UpdatePreviews();
    partial void OnUseSeasonFolderChanged(bool value) => UpdatePreviews();
    partial void OnTargetRootChanged(string value) => UpdatePreviews();

    // ---------- 状态 ----------

    [ObservableProperty]
    public partial MediaFile? SelectedFile { get; set; }

    [ObservableProperty]
    public partial StatusMessage Status { get; set; } = new("按 F5 扫描源目录");

    [ObservableProperty]
    public partial bool IsProbing { get; private set; }

    [ObservableProperty]
    public partial bool IsTransferring { get; private set; }

    public IReadOnlyList<MediaFile> Files => _files;

    /// <summary>当前模式下显示并参与处理的文件。字幕模式不处理视频和音轨，因此也不显示。</summary>
    public IReadOnlyList<MediaFile> VisibleFiles { get; private set; } = [];

    public string? ProbeToolName => _probe?.ToolName;

    /// <summary>最近一次扫描启动的媒体信息读取，未启动时为已完成的任务。</summary>
    public Task ProbeTask { get; private set; } = Task.CompletedTask;

    /// <summary>最近一次执行，未执行过时为已完成的任务。</summary>
    public Task TransferTask { get; private set; } = Task.CompletedTask;

    // ---------- 扫描 ----------

    public void Scan()
    {
        if (IsTransferring) return;
        _probeCancellation?.Cancel();
        _probeCancellation = null;
        IsProbing = false;

        // 输出目录默认跟随源目录；用户改成别处后就不再改动。
        if (TargetRoot == _lastSource) TargetRoot = SourceDirectory;
        _lastSource = SourceDirectory;

        List<MediaFile> scanned;
        try
        {
            string directory = PathRules.Expand(SourceDirectory);
            scanned = MediaScanner.Scan(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Load([]);
            Status = new($"无法读取目录：{ex.Message}", StatusLevel.Error);
            return;
        }

        Load(scanned);
        if (scanned.Count == 0)
        {
            Status = new("目录中没有支持的媒体文件（不包含子目录）", StatusLevel.Warning);
            return;
        }
        if (_probe is null)
        {
            Status = new($"已扫描 {scanned.Count} 个文件（未检测到 ffprobe 或 mkvmerge，仅按文件名识别）");
            return;
        }
        ProbeTask = ProbeAsync(_probe);
    }

    public void Load(IEnumerable<MediaFile> files)
    {
        _files.Clear();
        _files.AddRange(files);
        UpdatePreviews();
    }

    private async Task ProbeAsync(IMediaProbe probe)
    {
        var videos = new ConcurrentQueue<MediaFile>(_files.Where(file => file.Kind == MediaKind.Video));
        int total = videos.Count, completed = 0;
        if (total == 0)
        {
            Status = new($"已扫描 {_files.Count} 个文件");
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _probeCancellation = cancellation;
        IsProbing = true;
        var results = new ConcurrentDictionary<MediaFile, MediaTags>();
        ReportProgress();
        try
        {
            var work = Task.WhenAll(Enumerable.Range(0, Math.Min(ProbeWorkers, total)).Select(_ => Task.Run(WorkAsync)));
            while (await Task.WhenAny(work, Task.Delay(RefreshInterval)) != work)
            {
                if (cancellation.IsCancellationRequested) break;
                ApplyResults();
                ReportProgress();
            }
            await work;
            ApplyResults();
            int failed = total - results.Count;
            Status = failed == 0
                ? new($"已扫描 {_files.Count} 个文件，已用 {probe.ToolName} 读取媒体信息", StatusLevel.Success)
                : new($"已扫描 {_files.Count} 个文件，其中 {failed} 个无法读取媒体信息，按文件名识别", StatusLevel.Warning);
        }
        catch (OperationCanceledException)
        {
            // 只读了一部分时，同一部剧会出现两种标签格式，所以全部退回文件名识别。
            foreach (var file in results.Keys) file.Probed = MediaTags.Empty;
            // 重新扫描也会取消上一次读取，这时列表和状态已属于新的扫描。
            if (_probeCancellation == cancellation)
            {
                UpdatePreviews();
                Status = new("已停止读取媒体信息，仅按文件名识别", StatusLevel.Warning);
            }
        }
        finally
        {
            if (_probeCancellation == cancellation)
            {
                _probeCancellation = null;
                IsProbing = false;
            }
        }

        async Task WorkAsync()
        {
            while (videos.TryDequeue(out var file))
            {
                var tags = await probe.ReadAsync(file.Path, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                if (tags is not null && tags != MediaTags.Empty) results[file] = tags;
                Interlocked.Increment(ref completed);
            }
        }

        void ApplyResults()
        {
            foreach (var (file, tags) in results) file.Probed = tags;
            UpdatePreviews();
        }

        void ReportProgress() => Status = new($"正在用 {probe.ToolName} 读取媒体信息 {completed}/{total}，按 Esc 跳过");
    }

    // ---------- 编辑 ----------

    public void SetOverrides(MediaFile file, MediaTags overrides)
    {
        if (file.Overrides == overrides) return;
        file.Overrides = overrides;
        UpdatePreviews();
    }

    public void SetChecked(MediaFile file, bool isChecked) => SetChecked([file], _ => isChecked);
    public void CheckAll() => SetChecked(VisibleFiles, _ => true);
    public void UncheckAll() => SetChecked(VisibleFiles, _ => false);
    public void InvertChecked() => SetChecked(VisibleFiles, file => !file.IsChecked);

    private void SetChecked(IReadOnlyList<MediaFile> files, Func<MediaFile, bool> value)
    {
        foreach (var file in files) file.IsChecked = value(file);
        UpdatePreviews();
    }

    private void UpdatePreviews()
    {
        VisibleFiles = Mode == WorkMode.Subtitle ? _files.Where(file => file.Kind == MediaKind.Subtitle).ToList() : [.. _files];

        var previews = NameBuilder.Build(_files, new NamingOptions(Mode, GlobalTags, StartEpisode, UseSeasonFolder));
        for (int i = 0; i < _files.Count; i++)
        {
            var file = _files[i];
            // 参数改过之后，上一次的处理结果就不再对应当前预览。
            if (file.State != FileState.Pending && file.Preview.RelativePath != previews[i].RelativePath)
            {
                file.State = FileState.Pending;
                file.StateMessage = null;
            }
            file.Preview = previews[i];
            file.Conflict = null;
            file.IsInPlace = false;
        }

        // 编辑参数时会频繁重算，这里只检查列表内部的重名，磁盘上的冲突留到执行前检查。
        foreach (var item in PlanFor(TransferMode.Move, _ => false).Rejected)
        {
            if (item.Status is TransferStatus.DuplicateTarget or TransferStatus.AssumedEpisodeTaken or TransferStatus.Cycle) item.File.Conflict = item.Reason;
            else if (item.Status is TransferStatus.AlreadyInPlace) item.File.IsInPlace = true;
        }

        if (SelectedFile is null || !VisibleFiles.Contains(SelectedFile)) SelectedFile = VisibleFiles.FirstOrDefault();
        FilesChanged?.Invoke();
    }

    // ---------- 执行 ----------

    /// <summary>检查现在能否执行；不能时更新状态栏说明原因并返回 null。</summary>
    public TransferPlan? TryCreatePlan(TransferMode mode)
    {
        if (IsTransferring) return null;
        string? problem = IsProbing ? "正在读取媒体信息，请等待完成，或按 Esc 跳过"
            : VisibleFiles.Count == 0 ? "没有可处理的文件，请先扫描"
            : !VisibleFiles.Any(file => file.IsChecked) ? "没有勾选任何文件"
            : string.IsNullOrWhiteSpace(TargetRoot) ? "请填写输出目录"
            : null;
        if (problem is null) return PlanFor(mode);
        Status = new(problem, StatusLevel.Warning);
        return null;
    }

    private TransferPlan PlanFor(TransferMode mode, Func<string, bool>? fileExists = null)
        => TransferPlan.Create(VisibleFiles.Where(file => file.IsChecked), PathRules.Expand(TargetRoot), mode, fileExists);

    /// <summary>执行计划。单个文件失败不会中断其余文件。</summary>
    public Task ExecuteAsync(TransferPlan plan) => IsTransferring ? Task.CompletedTask : TransferTask = TransferAsync(plan);

    private async Task TransferAsync(TransferPlan plan)
    {
        using var cancellation = new CancellationTokenSource();
        _transferCancellation = cancellation;
        IsTransferring = true;

        string action = NameOf(plan.Mode);
        int started = 0, succeeded = 0, failed = 0;
        var results = new ConcurrentQueue<(TransferItem Item, string? Error)>();
        foreach (var item in plan.Rejected) SetResult(item.File, FileState.Skipped, item.Reason);
        try
        {
            var work = Task.Run(WorkAsync);
            while (!work.IsCompleted)
            {
                ReportProgress();
                await Task.WhenAny(work, Task.Delay(RefreshInterval));
                ApplyResults();
            }
            await work;
            ApplyResults();
        }
        finally
        {
            _transferCancellation = null;
            IsTransferring = false;
        }

        int remaining = plan.Ready.Count - succeeded - failed;
        string summary = $"{action}{(remaining > 0 ? "已停止" : "完成")}：成功 {succeeded}"
            + (plan.Rejected.Count > 0 ? $"，跳过 {plan.Rejected.Count}" : "")
            + (failed > 0 ? $"，失败 {failed}" : "")
            + (remaining > 0 ? $"，未处理 {remaining}" : "")
            + (plan.Rejected.Count + failed > 0 ? "（选中文件可查看原因）" : "");
        Status = new(summary, failed > 0 ? StatusLevel.Error : plan.Rejected.Count + remaining > 0 ? StatusLevel.Warning : StatusLevel.Success);
        UpdatePreviews();

        // 在后台线程逐个处理，只写入 results；列表和状态都由界面线程更新。
        async Task WorkAsync()
        {
            foreach (var item in plan.Ready)
            {
                if (cancellation.IsCancellationRequested) return;
                Interlocked.Increment(ref started);
                string? error = null;
                try
                {
                    await _transferService.TransferAsync(item.File.Path, item.Destination, plan.Mode);
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }
                results.Enqueue((item, error));
            }
        }

        void ApplyResults()
        {
            if (results.IsEmpty) return;
            while (results.TryDequeue(out var result))
            {
                if (result.Error is null) succeeded++;
                else failed++;

                if (result.Error is not null) SetResult(result.Item.File, FileState.Failed, result.Error);
                else if (plan.Mode == TransferMode.Move) ReplaceMoved(result.Item.File, result.Item.Destination);
                else SetResult(result.Item.File, FileState.Done, null);
            }
            FilesChanged?.Invoke();
        }

        void ReportProgress()
        {
            // 停止后保留“正在停止”的提示。
            if (plan.Ready.Count == 0 || cancellation.IsCancellationRequested) return;
            int current = Math.Max(1, Volatile.Read(ref started));
            Status = new($"正在{action} {current}/{plan.Ready.Count}：{plan.Ready[current - 1].File.Name}（按 Esc 停止）");
        }
    }

    /// <summary>停止正在进行的读取或处理。正在处理的那个文件会先完成，不会留下半个文件。</summary>
    public void Cancel()
    {
        if (_transferCancellation is { } transfer)
        {
            transfer.Cancel();
            Status = new("正在停止，等待当前文件处理完……", StatusLevel.Warning);
        }
        else
        {
            _probeCancellation?.Cancel();
        }
    }

    public static string NameOf(TransferMode mode) => mode switch
    {
        TransferMode.Move => "移动",
        TransferMode.Copy => "复制",
        _ => "硬链接"
    };

    /// <summary>选择音频编码时常用的声道数，仅作为默认值。</summary>
    public static string? DefaultChannelFor(string? audioCodec) => audioCodec switch
    {
        "AAC" or "FLAC" or "OPUS" or "MP3" => "2.0",
        "AC-3" or "E-AC-3" or "DTS" => "5.1",
        "TrueHD" => "7.1",
        _ => null
    };

    private static void SetResult(MediaFile file, FileState state, string? message)
    {
        file.State = state;
        file.StateMessage = message;
    }

    private void ReplaceMoved(MediaFile file, string destination)
    {
        var moved = file.MovedTo(destination);
        _files[_files.IndexOf(file)] = moved;
        VisibleFiles = VisibleFiles.Select(visible => ReferenceEquals(visible, file) ? moved : visible).ToList();
        if (ReferenceEquals(SelectedFile, file)) SelectedFile = moved;
    }
}
