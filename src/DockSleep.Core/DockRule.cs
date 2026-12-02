namespace DockSleep.Core
{
    /// <summary>How "docked" is decided.</summary>
    public enum DockDetection
    {
        /// <summary>At least one external monitor is active (the default; this is what clamshell needs anyway).</summary>
        ExternalDisplay,
        /// <summary>The laptop is on AC power.</summary>
        AcPower,
        /// <summary>External monitor or AC power.</summary>
        ExternalDisplayOrAc,
        /// <summary>External monitor and AC power (stricter: a charger alone, or a portable monitor alone, isn't a dock).</summary>
        ExternalDisplayAndAc
    }

    public static class DockRule
    {
        public static bool IsDocked(DockDetection mode, bool hasExternalDisplay, bool onAcPower) => mode switch
        {
            DockDetection.AcPower => onAcPower,
            DockDetection.ExternalDisplayOrAc => hasExternalDisplay || onAcPower,
            DockDetection.ExternalDisplayAndAc => hasExternalDisplay && onAcPower,
            _ => hasExternalDisplay
        };
    }
}
