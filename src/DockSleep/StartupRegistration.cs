using Microsoft.Win32;
using System;

namespace DockSleep
{
    /// <summary>"Start with Windows" via HKCU\...\Run (no admin needed).</summary>
    internal static class StartupRegistration
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "DockSleep";

        static string Command => $"\"{Environment.ProcessPath}\"";

        public static bool IsEnabled
        {
            get
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string s && string.Equals(s, Command, StringComparison.OrdinalIgnoreCase);
            }
        }

        public static void Set(bool enabled)
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) { key.SetValue(ValueName, Command); }
            else { key.DeleteValue(ValueName, throwOnMissingValue: false); }
        }
    }
}
