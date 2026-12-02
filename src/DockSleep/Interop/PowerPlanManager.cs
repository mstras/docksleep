using DockSleep.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace DockSleep.Interop
{
    /// <summary>
    /// Temporarily overrides power-plan values on the active plan:
    ///  * Buttons → Lid close action = "Do nothing" while docked
    ///  * Sleep → Hibernate after = Never, while the app runs (optional), so a sleeping laptop stays in
    ///    standby and docking can still wake it
    /// Originals are saved in settings before the first change, so they survive a crash, and are put back on exit.
    /// </summary>
    internal sealed class PowerPlanManager
    {
        static readonly Guid SUB_SLEEP = new Guid("238c9fa8-0aad-41ed-83f4-97be242c8f20");
        static readonly Guid HIBERNATE_AFTER = new Guid("9d7815a6-7ee4-497e-8888-515a05f02364"); // seconds, 0 = never

        readonly AppSettings _settings;
        readonly Override _lid;
        readonly Override _hibernate;
        Guid _lastScheme;

        public PowerPlanManager(AppSettings settings)
        {
            _settings = settings;
            _lid = new Override("Lid close action", Native.GUID_SUBGROUP_BUTTONS, Native.GUID_LIDACTION, 0,
                settings.SavedLidActions, LidActionName);
            _hibernate = new Override("Hibernate after", SUB_SLEEP, HIBERNATE_AFTER, 0,
                settings.SavedHibernateAfter, HibernateAfterName);

            try { _lastScheme = GetActiveScheme(); }
            catch (Exception ex) { Log.Write($"Could not read active power plan: {ex.Message}"); }
        }

        public LidPolicy CurrentLidPolicy { get; private set; } = LidPolicy.Unchanged;

        // ------------------------------------------------------------------ lid

        public void ApplyLid(LidPolicy policy)
        {
            if (policy == LidPolicy.Unchanged) { return; }

            var scheme = GetActiveScheme();
            bool changed = policy == LidPolicy.DoNothing ? _lid.Enforce(scheme) : _lid.Restore(scheme);
            if (changed) { activate(scheme); _settings.Save(); }
            CurrentLidPolicy = policy;
        }

        // ------------------------------------------------------------------ hibernate after

        /// <summary>Applies the "never hibernate on a timer" setting to the active plan according to the setting.</summary>
        public void ApplyHibernateOverride()
        {
            var scheme = GetActiveScheme();
            bool changed = _settings.DisableHibernateTimer ? _hibernate.Enforce(scheme) : _hibernate.Restore(scheme);
            if (changed) { activate(scheme); _settings.Save(); }
        }

        // ------------------------------------------------------------------ plan switches / exit

        /// <summary>The user (or PowerSwitcher) changed plans: put the old plan back, then apply ours to the new one.</summary>
        public void OnActiveSchemeChanged(LidPolicy desiredLid)
        {
            var now = GetActiveScheme();
            if (now == _lastScheme) { return; }

            _lid.Restore(_lastScheme);
            _hibernate.Restore(_lastScheme);
            _settings.Save();
            _lastScheme = now;
            Log.Write($"Active power plan changed to {now}");

            var lid = desiredLid != LidPolicy.Unchanged ? desiredLid
                    : CurrentLidPolicy == LidPolicy.DoNothing ? LidPolicy.DoNothing
                    : LidPolicy.Unchanged;
            ApplyLid(lid);
            ApplyHibernateOverride();
        }

        /// <summary>Puts every plan we touched back the way it was. Called on exit.</summary>
        public void RestoreAll()
        {
            var active = GetActiveScheme();
            bool activeChanged = false;

            foreach (var o in new[] { _lid, _hibernate })
            {
                foreach (var scheme in o.SavedSchemes())
                {
                    if (o.Restore(scheme) && scheme == active) { activeChanged = true; }
                }
            }

            if (activeChanged) { activate(active); }
            _settings.Save();
            CurrentLidPolicy = LidPolicy.Original;
        }

        // ------------------------------------------------------------------ helpers

        public static Guid GetActiveScheme()
        {
            check(Native.PowerGetActiveScheme(IntPtr.Zero, out IntPtr ptr), nameof(Native.PowerGetActiveScheme));
            try { return Marshal.PtrToStructure<Guid>(ptr); }
            finally { Native.LocalFree(ptr); }
        }

        public static (uint Ac, uint Dc) ReadLidAction(Guid scheme) => read(scheme, Native.GUID_SUBGROUP_BUTTONS, Native.GUID_LIDACTION);
        public static (uint Ac, uint Dc) ReadHibernateAfter(Guid scheme) => read(scheme, SUB_SLEEP, HIBERNATE_AFTER);

        public static string LidActionName(uint value) => value switch
        {
            0 => "Do nothing",
            1 => "Sleep",
            2 => "Hibernate",
            3 => "Shut down",
            _ => value.ToString()
        };

        public static string HibernateAfterName(uint seconds) =>
            seconds == 0 ? "Never" : seconds % 60 == 0 ? $"{seconds / 60} min" : $"{seconds} s";

        static (uint Ac, uint Dc) read(Guid scheme, Guid subgroup, Guid setting)
        {
            check(Native.PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref subgroup, ref setting, out uint ac), nameof(Native.PowerReadACValueIndex));
            check(Native.PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref subgroup, ref setting, out uint dc), nameof(Native.PowerReadDCValueIndex));
            return (ac, dc);
        }

        static void write(Guid scheme, Guid subgroup, Guid setting, uint ac, uint dc)
        {
            check(Native.PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref subgroup, ref setting, ac), nameof(Native.PowerWriteACValueIndex));
            check(Native.PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref subgroup, ref setting, dc), nameof(Native.PowerWriteDCValueIndex));
        }

        /// <summary>Values written to the active plan only take effect once it's re-applied.</summary>
        static void activate(Guid scheme)
        {
            check(Native.PowerSetActiveScheme(IntPtr.Zero, ref scheme), nameof(Native.PowerSetActiveScheme));
        }

        static void check(uint err, string fn)
        {
            if (err != Native.ERROR_SUCCESS) { throw new InvalidOperationException($"{fn} failed with error {err}"); }
        }

        /// <summary>One plan value we can force to a fixed AC/DC value and later put back.</summary>
        sealed class Override
        {
            readonly string _name;
            readonly Guid _subgroup, _setting;
            readonly uint _value;
            readonly Dictionary<string, SavedPlanValue> _saved;
            readonly Func<uint, string> _describe;

            public Override(string name, Guid subgroup, Guid setting, uint value,
                Dictionary<string, SavedPlanValue> saved, Func<uint, string> describe)
            {
                _name = name; _subgroup = subgroup; _setting = setting; _value = value; _saved = saved; _describe = describe;
            }

            public IEnumerable<Guid> SavedSchemes() =>
                _saved.Keys.Select(k => Guid.TryParse(k, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();

            /// <summary>Saves the original (once) and writes our value. True if the plan changed.</summary>
            public bool Enforce(Guid scheme)
            {
                var key = scheme.ToString();
                var current = read(scheme, _subgroup, _setting);
                if (!_saved.ContainsKey(key)) { _saved[key] = new SavedPlanValue { Ac = current.Ac, Dc = current.Dc }; }

                if (current.Ac == _value && current.Dc == _value) { return false; }
                write(scheme, _subgroup, _setting, _value, _value);
                Log.Write($"{_name} -> {_describe(_value)} (plan {scheme}, was plugged in={_describe(current.Ac)}, battery={_describe(current.Dc)})");
                return true;
            }

            /// <summary>Writes the saved original back, if we have one. True if the plan changed.</summary>
            public bool Restore(Guid scheme)
            {
                var key = scheme.ToString();
                if (!_saved.TryGetValue(key, out var saved)) { return false; }

                bool ok = true;
                try
                {
                    write(scheme, _subgroup, _setting, saved.Ac, saved.Dc);
                    Log.Write($"{_name} restored (plan {scheme}: plugged in={_describe(saved.Ac)}, battery={_describe(saved.Dc)})");
                }
                catch (Exception ex)
                {
                    ok = false;
                    Log.Write($"Could not restore {_name} on plan {scheme} (deleted?): {ex.Message}");
                }

                _saved.Remove(key);
                return ok;
            }
        }
    }
}
