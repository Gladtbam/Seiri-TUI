using SeiriTUI.Models;

namespace SeiriTUI.Services;

public interface IFileTransferService
{
    /// <summary>
    /// 把一个文件移动、复制或硬链接到目标路径，必要时创建目录。
    /// 目标已存在时抛出 <see cref="IOException"/>，任何情况下都不会覆盖或删除目标。
    /// </summary>
    Task TransferAsync(string source, string destination, TransferMode mode);
}
