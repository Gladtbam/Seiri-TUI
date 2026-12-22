using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace SeiriTUI.Views.Controls;

/// <summary>在固定选项间循环切换：回车、空格或单击选下一个，右键选上一个，滚轮双向切换。</summary>
public sealed class ChoiceButton : Button
{
    /// <summary>未指定，由下一级参数决定。</summary>
    public const string Automatic = "自动";

    private readonly string[] _options;
    private string? _choice;

    public ChoiceButton(string[] options)
    {
        _options = options;
        NoDecorations = true;
        NoPadding = true;
        ShadowStyle = null;
        TextAlignment = Alignment.Start;
        Text = Automatic;
        Accepted += (_, _) => Move(1);
    }

    /// <summary>用户改变选择时触发；通过代码设置 <see cref="Choice"/> 不会触发。</summary>
    public event Action<string?>? ChoiceChanged;

    /// <summary>当前选项，null 表示自动。可以是列表以外的值。</summary>
    public string? Choice
    {
        get => _choice;
        set
        {
            _choice = value;
            Text = value ?? Automatic;
        }
    }

    private void Move(int step)
    {
        // 0 表示自动，其余依次对应各选项。
        int count = _options.Length + 1;
        int index = (Array.IndexOf(_options, _choice) + 1 + step + count) % count;
        Choice = index == 0 ? null : _options[index - 1];
        ChoiceChanged?.Invoke(_choice);
    }

    protected override bool OnMouseEvent(Mouse mouse)
    {
        int step = mouse.Flags.HasFlag(MouseFlags.WheeledDown) ? 1
            : mouse.Flags.HasFlag(MouseFlags.WheeledUp) || mouse.Flags.HasFlag(MouseFlags.RightButtonClicked) ? -1
            : 0;
        if (step == 0) return base.OnMouseEvent(mouse);
        Move(step);
        return true;
    }

    // 外观与文本框一致，表明它是可以修改的字段。
    protected override bool OnGettingAttributeForRole(in Terminal.Gui.Drawing.VisualRole role, ref Terminal.Gui.Drawing.Attribute currentAttribute)
    {
        if (role is not (Terminal.Gui.Drawing.VisualRole.Normal or Terminal.Gui.Drawing.VisualRole.HotNormal) || !Enabled)
            return base.OnGettingAttributeForRole(role, ref currentAttribute);
        currentAttribute = Theme.Main.Editable;
        return true;
    }
}
