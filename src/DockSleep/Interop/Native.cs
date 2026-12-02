using System;
using System.Runtime.InteropServices;

namespace DockSleep.Interop
{
    /// <summary>Win32 declarations. Same powrprof.dll calls PowerSwitcher uses for reading/writing plan values.</summary>
    internal static class Native
    {
        // ---- Power settings (powrprof.dll) ----
        public static readonly Guid GUID_SUBGROUP_BUTTONS = new Guid("4f971e89-eebd-4455-a8de-9e59040e7347");
        public static readonly Guid GUID_LIDACTION = new Guid("5ca83367-6e45-459f-a27b-476b1d01c936");

        // Notifications for RegisterPowerSettingNotification
        public static readonly Guid GUID_LIDSWITCH_STATE_CHANGE = new Guid("ba3e0f4d-b817-4094-a2d1-d56379e6a0f3");
        public static readonly Guid GUID_ACDC_POWER_SOURCE = new Guid("5d3e9a59-e9d5-4b00-a6bd-ff34ff516548");
        public static readonly Guid GUID_ACTIVE_POWERSCHEME = new Guid("31f9f286-5084-42fe-b720-2b0264993763");
        public static readonly Guid GUID_CONSOLE_DISPLAY_STATE = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");

        public const uint ERROR_SUCCESS = 0;

        [DllImport("powrprof.dll")]
        public static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

        [DllImport("powrprof.dll")]
        public static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

        [DllImport("powrprof.dll")]
        public static extern uint PowerReadACValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid powerSettingGuid, out uint acValueIndex);

        [DllImport("powrprof.dll")]
        public static extern uint PowerReadDCValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid powerSettingGuid, out uint dcValueIndex);

        [DllImport("powrprof.dll")]
        public static extern uint PowerWriteACValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid powerSettingGuid, uint acValueIndex);

        [DllImport("powrprof.dll")]
        public static extern uint PowerWriteDCValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid powerSettingGuid, uint dcValueIndex);

        [DllImport("powrprof.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        public static extern bool SetSuspendState(
            [MarshalAs(UnmanagedType.U1)] bool hibernate,
            [MarshalAs(UnmanagedType.U1)] bool force,
            [MarshalAs(UnmanagedType.U1)] bool wakeupEventsDisabled);

        /// <summary>Fills a SYSTEM_POWER_CAPABILITIES; we pass an oversized byte buffer and read fields by offset.</summary>
        [DllImport("powrprof.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        public static extern bool GetPwrCapabilities([Out] byte[] capabilities);

        // SYSTEM_POWER_CAPABILITIES byte offsets (all BOOLEAN/BYTE fields at the start of the struct).
        public const int CAP_SystemS3 = 5;
        public const int CAP_SystemS4 = 6;
        public const int CAP_HiberFilePresent = 8;
        public const int CAP_AoAc = 20; // "Always on, always connected" = Modern Standby (S0 low power idle)

        [DllImport("kernel32.dll")]
        public static extern IntPtr LocalFree(IntPtr hMem);

        // ---- Notifications (user32.dll) ----
        public const int DEVICE_NOTIFY_WINDOW_HANDLE = 0;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid powerSettingGuid, int flags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnregisterPowerSettingNotification(IntPtr handle);

        public const int WM_POWERBROADCAST = 0x0218;
        public const int WM_DISPLAYCHANGE = 0x007E;
        public const int WM_DEVICECHANGE = 0x0219;
        public const int WM_SYSCOMMAND = 0x0112;
        public const int SC_MONITORPOWER = 0xF170;
        public const int DBT_DEVNODES_CHANGED = 0x0007;
        public const int PBT_APMSUSPEND = 0x0004;
        public const int PBT_APMRESUMESUSPEND = 0x0007;
        public const int PBT_APMRESUMEAUTOMATIC = 0x0012;
        public const int PBT_POWERSETTINGCHANGE = 0x8013;

        /// <summary>Offset of Data in POWERBROADCAST_SETTING (GUID + DWORD DataLength).</summary>
        public const int POWERBROADCAST_SETTING_DATA_OFFSET = 20;

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        // ---- AC power (kernel32.dll) ----
        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;      // 0 offline, 1 online, 255 unknown
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

        // ---- Display topology (user32.dll) ----
        public const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;
        public const int ERROR_INSUFFICIENT_BUFFER = 122;
        public const int PATH_INFO_SIZE = 72;  // sizeof(DISPLAYCONFIG_PATH_INFO)
        public const int MODE_INFO_SIZE = 64;  // sizeof(DISPLAYCONFIG_MODE_INFO)
        public const int PATH_TARGET_OUTPUT_TECH_OFFSET = 36;
        public const int PATH_TARGET_AVAILABLE_OFFSET = 60;

        [DllImport("user32.dll")]
        public static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

        [DllImport("user32.dll")]
        public static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, [Out] byte[] pathArray,
            ref uint numModeInfoArrayElements, [Out] byte[] modeInfoArray, IntPtr currentTopologyId);
    }
}
