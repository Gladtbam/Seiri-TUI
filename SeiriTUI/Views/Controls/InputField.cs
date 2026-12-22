using Terminal.Gui.Drawing;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace SeiriTUI.Views.Controls;

/// <summary>获得焦点时整体变色的文本框。默认的文本框只靠光标表示焦点，在密集的表格里很难找到。</summary>
public class InputField : TextField
{
    protected override bool OnGettingAttributeForRole(in VisualRole role, ref Attribute currentAttribute)
    {
        if (!HasFocus || role is not (VisualRole.Editable or VisualRole.Active)) return base.OnGettingAttributeForRole(role, ref currentAttribute);
        // Active 用于选中的文字，需要与获得焦点的底色区分开。
        currentAttribute = role == VisualRole.Editable ? Theme.Main.Focus : new Attribute(Color.White, Color.Blue);
        return true;
    }
}
