using SeiriTUI.Services;
using Terminal.Gui.Drawing;
using Terminal.Gui.Views;

namespace SeiriTUI.Views.Controls;

/// <summary>带路径补全的输入框。</summary>
public sealed class PathField : InputField
{
    /// <param name="includeFile">除目录外还需要补全哪些文件，默认只补全目录</param>
    public PathField(Func<string, bool>? includeFile = null)
    {
        if (Autocomplete is { } autocomplete) autocomplete.SuggestionGenerator = new PathSuggestions(includeFile ?? (_ => false));
    }

    /// <summary>设置路径并从开头显示，避免长路径只露出末尾。</summary>
    public void SetPath(string path)
    {
        Text = path;
        InsertionPoint = 0;
    }

    private sealed class PathSuggestions(Func<string, bool> includeFile) : ISuggestionGenerator
    {
        private const int MaxSuggestions = 20;

        public IEnumerable<Suggestion> GenerateSuggestions(AutocompleteContext context)
        {
            string text = string.Concat(context.CurrentLine.Take(context.CursorPosition).Select(cell => cell.Grapheme));
            int separator = text.LastIndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
            if (separator < 0) return [];
            string prefix = text[(separator + 1)..];
            try
            {
                // 不把前缀放进搜索模式：目录名里的 [ ] * ? 会被当作通配符。
                return new DirectoryInfo(PathRules.Expand(text[..(separator + 1)])).EnumerateFileSystemInfos()
                    .Where(entry => entry is DirectoryInfo || includeFile(entry.Name))
                    .Where(entry => entry.Name.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase) && entry.Name != prefix)
                    .Where(entry => prefix.Length > 0 || !entry.Name.StartsWith('.'))
                    .OrderBy(entry => entry.Name, NaturalStringComparer.Instance)
                    .Take(MaxSuggestions)
                    .Select(entry => new Suggestion(CountGraphemes(prefix), entry is DirectoryInfo ? entry.Name + Path.DirectorySeparatorChar : entry.Name, entry.Name))
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return [];
            }
        }

        // 目录名可以包含空格和标点，只有路径分隔符才结束当前词。
        public bool IsWordChar(string text)
            => text.Length > 0 && text[0] != Path.DirectorySeparatorChar && text[0] != Path.AltDirectorySeparatorChar;

        private static int CountGraphemes(string text) => GraphemeHelper.GetGraphemeCount(text);
    }
}
