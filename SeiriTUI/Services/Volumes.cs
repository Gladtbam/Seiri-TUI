namespace SeiriTUI.Services;

/// <summary>判断路径所在的卷。</summary>
public static class Volumes
{
    public static bool AreSame(string first, string second)
        => PathRules.Comparer.Equals(GetRoot(first), GetRoot(second));

    /// <summary>
    /// 返回包含该路径的最深挂载点。在 Linux 上 <see cref="Path.GetPathRoot(string)"/> 总是 "/"，无法区分不同磁盘。
    /// </summary>
    private static string GetRoot(string path)
    {
        string fullPath = Path.GetFullPath(path);
        string best = Path.GetPathRoot(fullPath) ?? "";
        foreach (var drive in DriveInfo.GetDrives())
        {
            string root = drive.Name;
            if (root.Length > best.Length && Contains(root, fullPath)) best = root;
        }
        return best;
    }

    private static bool Contains(string root, string path)
    {
        // 避免把 /mnt/data2 误认为在挂载点 /mnt/data 下。
        string prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return path.Length >= prefix.Length
            ? PathRules.Comparer.Equals(path[..prefix.Length], prefix)
            : PathRules.Comparer.Equals(path, root);
    }
}
