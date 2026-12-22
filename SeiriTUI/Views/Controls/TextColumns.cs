using System.Text;
using Terminal.Gui.Drawing;
using Terminal.Gui.Text;

namespace SeiriTUI.Views.Controls;

/// <summary>按终端显示宽度截取文本，中日文字符占两列。</summary>
public static class TextColumns
{
    /// <summary>
    /// 取出从第 <paramref name="start"/> 列开始、宽度恰好为 <paramref name="width"/> 列的部分，不足时补空格。
    /// 边界落在全角字符中间时用空格代替，以保证后面的内容仍然对齐。
    /// </summary>
    public static string Slice(string text, int start, int width)
    {
        if (width <= 0) return "";
        var result = new StringBuilder();
        int column = 0, end = start + width, filled = 0;
        foreach (string grapheme in GraphemeHelper.GetGraphemes(text))
        {
            if (column >= end) break;
            int size = Math.Max(0, grapheme.GetColumns());
            int next = column + size;
            if (column >= start && next <= end)
            {
                result.Append(grapheme);
                filled += size;
            }
            else if (next > start)
            {
                int visible = Math.Min(next, end) - Math.Max(column, start);
                result.Append(' ', visible);
                filled += visible;
            }
            column = next;
        }
        return result.Append(' ', width - filled).ToString();
    }
}
