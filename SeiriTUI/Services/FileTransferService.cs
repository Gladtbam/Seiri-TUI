using SeiriTUI.Models;
using System.Runtime.InteropServices;

namespace SeiriTUI.Services;

/// <summary>
/// 执行单个文件的磁盘操作。
/// <para>两条不变式：从不覆盖或删除目标文件；只有目标完整落盘后才删除源文件。</para>
/// </summary>
/// <param name="isSameVolume">判断两个路径是否在同一个卷上，测试中用于模拟跨盘</param>
public sealed partial class FileTransferService(Func<string, string, bool>? isSameVolume = null) : IFileTransferService
{
    private readonly Func<string, string, bool> _isSameVolume = isSameVolume ?? Volumes.AreSame;

    // 硬链接到其他文件系统时的系统错误码。
    private const int UnixCrossDevice = 18;     // EXDEV
    private const int WindowsNotSameDevice = 17; // ERROR_NOT_SAME_DEVICE

    // 磁盘操作可能很慢（跨盘复制、休眠的机械盘），放到后台线程避免界面卡住。
    public Task TransferAsync(string source, string destination, TransferMode mode)
        => Task.Run(() => Transfer(source, destination, mode));

    public Task ExtractAsync(string archivePath, IReadOnlyDictionary<string, string> destinations, Action<string, string?> report, CancellationToken cancellationToken)
        => Task.Run(() => Extract(archivePath, destinations, report, cancellationToken), CancellationToken.None);

    private static void Extract(string archivePath, IReadOnlyDictionary<string, string> destinations, Action<string, string?> report, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return;
        var pending = destinations.Keys.ToHashSet();
        string reason;
        try
        {
            SubtitleArchive.ReadEntries(archivePath, pending, (key, copyTo) =>
            {
                string? error = null;
                try
                {
                    string destination = destinations[key], directory = CreateParent(destination);
                    RejectExisting(archivePath, destination);
                    WriteThroughTemporaryFile(destination, directory, temporary =>
                    {
                        using var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write);
                        copyTo(output);
                    });
                }
                catch (Exception ex)
                {
                    error = SubtitleArchive.Describe(ex);
                }
                pending.Remove(key);
                report(key, error);
                return pending.Count > 0 && !cancellationToken.IsCancellationRequested;
            });
            if (cancellationToken.IsCancellationRequested) return;
            reason = "压缩包里已经没有这个文件，请重新扫描";
        }
        catch (Exception ex)
        {
            reason = SubtitleArchive.Describe(ex);
        }
        foreach (string key in pending) report(key, reason);
    }

    private static string CreateParent(string destination)
    {
        string directory = Path.GetDirectoryName(destination) ?? throw new IOException("目标路径无效");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private void Transfer(string source, string destination, TransferMode mode)
    {
        if (!File.Exists(source)) throw new FileNotFoundException("源文件不存在，可能已被移动或删除");
        string directory = CreateParent(destination);

        switch (mode)
        {
            case TransferMode.Move when _isSameVolume(source, directory):
                RejectExisting(source, destination);
                File.Move(source, destination, overwrite: false);
                break;
            case TransferMode.Move:
                CopyThroughTemporaryFile(source, destination, directory);
                File.Delete(source);
                break;
            case TransferMode.Copy:
                CopyThroughTemporaryFile(source, destination, directory);
                break;
            case TransferMode.HardLink:
                RejectExisting(source, destination);
                CreateHardLink(source, destination);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode));
        }
    }

    private static void CopyThroughTemporaryFile(string source, string destination, string directory)
    {
        RejectExisting(source, destination);
        WriteThroughTemporaryFile(destination, directory, temporary =>
        {
            File.Copy(source, temporary, overwrite: false);
            long expected = new FileInfo(source).Length, actual = new FileInfo(temporary).Length;
            if (expected != actual) throw new IOException($"复制不完整（{actual}/{expected} 字节）");
        });
    }

    /// <summary>
    /// 先写入同目录下的临时文件，完整后再改成最终名称。中途断电、磁盘写满或强制退出，
    /// 都不会留下一个名称正确但内容残缺的文件。
    /// </summary>
    private static void WriteThroughTemporaryFile(string destination, string directory, Action<string> write)
    {
        string temporary = Path.Combine(directory, $".seiri-{Guid.NewGuid():N}.part");
        try
        {
            write(temporary);
            File.Move(temporary, destination, overwrite: false);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    private static void RejectExisting(string source, string destination)
    {
        if (!Path.Exists(destination)) return;
        bool renamingCaseOnly = !string.Equals(source, destination, StringComparison.Ordinal) && PathRules.Comparer.Equals(source, destination);
        if (!renamingCaseOnly) throw new IOException("目标位置已有同名文件，未覆盖");
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清理失败不应掩盖真正的错误；残留的 .part 文件不会被当作媒体文件。
        }
    }

    /// <summary>跨盘时直接报错，绝不改为复制或移动，以免破坏做种。</summary>
    private static void CreateHardLink(string source, string destination)
    {
        bool created = OperatingSystem.IsWindows()
            ? CreateHardLinkW(WithoutLengthLimit(Path.GetFullPath(destination)), WithoutLengthLimit(Path.GetFullPath(source)), IntPtr.Zero)
            : Link(source, destination) == 0;
        if (created) return;

        int error = Marshal.GetLastPInvokeError();
        int crossDevice = OperatingSystem.IsWindows() ? WindowsNotSameDevice : UnixCrossDevice;
        throw new IOException(error == crossDevice
            ? "源文件与目标不在同一个文件系统，无法创建硬链接"
            : $"创建硬链接失败：{Marshal.GetPInvokeErrorMessage(error)}");
    }

    /// <summary>
    /// 直接调用 Windows 接口时，超过 260 个字符的路径要加上这个前缀，番剧的文件名加上目录很容易超过。
    /// .NET 自己的文件操作会自动处理。
    /// </summary>
    /// <param name="path">完整路径</param>
    public static string WithoutLengthLimit(string path)
    {
        const string prefix = @"\\?\";
        if (path.StartsWith(prefix, StringComparison.Ordinal)) return path;
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? $@"{prefix}UNC\{path[2..]}" : prefix + path;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLinkW(string fileName, string existingFileName, IntPtr securityAttributes);

    [LibraryImport("libc", EntryPoint = "link", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Link(string existingPath, string newPath);
}
