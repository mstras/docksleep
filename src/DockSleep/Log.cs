using System;
using System.IO;

namespace DockSleep
{
    /// <summary>Plain text log at %LOCALAPPDATA%\DockSleep\DockSleep.log (rolled at 1 MB).</summary>
    internal static class Log
    {
        static readonly object Gate = new object();

        public static string FilePath { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DockSleep", "DockSleep.log");

        public static void Write(string message)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    var info = new FileInfo(FilePath);
                    if (info.Exists && info.Length > 1_000_000)
                    {
                        File.Move(FilePath, FilePath + ".old", overwrite: true);
                    }
                    File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
                }
            }
            catch
            {
                // Logging must never take the app down.
            }
        }
    }
}
