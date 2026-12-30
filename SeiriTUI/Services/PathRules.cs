using System.Text;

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
        // Windows 的路径里不会有引号。Windows PowerShell 和 cmd 会把 "D:\My Show\" 末尾的 \" 当成一个引号传进来。
        if (OperatingSystem.IsWindows()) path = path.Replace("\"", "");
        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || (OperatingSystem.IsWindows() && path.StartsWith(@"~\", StringComparison.Ordinal)))
            path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..];
        return path.Length == 0 ? "" : Path.GetFullPath(path);
    }

    /// <summary>
    /// 展开可能是从文件管理器拖进终端的路径。多数终端会给含有空格的路径加上引号，或在特殊字符前加反斜杠。
    /// </summary>
    public static string ExpandPasted(string path)
    {
        path = path.Trim();
        if (path.Length > 2 && path[0] is '\'' or '"' && path[^1] == path[0]) path = path[1..^1];
        string expanded = Expand(path);
        if (OperatingSystem.IsWindows() || !path.Contains('\\') || Path.Exists(expanded)) return expanded;

        var unescaped = new StringBuilder(path.Length);
        for (int i = 0; i < path.Length; i++)
        {
            if (path[i] == '\\' && i + 1 < path.Length) i++;
            unescaped.Append(path[i]);
        }
        return Expand(unescaped.ToString());
    }
}
