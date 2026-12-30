using SeiriTUI.Models;

namespace SeiriTUI.Services;

public enum TransferStatus
{
    Ready,

    /// <summary>源路径与目标路径相同，无需处理</summary>
    AlreadyInPlace,

    /// <summary>目标位置已有文件，不覆盖</summary>
    TargetExists,

    /// <summary>多个文件的目标名相同，全部不处理</summary>
    DuplicateTarget,

    /// <summary>没有识别到集数的文件与已识别的文件重名，只有前者不处理</summary>
    AssumedEpisodeTaken,

    /// <summary>某一集的另一个版本与正片重名，只有前者不处理</summary>
    AlternateVersionTaken,

    /// <summary>片名与视频不同的字幕与片名相同的重名，只有前者不处理</summary>
    TitleTaken,

    /// <summary>字幕包里有好几季，这个字幕所属的那一季没有视频，不解压</summary>
    SeasonWithoutVideo,

    /// <summary>几个文件互相占用对方的目标名</summary>
    Cycle
}

public sealed record TransferItem(MediaFile File, string Destination, TransferStatus Status)
{
    public string? Reason => Status switch
    {
        TransferStatus.AlreadyInPlace => "已在目标位置，无需处理",
        TransferStatus.TargetExists => "目标位置已有同名文件，未覆盖",
        TransferStatus.DuplicateTarget => "与其他文件的目标名相同，请修改参数或取消勾选",
        TransferStatus.AssumedEpisodeTaken => "没有识别到集数，暂定的第 1 集已有对应文件，请填写集数或取消勾选",
        TransferStatus.AlternateVersionTaken => "这是同一集的另一个版本，名称已由正片使用，请修改集数或取消勾选",
        TransferStatus.TitleTaken => "片名与视频不同，可能是另一季或另一部动画的字幕，名称已由片名相同的字幕使用",
        TransferStatus.SeasonWithoutVideo => "字幕包里其他季或特别篇的字幕，这里没有对应的视频，不解压",
        TransferStatus.Cycle => "与其他文件互换名称，请先把其中一个改成别的集数",
        _ => null
    };
}

/// <summary>
/// 执行前的完整计划。所有可能丢失文件的情况都在这里拦下，执行阶段只处理 <see cref="Ready"/>。
/// </summary>
public sealed class TransferPlan
{
    private TransferPlan(TransferMode mode, string targetRoot, IReadOnlyList<TransferItem> items)
    {
        Mode = mode;
        TargetRoot = targetRoot;
        Items = items;
        Ready = items.Where(item => item.Status == TransferStatus.Ready).ToList();
        Rejected = items.Where(item => item.Status != TransferStatus.Ready).ToList();
    }

    public TransferMode Mode { get; }
    public string TargetRoot { get; }

    /// <summary>按执行顺序排列：连锁改名时，占用目标名的文件排在前面先让出位置。</summary>
    public IReadOnlyList<TransferItem> Items { get; }

    public IReadOnlyList<TransferItem> Ready { get; }
    public IReadOnlyList<TransferItem> Rejected { get; }

    /// <param name="fileExists">检查磁盘上是否已有目标文件；预览时传入恒为 false 的函数可避免访问磁盘</param>
    public static TransferPlan Create(IEnumerable<MediaFile> files, string targetRoot, TransferMode mode, Func<string, bool>? fileExists = null)
        => new(mode, targetRoot, new Planner(files, targetRoot, mode, fileExists ?? File.Exists).Run());

    private sealed class Planner
    {
        private readonly List<(MediaFile File, string Source, string Destination)> _entries;
        private readonly TransferMode _mode;
        private readonly Func<string, bool> _fileExists;
        private readonly Dictionary<int, TransferStatus> _duplicates = [];
        private readonly Dictionary<string, int> _bySource;
        private readonly TransferStatus?[] _statuses;
        private readonly List<TransferItem> _ordered = [];

        public Planner(IEnumerable<MediaFile> files, string targetRoot, TransferMode mode, Func<string, bool> fileExists)
        {
            _entries = files
                .Select(file => (file, Path.GetFullPath(file.Path), Path.GetFullPath(Path.Combine(targetRoot, file.Preview.RelativePath))))
                .ToList();
            _mode = mode;
            _fileExists = fileExists;
            foreach (var group in Enumerable.Range(0, _entries.Count).GroupBy(i => _entries[i].Destination, PathRules.Comparer))
                if (group.Count() > 1) MarkDuplicates([.. group]);
            _bySource = new Dictionary<string, int>(PathRules.Comparer);
            for (int i = 0; i < _entries.Count; i++) _bySource[_entries[i].Source] = i;
            _statuses = new TransferStatus?[_entries.Count];
        }

        /// <summary>
        /// 重名的文件都不处理，否则会丢文件。例外：其中一个明显比其余的更应该使用这个名称，这时只有其余的让出。
        /// 依次是：普通正片、片名与视频写法不同的字幕、写明是另一个版本的（[23(Non Telop Ver.)]）、没认出集数而暂按第 1 集命名的（总集篇 12.5、NCOP）。
        /// </summary>
        private void MarkDuplicates(int[] group)
        {
            // 其中一个已经在目标位置（例如字幕解压后又扫描了一遍），其余的就是与已有文件重名。
            bool occupied = group.Any(i => string.Equals(_entries[i].Source, _entries[i].Destination, StringComparison.Ordinal));
            int best = group.Min(Rank);
            bool hasOwner = group.Count(i => Rank(i) == best) == 1;
            foreach (int i in group)
            {
                if (occupied) _duplicates[i] = TransferStatus.TargetExists;
                else if (!hasOwner) _duplicates[i] = TransferStatus.DuplicateTarget;
                else if (Rank(i) > best)
                    _duplicates[i] = Rank(i) switch { 3 => TransferStatus.AssumedEpisodeTaken, 2 => TransferStatus.AlternateVersionTaken, _ => TransferStatus.TitleTaken };
            }

            int Rank(int i) => _entries[i].File.Preview switch { { EpisodeAssumed: true } => 3, { AlternateVersion: true } => 2, { TitleUnconfirmed: true } => 1, _ => 0 };
        }

        public List<TransferItem> Run()
        {
            for (int i = 0; i < _entries.Count; i++) Resolve(i);
            return _ordered;
        }

        /// <summary>
        /// 确定一个文件的状态。移动时目标名可能正被列表中另一个待移动的文件占用
        /// （例如整体顺延一集），这时先确定并安排那个文件。
        /// </summary>
        private void Resolve(int start)
        {
            // 每个文件最多依赖一个文件，沿依赖走到底即可，不需要通用的拓扑排序。
            var chain = new List<int>();
            int current = start;
            while (_statuses[current] is null && !chain.Contains(current))
            {
                chain.Add(current);
                if (Inspect(current) is { } known)
                {
                    Settle(current, known);
                    break;
                }
                if (Blocker(current) is not { } blocker)
                {
                    Settle(current, _fileExists(_entries[current].Destination) ? TransferStatus.TargetExists : TransferStatus.Ready);
                    break;
                }
                current = blocker;
            }

            int cycleStart = _statuses[current] is null ? chain.IndexOf(current) : -1;
            if (cycleStart >= 0)
                foreach (int index in chain.Skip(cycleStart)) Settle(index, TransferStatus.Cycle);

            for (int i = chain.Count - 1; i >= 0; i--)
            {
                int index = chain[i];
                if (_statuses[index] is not null) continue;
                // 占用者能移走，这个文件才能进来。
                bool vacated = _statuses[Blocker(index)!.Value] == TransferStatus.Ready;
                Settle(index, vacated ? TransferStatus.Ready : TransferStatus.TargetExists);
            }
        }

        /// <summary>不依赖其他文件就能得出的结论。</summary>
        private TransferStatus? Inspect(int index)
        {
            var (_, source, destination) = _entries[index];
            if (string.Equals(source, destination, StringComparison.Ordinal)) return TransferStatus.AlreadyInPlace;
            if (_entries[index].File.Preview.SeasonWithoutVideo is not null) return TransferStatus.SeasonWithoutVideo;
            if (_duplicates.TryGetValue(index, out var duplicate)) return duplicate;
            // 仅大小写不同：目标"已存在"其实就是源文件自己。移动可以正常改名，复制和硬链接没有意义。
            if (PathRules.Comparer.Equals(source, destination))
                return _mode == TransferMode.Move ? TransferStatus.Ready : TransferStatus.AlreadyInPlace;
            return null;
        }

        private int? Blocker(int index)
            => _mode == TransferMode.Move && _bySource.TryGetValue(_entries[index].Destination, out int other) ? other : null;

        private void Settle(int index, TransferStatus status)
        {
            _statuses[index] = status;
            _ordered.Add(new TransferItem(_entries[index].File, _entries[index].Destination, status));
        }
    }
}
