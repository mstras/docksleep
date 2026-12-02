using System;
using System.Collections.Generic;

namespace DockSleep.Interop
{
    /// <summary>Reads the facts "docked" is decided from: active external monitors and AC power.</summary>
    internal static class DockDetector
    {
        // DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY values that are the laptop's own panel, or not a real monitor.
        const uint OTHER = 0xFFFFFFFF;
        const uint LVDS = 6;
        const uint DISPLAYPORT_EMBEDDED = 11;
        const uint UDI_EMBEDDED = 13;
        const uint INDIRECT_VIRTUAL = 17;
        const uint INTERNAL = 0x80000000;

        public static int CountExternalDisplays() => CountExternalDisplays(out _);

        /// <summary>Active display paths whose target is a real external monitor (HDMI, DP, USB-C, DisplayLink…).</summary>
        public static int CountExternalDisplays(out string description)
        {
            var parts = new List<string>();
            int external = 0;

            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (Native.GetDisplayConfigBufferSizes(Native.QDC_ONLY_ACTIVE_PATHS, out uint numPaths, out uint numModes) != 0)
                {
                    description = "GetDisplayConfigBufferSizes failed";
                    return 0;
                }

                var paths = new byte[Math.Max(1, numPaths) * Native.PATH_INFO_SIZE];
                var modes = new byte[Math.Max(1, numModes) * Native.MODE_INFO_SIZE];

                int err = Native.QueryDisplayConfig(Native.QDC_ONLY_ACTIVE_PATHS, ref numPaths, paths, ref numModes, modes, IntPtr.Zero);
                if (err == Native.ERROR_INSUFFICIENT_BUFFER) { continue; } // topology changed between the two calls
                if (err != 0)
                {
                    description = $"QueryDisplayConfig error {err}";
                    return 0;
                }

                for (int i = 0; i < numPaths; i++)
                {
                    int baseOffset = i * Native.PATH_INFO_SIZE;
                    uint tech = BitConverter.ToUInt32(paths, baseOffset + Native.PATH_TARGET_OUTPUT_TECH_OFFSET);
                    bool available = BitConverter.ToInt32(paths, baseOffset + Native.PATH_TARGET_AVAILABLE_OFFSET) != 0;
                    bool isExternal = available && IsExternal(tech);
                    if (isExternal) { external++; }
                    parts.Add($"{TechName(tech)}{(isExternal ? "*" : "")}");
                }

                description = parts.Count == 0 ? "no active displays" : string.Join(", ", parts) + " (* = external)";
                return external;
            }

            description = "display topology kept changing";
            return 0;
        }

        public static bool IsOnAcPower()
        {
            return Native.GetSystemPowerStatus(out var status) && status.ACLineStatus == 1;
        }

        static bool IsExternal(uint tech) =>
            tech != OTHER && tech != LVDS && tech != DISPLAYPORT_EMBEDDED && tech != UDI_EMBEDDED &&
            tech != INDIRECT_VIRTUAL && tech != INTERNAL;

        static string TechName(uint tech) => tech switch
        {
            0 => "VGA",
            4 => "DVI",
            5 => "HDMI",
            6 => "LVDS",
            10 => "DisplayPort",
            11 => "eDP (built-in)",
            12 => "UDI",
            13 => "UDI (built-in)",
            15 => "Miracast",
            16 => "Indirect (e.g. DisplayLink)",
            17 => "Virtual",
            INTERNAL => "Built-in",
            OTHER => "Other",
            _ => $"Type {tech}"
        };
    }
}
