using SeiriTUI.Services;
using SeiriTUI.ViewModels;
using System.Reflection;
using System.Text;
using Terminal.Gui.App;
using Terminal.Gui.Views;

namespace SeiriTUI.Views;

/// <summary>确认与帮助对话框。</summary>
public static class Dialogs
{
    /// <summary>CI 打包时通过 -p:Version 写入的版本号。</summary>
    public static string Version { get; } =
        Assembly.GetExecutingAssembly().GetName().Version is { } version ? version.ToString(3) : "dev";

    public static bool Confirm(IApplication app, TransferPlan plan)
    {
        string action = MainViewModel.NameOf(plan.Mode);
        // 最后一个按钮是默认按钮，直接回车即执行。
        return MessageBox.Query(app, $"确认{action}", Summarize(plan), wrapMessage: true, "取消", action) == 1;
    }

    public static string Summarize(TransferPlan plan)
    {
        var text = new StringBuilder();
        text.AppendLine($"{MainViewModel.NameOf(plan.Mode)} {plan.Ready.Count} 个文件到");
        text.AppendLine(plan.TargetRoot);
        if (plan.Rejected.Count > 0)
        {
            text.AppendLine();
            text.AppendLine($"跳过 {plan.Rejected.Count} 个：");
            foreach (var group in plan.Rejected.GroupBy(item => item.Reason)) text.AppendLine($"{group.Count()} 个{group.Key}");
        }
        return text.ToString().TrimEnd();
    }

    public static void ShowHelp(IApplication app, string? probeTool)
    {
        string tool = probeTool is null
            ? "未检测到 ffprobe 或 mkvmerge，仅按文件名识别"
            : $"用 {probeTool} 读取真实的分辨率、编码、色深和声道";
        MessageBox.Query(app, $"Seiri-TUI {Version}", $"""
            Tab 切换焦点    上下 选择文件    左右 横向滚动
            空格 勾选    Ctrl+A 全选    Ctrl+U 全不选
            选项框：回车或滚轮切换
            F5 扫描    F6 移动    F7 复制    F8 硬链接
            Esc 停止当前操作    Ctrl+Q 退出

            媒体信息：{tool}

            https://github.com/Gladtbam/Seiri-TUI
            """, wrapMessage: false, "关闭");
    }
}
