using DockSleep.Core;
using DockSleep.Interop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DockSleep
{
    public sealed class SavedPlanValue
    {
        public uint Ac { get; set; }
        public uint Dc { get; set; }
    }

    /// <summary>Stored in %APPDATA%\DockSleep\settings.json.</summary>
    public sealed class AppSettings
    {
        public int DelayMinutes { get; set; } = 5;
        public DockDetection DockDetection { get; set; } = DockDetection.ExternalDisplay;
        public SleepMethod SleepMethod { get; set; } = SleepMethod.Auto;

        /// <summary>
        /// Modern Standby only: hibernate if the machine is still awake a few minutes after standby was requested.
        /// Off by default because a hibernated laptop won't wake when it's plugged back into the dock.
        /// </summary>
        public bool HibernateFallback { get; set; } = false;

        /// <summary>
        /// While the app runs, set the plan's "Hibernate after" to Never, so a sleeping laptop stays in standby and
        /// can still be woken by plugging into the dock. The original value is restored on exit.
        /// </summary>
        public bool DisableHibernateTimer { get; set; } = true;

        /// <summary>Lid-close actions as they were before we changed them, keyed by power plan GUID.</summary>
        public Dictionary<string, SavedPlanValue> SavedLidActions { get; set; } = new Dictionary<string, SavedPlanValue>();

        /// <summary>"Hibernate after" values (seconds) as they were before we changed them, keyed by power plan GUID.</summary>
        public Dictionary<string, SavedPlanValue> SavedHibernateAfter { get; set; } = new Dictionary<string, SavedPlanValue>();

        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DockSleep");
        static string FilePath => Path.Combine(Folder, "settings.json");

        static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new AppSettings();
                    s.SavedLidActions ??= new Dictionary<string, SavedPlanValue>();
                    s.SavedHibernateAfter ??= new Dictionary<string, SavedPlanValue>();
                    if (s.DelayMinutes < 1) { s.DelayMinutes = 1; }
                    return s;
                }
            }
            catch (Exception ex)
            {
                Log.Write($"Settings unreadable, using defaults: {ex.Message}");
            }
            return new AppSettings();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
                File.Move(tmp, FilePath, overwrite: true);
            }
            catch (Exception ex)
            {
                Log.Write($"Could not save settings: {ex.Message}");
            }
        }
    }
}
