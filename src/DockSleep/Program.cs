using System;
using System.Threading;
using System.Windows.Forms;

namespace DockSleep
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            using var mutex = new Mutex(true, @"Local\DockSleep-SingleInstance", out bool first);
            if (!first) { return; }

            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => Log.Write($"Unhandled UI exception: {e.Exception}");
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write($"Unhandled exception: {e.ExceptionObject}");

            using var context = new TrayContext();
            Application.Run(context);
        }
    }
}
