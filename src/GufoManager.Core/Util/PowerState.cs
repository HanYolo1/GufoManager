using System.Runtime.InteropServices;

namespace GufoManager.Core.Util;

/// <summary>"plugged in, best performance": the power source and Windows' power mode, saved with each speed measurement.</summary>
public static class PowerState
{
    // Windows' power mode slider (Settings > System > Power): its overlay scheme GUIDs.
    private static readonly Guid BestEfficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    private static readonly Guid BestPerformance = new("ded574b5-45a0-4f42-8737-46345c09c238");

    public static string Describe(bool? onBattery, Guid? overlay)
    {
        var source = onBattery switch { true => "on battery", false => "plugged in", null => null };
        string? mode = overlay is not { } g ? null
            : g == BestPerformance ? "best performance"
            : g == BestEfficiency ? "best power efficiency"
            : g == Guid.Empty ? "balanced"
            : null;
        return string.Join(", ", new[] { source, mode }.Where(s => s is not null));
    }

    /// <summary>True on battery, false plugged in, null when Windows can't tell. The one place this is read.</summary>
    public static bool? OnBattery()
    {
        try { return GetSystemPowerStatus(out var s) ? s.ACLineStatus switch { 0 => true, 1 => false, _ => null } : null; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    /// <summary>Now, on this PC ("" when Windows doesn't say).</summary>
    public static string Current()
    {
        bool? battery = OnBattery();
        Guid? overlay = null;
        try { if (PowerGetEffectiveOverlayScheme(out var g) == 0) overlay = g; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        return Describe(battery, overlay);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetEffectiveOverlayScheme(out Guid overlay);
}
