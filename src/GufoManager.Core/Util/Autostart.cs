using Microsoft.Win32;

namespace GufoManager.Core.Util;

/// <summary>Starts Gufo Manager (in the tray) when the user logs in, through the per-user Run key.</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "GufoManager";
    public const string BackgroundFlag = "--background";

    public static bool IsEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(ValueName) is string;
    }

    /// <summary>Whether starting with Windows is on for this copy of Gufo Manager (not another one, such as a test copy).</summary>
    public static bool PointsTo(string exePath)
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(ValueName) is string v && v.Contains(exePath, StringComparison.OrdinalIgnoreCase);
    }

    public static void Set(bool enabled, string exePath)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) k.SetValue(ValueName, $"\"{exePath}\" {BackgroundFlag}");
        else k.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
