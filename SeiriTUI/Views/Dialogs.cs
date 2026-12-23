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
        string action = MainViewModel.NameOf(plan);
        // 最后一个按钮是默认按钮，直接回车即执行。
        return MessageBox.Query(app, $"确认{action}", Summarize(plan), wrapMessage: true, "取消", action) == 1;
    }

    public static string Summarize(TransferPlan plan)
    {
        var text = new StringBuilder();
        int packed = plan.Ready.Count(item => item.File.Archive is not null), loose = plan.Ready.Count - packed;
        string transfer = $"{MainViewModel.NameOf(plan.Mode)} {loose} 个文件", extract = $"从压缩包解压 {packed} 个字幕";
        text.AppendLine(packed == 0 ? $"{transfer}到" : loose == 0 ? $"{extract}到" : $"{transfer}，并{extract}到");
        text.AppendLine(plan.TargetRoot);
        if (plan.Rejected.Count > 0)
        {
            text.AppendLine();
            text.AppendLine($"跳过 {plan.Rejected.Count} 个：");
            foreach (var group in plan.Rejected.GroupBy(item => item.Reason)) text.AppendLine($"{group.Count()} 个{group.Key}");
        }
        var programs = plan.Ready.Select(item => item.File.Archive).Where(entry => entry?.Program is not null).DistinctBy(entry => entry!.ArchivePath).ToList();
        if (programs.Count > 0)
        {
            text.AppendLine();
            text.AppendLine($"注意：{Path.GetFileName(programs[0]!.ArchivePath)} 里有可执行文件 {programs[0]!.Program}，字幕包不应该有程序。只会解压字幕，请勿自己打开它");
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
            字幕模式会列出 zip、7z、rar 里的字幕，执行时解压，压缩包不变

            https://github.com/Gladtbam/Seiri-TUI
            """, wrapMessage: false, "关闭");
    }
}
