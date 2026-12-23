using SeiriTUI.Models;

namespace SeiriTUI.Services;

public interface IFileTransferService
{
    /// <summary>
    /// 把一个文件移动、复制或硬链接到目标路径，必要时创建目录。
    /// 目标已存在时抛出 <see cref="IOException"/>，任何情况下都不会覆盖或删除目标。
    /// </summary>
    Task TransferAsync(string source, string destination, TransferMode mode);

    /// <summary>
    /// 把压缩包里的几个文件分别解压到各自的目标路径，同样不会覆盖目标，也不改动压缩包。
    /// </summary>
    /// <param name="destinations">压缩包里的原始名称与目标路径</param>
    /// <param name="report">在后台线程调用，参数为原始名称与错误信息，成功时后者为空。取消后，没有处理的文件不会报告</param>
    Task ExtractAsync(string archivePath, IReadOnlyDictionary<string, string> destinations, Action<string, string?> report, CancellationToken cancellationToken);
}
