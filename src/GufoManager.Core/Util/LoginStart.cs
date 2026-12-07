using System.Runtime.InteropServices;

namespace GufoManager.Core.Util;

/// <summary>
/// Starting servers when Gufo Manager starts with Windows: after a delay (so signing in isn't slowed down), and,
/// if the user asks, only on mains power (on battery they start once the PC is plugged in). A start by hand is
/// never held back.
/// </summary>
public static class LoginStart
{
    public const int DefaultDelaySeconds = 60;
    public const int MaxDelaySeconds = 600;
    public static readonly TimeSpan PowerCheckEvery = TimeSpan.FromSeconds(30);

    /// <summary>How long to wait before starting servers: none unless started with Windows; at most 10 minutes.</summary>
    public static TimeSpan Delay(bool atLogin, int delaySeconds) =>
        atLogin ? TimeSpan.FromSeconds(Math.Clamp(delaySeconds, 0, MaxDelaySeconds)) : TimeSpan.Zero;

    /// <summary>Whether servers have to wait for mains power now.</summary>
    public static bool WaitForPower(bool atLogin, bool onlyOnPower, bool? onPower) =>
        atLogin && onlyOnPower && onPower == false;

    /// <summary>True on mains power, false on battery, null when Windows can't tell (a desktop PC says "online").</summary>
    public static bool? OnMainsPower() =>
        GetSystemPowerStatus(out var s) ? s.ACLineStatus switch { 0 => false, 1 => true, _ => null } : null;

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
}
