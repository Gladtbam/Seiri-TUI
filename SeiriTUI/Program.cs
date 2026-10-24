using SeiriTUI.Views;
using Terminal.Gui.App;

namespace SeiriTUI
{
    internal class Program
    {
        static void Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Console.InputEncoding = System.Text.Encoding.UTF8;

            try
            {
                using var app = Application.Create().Init();
                using var mainWindow = new MainWindow();
                app.Run(mainWindow);
            }
            finally
            {
                // 在驱动释放后关闭鼠标追踪并恢复光标，避免 shell 中出现残留字符。
                Console.Write("\x1b[?1006l\x1b[?1003l\x1b[?1002l\x1b[?1000l\x1b[?25h");
            }
        }
    }
}
