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

    /// <summary>源目录以外的字幕压缩包，或存放压缩包的目录；可以为空。扫描时读取。</summary>
    [ObservableProperty]
    public partial string ArchivePath { get; set; } = "";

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

    /// <summary>
    /// 当前模式下显示并参与处理的文件。字幕模式不处理视频和音轨，其他模式不处理压缩包里的字幕，因此都不显示。
    /// </summary>
    public IReadOnlyList<MediaFile> VisibleFiles { get; private set; } = [];

    public string? ProbeToolName => _probe?.ToolName;

    /// <summary>最近一次扫描启动的压缩包和媒体信息读取，未启动时为已完成的任务。</summary>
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
        List<string> archives;
        try
        {
            string directory = PathRules.Expand(SourceDirectory);
            scanned = MediaScanner.Scan(directory);
            archives = SubtitleArchive.Find(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Load([]);
            Status = new($"无法读取目录：{ex.Message}", StatusLevel.Error);
            return;
        }

        string? missing = AddChosenArchives(archives);
        Load(scanned);
        ProbeTask = ReadDetailsAsync(archives, missing);
    }

    /// <summary>加入用户另外指定的压缩包。路径无效时返回原因，不影响源目录的扫描。</summary>
    private string? AddChosenArchives(List<string> archives)
    {
        if (string.IsNullOrWhiteSpace(ArchivePath)) return null;
        try
        {
            string path = PathRules.ExpandPasted(ArchivePath);
            List<string> chosen = Directory.Exists(path) ? SubtitleArchive.Find(path) : File.Exists(path) ? [path] : [];
            archives.AddRange(chosen.Where(file => !archives.Contains(file, PathRules.Comparer)));
            return chosen.Count > 0 ? null : Directory.Exists(path) ? "填写的字幕包目录里没有压缩包" : "找不到填写的字幕包";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return $"无法读取字幕包：{ex.Message}";
        }
    }

    /// <summary>先列出压缩包里的字幕，再读取视频的媒体信息。这两步都可能较慢，不阻塞界面。</summary>
    private async Task ReadDetailsAsync(IReadOnlyList<string> archives, string? missing)
    {
        // 没有需要等待的内容时直接得出结果，不进入"读取中"的状态。
        if (archives.Count == 0 && (_probe is null || !_files.Exists(file => file.Kind == MediaKind.Video)))
        {
            ReportScanned(missing, "");
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _probeCancellation = cancellation;
        IsProbing = true;
        try
        {
            string? problem = await ReadArchivesAsync(archives, cancellation.Token) ?? missing;
            if (_probe is null) ReportScanned(problem, "");
            else await ProbeAsync(_probe, problem, cancellation);
        }
        catch (OperationCanceledException)
        {
            // 重新扫描也会取消上一次读取，这时列表和状态已属于新的扫描。
            if (_probeCancellation == cancellation) Status = new("已停止读取，压缩包里的字幕没有列出；按 F5 重新扫描", StatusLevel.Warning);
        }
        finally
        {
            if (_probeCancellation == cancellation)
            {
                _probeCancellation = null;
                IsProbing = false;
            }
        }
    }

    /// <summary>把压缩包里的字幕加入列表。返回无法读取的压缩包及原因，没有时为 null。</summary>
    private async Task<string?> ReadArchivesAsync(IReadOnlyList<string> archives, CancellationToken cancellationToken)
    {
        if (archives.Count == 0) return null;
        Status = new($"正在读取 {archives.Count} 个压缩包，按 Esc 跳过");
        var problems = new List<string>();
        var suspicious = new List<string>();
        // 损坏的压缩包或休眠的硬盘可能让读取长时间没有响应，因此取消时不等它结束。
        var subtitles = await Task.Run(() =>
        {
            var found = new List<MediaFile>();
            foreach (string archive in archives)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var programs = new List<string>();
                    found.AddRange(SubtitleArchive.Read(archive, programs));
                    if (programs.Count > 0) suspicious.Add($"{Path.GetFileName(archive)} 里有可执行文件 {programs[0]}{(programs.Count > 1 ? $" 等 {programs.Count} 个" : "")}");
                }
                catch (Exception ex)
                {
                    problems.Add($"{Path.GetFileName(archive)}：{SubtitleArchive.Describe(ex)}");
                }
            }
            return found;
        }, cancellationToken).WaitAsync(cancellationToken);

        _files.AddRange(subtitles);
        UpdatePreviews();
        string? unreadable = problems.Count switch
        {
            0 => null,
            1 => problems[0],
            _ => $"{problems.Count} 个压缩包无法读取，如 {problems[0]}"
        };
        if (suspicious.Count == 0) return unreadable;
        string warning = $"注意：{suspicious[0]}{(suspicious.Count > 1 ? $"，另有 {suspicious.Count - 1} 个压缩包也有" : "")}，不会解压，请勿自己打开";
        return unreadable is null ? warning : $"{warning}；{unreadable}";
    }

    /// <param name="problem">部分内容没有读到的原因</param>
    /// <param name="probed">媒体信息的读取情况，接在扫描结果后面</param>
    private void ReportScanned(string? problem, string probed)
    {
        int packed = _files.Count(file => file.Archive is not null), loose = _files.Count - packed;
        if (_files.Count == 0)
        {
            Status = new(problem ?? "目录中没有支持的媒体文件（不包含子目录）", StatusLevel.Warning);
            return;
        }
        string text = $"已扫描 {loose} 个文件"
            + (packed == 0 ? "" : $"和压缩包里的 {packed} 个字幕{(Mode == WorkMode.Subtitle ? "" : "（在字幕模式下处理）")}")
            + (_probe is null ? "（未检测到 ffprobe 或 mkvmerge，仅按文件名识别）" : probed);
        // 问题放在前面，窗口较窄时也能看到。
        Status = problem is not null ? new($"{problem}；{text}", StatusLevel.Warning)
            : new(text, probed.Length > 0 ? StatusLevel.Success : StatusLevel.Info);
    }

    public void Load(IEnumerable<MediaFile> files)
    {
        _files.Clear();
        _files.AddRange(files);
        UpdatePreviews();
    }

    private async Task ProbeAsync(IMediaProbe probe, string? problem, CancellationTokenSource cancellation)
    {
        var videos = new ConcurrentQueue<MediaFile>(_files.Where(file => file.Kind == MediaKind.Video));
        int total = videos.Count, completed = 0;
        if (total == 0)
        {
            ReportScanned(problem, "");
            return;
        }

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
            if (failed == 0) ReportScanned(problem, $"，已用 {probe.ToolName} 读取媒体信息");
            else ReportScanned(problem ?? $"{failed} 个无法读取媒体信息，按文件名识别", "");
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
        // 压缩包里的字幕只在字幕模式下处理；其他模式中也不能让它们占用起始集的编号。
        var files = Mode == WorkMode.Subtitle ? _files : _files.Where(file => file.Archive is null).ToList();
        VisibleFiles = Mode == WorkMode.Subtitle ? files.Where(file => file.Kind == MediaKind.Subtitle).ToList() : [.. files];

        var previews = NameBuilder.Build(files, new NamingOptions(Mode, GlobalTags, StartEpisode, UseSeasonFolder));
        for (int i = 0; i < files.Count; i++)
        {
            var file = files[i];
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
            if (item.Status is TransferStatus.AlreadyInPlace) item.File.IsInPlace = true;
            else if (item.Status is not TransferStatus.SeasonWithoutVideo) item.File.Conflict = item.Reason;
        }

        if (SelectedFile is null || !VisibleFiles.Contains(SelectedFile)) SelectedFile = VisibleFiles.FirstOrDefault();
        FilesChanged?.Invoke();
    }

    // ---------- 执行 ----------

    /// <summary>检查现在能否执行；不能时更新状态栏说明原因并返回 null。</summary>
    public TransferPlan? TryCreatePlan(TransferMode mode)
    {
        if (IsTransferring) return null;
        string? problem = IsProbing ? "正在读取文件信息，请等待完成，或按 Esc 跳过"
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

        string action = NameOf(plan);
        int completed = 0, succeeded = 0, failed = 0;
        string current = "";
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
            foreach (var item in plan.Ready.Where(item => item.File.Archive is null))
            {
                if (cancellation.IsCancellationRequested) return;
                Volatile.Write(ref current, item.File.Name);
                string? error = null;
                try
                {
                    await _transferService.TransferAsync(item.File.Path, item.Destination, plan.Mode);
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }
                Complete(item, error);
            }
            // 同一个压缩包里的字幕一起解压，避免反复读取。
            foreach (var group in plan.Ready.Where(item => item.File.Archive is not null).GroupBy(item => item.File.Archive!.ArchivePath))
            {
                Volatile.Write(ref current, Path.GetFileName(group.Key));
                var items = group.ToDictionary(item => item.File.Archive!.Key);
                await _transferService.ExtractAsync(group.Key, items.ToDictionary(pair => pair.Key, pair => pair.Value.Destination),
                    (key, error) => Complete(items[key], error), cancellation.Token);
            }
        }

        void Complete(TransferItem item, string? error)
        {
            results.Enqueue((item, error));
            Interlocked.Increment(ref completed);
        }

        void ApplyResults()
        {
            if (results.IsEmpty) return;
            while (results.TryDequeue(out var result))
            {
                if (result.Error is null) succeeded++;
                else failed++;

                if (result.Error is not null) SetResult(result.Item.File, FileState.Failed, result.Error);
                else if (plan.Mode == TransferMode.Move && result.Item.File.Archive is null) ReplaceMoved(result.Item.File, result.Item.Destination);
                else SetResult(result.Item.File, FileState.Done, null);
            }
            FilesChanged?.Invoke();
        }

        void ReportProgress()
        {
            // 停止后保留“正在停止”的提示。
            if (plan.Ready.Count == 0 || cancellation.IsCancellationRequested) return;
            int position = Math.Min(Volatile.Read(ref completed) + 1, plan.Ready.Count);
            Status = new($"正在{action} {position}/{plan.Ready.Count}：{Volatile.Read(ref current)}（按 Esc 停止）");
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

    /// <summary>执行计划时实际进行的操作。压缩包里的字幕无论选择哪种方式都是解压，压缩包保持不变。</summary>
    public static string NameOf(TransferPlan plan)
    {
        int packed = plan.Items.Count(item => item.File.Archive is not null);
        return packed == 0 ? NameOf(plan.Mode) : packed == plan.Items.Count ? "解压" : $"{NameOf(plan.Mode)}和解压";
    }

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
