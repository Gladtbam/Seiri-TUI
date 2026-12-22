using SeiriTUI.Services;
using SeiriTUI.ViewModels;
using SeiriTUI.Views;
using System.Text;
using Terminal.Gui.App;

if (args is ["-h" or "--help"])
{
    Console.WriteLine("用法：seiri-tui [源目录]\n\n整理视频、字幕和外挂音轨的文件名。省略源目录时使用当前目录；指定时启动后自动扫描。");
    return 0;
}
if (args is ["-v" or "--version"])
{
    Console.WriteLine(Dialogs.Version);
    return 0;
}

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

var viewModel = new MainViewModel(new FileTransferService(), MediaProbe.Detect());
if (args.Length > 0) viewModel.SourceDirectory = PathRules.Expand(args[0]);

// 按相反顺序释放：先关闭界面，再由 TerminalInput 收尾并恢复终端设置。
using var terminal = new TerminalInput();
using var app = Application.Create().Init();
using var window = new MainWindow(viewModel);
// 扫描要在主循环启动后进行，这样媒体信息读取的后续步骤才会回到界面线程。
if (args.Length > 0) app.Invoke(viewModel.Scan);
app.Run(window);
return 0;
