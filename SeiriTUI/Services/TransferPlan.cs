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
        private readonly HashSet<string> _duplicates;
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
            _duplicates = _entries.GroupBy(entry => entry.Destination, PathRules.Comparer)
                .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(PathRules.Comparer);
            _bySource = new Dictionary<string, int>(PathRules.Comparer);
            for (int i = 0; i < _entries.Count; i++) _bySource[_entries[i].Source] = i;
            _statuses = new TransferStatus?[_entries.Count];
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
            if (_duplicates.Contains(destination)) return TransferStatus.DuplicateTarget;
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
