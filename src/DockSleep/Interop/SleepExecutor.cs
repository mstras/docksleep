using System;
using System.Runtime.InteropServices;

namespace DockSleep.Interop
{
    public enum SleepMethod
    {
        /// <summary>S3 sleep where the hardware has it; Modern Standby machines get a display-off request instead.</summary>
        Auto,
        Sleep,
        Hibernate
    }

    public enum SleepOutcome
    {
        Suspended,
        /// <summary>Modern Standby was requested by turning the display off; the caller may fall back to hibernate.</summary>
        StandbyRequested,
        Failed
    }

    internal static class SleepExecutor
    {
        public readonly struct Capabilities
        {
            public bool S3 { get; init; }
            public bool Hibernate { get; init; }
            public bool ModernStandby { get; init; }
            public override string ToString() => $"S3={S3}, Hibernate={Hibernate}, ModernStandby={ModernStandby}";
        }

        public static Capabilities GetCapabilities()
        {
            var buffer = new byte[256];
            if (!Native.GetPwrCapabilities(buffer)) { return default; }
            return new Capabilities
            {
                S3 = buffer[Native.CAP_SystemS3] != 0,
                Hibernate = buffer[Native.CAP_SystemS4] != 0 && buffer[Native.CAP_HiberFilePresent] != 0,
                ModernStandby = buffer[Native.CAP_AoAc] != 0
            };
        }

        /// <param name="hwnd">A window of ours, used to send the display-off command for Modern Standby.</param>
        public static SleepOutcome Sleep(SleepMethod method, IntPtr hwnd)
        {
            var caps = GetCapabilities();
            Log.Write($"Going to sleep: method={method}, {caps}");

            switch (method)
            {
                case SleepMethod.Hibernate:
                    return suspend(hibernate: true);

                case SleepMethod.Sleep:
                    return suspend(hibernate: false);

                default:
                    if (caps.S3 && !caps.ModernStandby)
                    {
                        var r = suspend(hibernate: false);
                        if (r == SleepOutcome.Suspended || !caps.Hibernate) { return r; }
                        return suspend(hibernate: true);
                    }
                    if (caps.ModernStandby)
                    {
                        // SetSuspendState can't enter Modern Standby; turning the console display off does.
                        Native.SendMessage(hwnd, Native.WM_SYSCOMMAND, (IntPtr)Native.SC_MONITORPOWER, (IntPtr)2);
                        return SleepOutcome.StandbyRequested;
                    }
                    return caps.Hibernate ? suspend(hibernate: true) : suspend(hibernate: false);
            }
        }

        static SleepOutcome suspend(bool hibernate)
        {
            // Blocks until the machine wakes up again when it succeeds.
            if (Native.SetSuspendState(hibernate, false, false)) { return SleepOutcome.Suspended; }
            Log.Write($"SetSuspendState(hibernate={hibernate}) failed: Win32 error {Marshal.GetLastWin32Error()}");
            return SleepOutcome.Failed;
        }
    }
}
