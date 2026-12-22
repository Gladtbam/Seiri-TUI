using SeiriTUI.ViewModels;
using System.Text;
using Terminal.Gui.Configuration;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace SeiriTUI.Views;

/// <summary>统一的配色与边框样式。只用 16 色，兼容没有真彩色的终端。</summary>
public static class Theme
{
    public static readonly Scheme Main = new()
    {
        Normal = new Attribute(Color.White, Color.Black),
        HotNormal = new Attribute(Color.White, Color.Black),
        Focus = new Attribute(Color.Black, Color.BrightCyan),
        HotFocus = new Attribute(Color.Black, Color.BrightCyan),
        Active = new Attribute(Color.White, Color.DarkGray),
        HotActive = new Attribute(Color.White, Color.DarkGray),
        Highlight = new Attribute(Color.BrightCyan, Color.Black),
        // 参数表格里上下两行输入框紧挨着，用下划线分隔。
        Editable = new Attribute(Color.White, Color.DarkGray, TextStyle.Underline),
        ReadOnly = new Attribute(Color.Gray, Color.Black),
        Disabled = new Attribute(Color.DarkGray, Color.Black)
    };

    /// <summary>次要文字：表头、行标签、识别结果。</summary>
    public static readonly Scheme Muted = new(Main)
    {
        Normal = new Attribute(Color.Gray, Color.Black),
        HotNormal = new Attribute(Color.Gray, Color.Black)
    };

    public static Color ColorOf(StatusLevel level) => level switch
    {
        StatusLevel.Success => Color.BrightGreen,
        StatusLevel.Warning => Color.BrightYellow,
        StatusLevel.Error => Color.BrightRed,
        _ => Color.Gray
    };

    public static Scheme ForStatus(StatusLevel level) => new(Main)
    {
        Normal = new Attribute(ColorOf(level), Color.Black),
        HotNormal = new Attribute(ColorOf(level), Color.Black)
    };

    /// <summary>按钮和复选框在创建时读取字形，必须在创建任何控件之前调用。使用 ASCII 以兼容各种终端字体。</summary>
    public static void ApplyGlyphs() => GlyphSettings.Current = GlyphSettings.Current with
    {
        LeftBracket = new Rune('['),
        RightBracket = new Rune(']'),
        LeftDefaultIndicator = new Rune('<'),
        RightDefaultIndicator = new Rune('>'),
        CheckStateChecked = new Rune('x'),
        CheckStateUnChecked = new Rune('-'),
        CheckStateNone = new Rune('?'),
        Selected = new Rune('*'),
        UnSelected = new Rune('o')
    };

    /// <summary>创建显示任意内容的标签。默认的 Label 会把 "_" 当作热键标记吞掉，文件名里的下划线就会消失。</summary>
    public static Label PlainLabel(string text = "", Scheme? scheme = null)
    {
        var label = new Label { HotKeySpecifier = new Rune('\uffff'), Text = text };
        if (scheme is not null) label.SetScheme(scheme);
        return label;
    }

    /// <summary>只保留顶部一条带标题的横线作为分区，比四周的边框节省空间。</summary>
    public static void AsSection(View view, string title)
    {
        view.CanFocus = true;
        view.BorderStyle = LineStyle.Single;
        view.Border.Thickness = new Thickness(0, 1, 0, 0);
        view.Title = title;
    }
}
