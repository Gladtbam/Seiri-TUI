namespace SeiriTUI.Services;

/// <summary>路径比较与展开规则。</summary>
public static class PathRules
{
    /// <summary>Windows 和 macOS 的文件系统默认不区分大小写，仅大小写不同的两个路径指向同一个文件。</summary>
    public static StringComparer Comparer { get; } =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>把用户输入的路径转换为绝对路径，支持 "~" 开头。</summary>
    public static string Expand(string path)
    {
        path = path.Trim();
        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal))
            path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..];
        return path.Length == 0 ? "" : Path.GetFullPath(path);
    }
}
