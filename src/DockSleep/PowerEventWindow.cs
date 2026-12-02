using DockSleep.Interop;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DockSleep
{
    /// <summary>
    /// Hidden top-level window that receives lid, AC, power-plan, display and suspend/resume notifications.
    /// (A message-only window would miss broadcasts like WM_DISPLAYCHANGE.)
    /// </summary>
    internal sealed class PowerEventWindow : NativeWindow, IDisposable
    {
        readonly List<IntPtr> _registrations = new List<IntPtr>();

        public event Action<bool> LidChanged;            // true = open
        public event Action<bool> AcPowerChanged;        // true = on AC
        public event Action<Guid> ActivePlanChanged;
        public event Action<bool> ConsoleDisplayChanged; // true = on
        public event Action DisplaysOrDevicesChanged;
        public event Action Suspending;
        public event Action Resumed;

        public PowerEventWindow()
        {
            CreateHandle(new CreateParams { Caption = "DockSleep power events" });
        }

        /// <summary>Windows replies to each registration with the current value, so the lid state arrives right after this.</summary>
        public void Register()
        {
            foreach (var setting in new[]
            {
                Native.GUID_LIDSWITCH_STATE_CHANGE,
                Native.GUID_ACDC_POWER_SOURCE,
                Native.GUID_ACTIVE_POWERSCHEME,
                Native.GUID_CONSOLE_DISPLAY_STATE
            })
            {
                var guid = setting;
                var h = Native.RegisterPowerSettingNotification(Handle, ref guid, Native.DEVICE_NOTIFY_WINDOW_HANDLE);
                if (h == IntPtr.Zero) { Log.Write($"RegisterPowerSettingNotification({guid}) failed: {Marshal.GetLastWin32Error()}"); }
                else { _registrations.Add(h); }
            }
        }

        protected override void WndProc(ref Message m)
        {
            try { handle(ref m); }
            catch (Exception ex) { Log.Write($"Error handling message 0x{m.Msg:X}: {ex}"); }

            base.WndProc(ref m);
        }

        void handle(ref Message m)
        {
            switch (m.Msg)
            {
                case Native.WM_POWERBROADCAST:
                    switch ((int)m.WParam.ToInt64())
                    {
                        case Native.PBT_POWERSETTINGCHANGE: onPowerSetting(m.LParam); break;
                        case Native.PBT_APMSUSPEND: Suspending?.Invoke(); break;
                        case Native.PBT_APMRESUMEAUTOMATIC:
                        case Native.PBT_APMRESUMESUSPEND: Resumed?.Invoke(); break;
                    }
                    break;

                case Native.WM_DISPLAYCHANGE:
                    DisplaysOrDevicesChanged?.Invoke();
                    break;

                case Native.WM_DEVICECHANGE:
                    if ((int)m.WParam.ToInt64() == Native.DBT_DEVNODES_CHANGED) { DisplaysOrDevicesChanged?.Invoke(); }
                    break;
            }
        }

        void onPowerSetting(IntPtr setting)
        {
            var guid = Marshal.PtrToStructure<Guid>(setting);
            var data = setting + Native.POWERBROADCAST_SETTING_DATA_OFFSET;

            if (guid == Native.GUID_LIDSWITCH_STATE_CHANGE) { LidChanged?.Invoke(Marshal.ReadInt32(data) != 0); }
            else if (guid == Native.GUID_ACDC_POWER_SOURCE) { AcPowerChanged?.Invoke(Marshal.ReadInt32(data) == 0); }
            else if (guid == Native.GUID_ACTIVE_POWERSCHEME) { ActivePlanChanged?.Invoke(Marshal.PtrToStructure<Guid>(data)); }
            else if (guid == Native.GUID_CONSOLE_DISPLAY_STATE) { ConsoleDisplayChanged?.Invoke(Marshal.ReadInt32(data) == 1); }
        }

        public void Dispose()
        {
            foreach (var h in _registrations) { Native.UnregisterPowerSettingNotification(h); }
            _registrations.Clear();
            DestroyHandle();
        }
    }
}
