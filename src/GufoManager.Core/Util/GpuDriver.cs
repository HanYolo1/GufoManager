using Microsoft.Win32;

namespace GufoManager.Core.Util;

/// <summary>
/// 0.38.0: the AMD graphics driver in use, as Windows keeps it for the display adapter: AMD Software's version and the
/// driver's own ("26.11.2 (32.0.32029.2010)"). Saved with every speed measurement, so a slowdown after a driver
/// update can be told apart from one after a Gufo update.
/// </summary>
public static class GpuDriver
{
    private const string DisplayClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    /// <summary>The AMD driver, or null on a PC without one (or when Windows won't say).</summary>
    public static string? Current()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(DisplayClass);
            if (cls is null) return null;
            foreach (var name in cls.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)).Order(StringComparer.Ordinal))
            {
                using var k = cls.OpenSubKey(name);
                if (k is null) continue;
                var provider = k.GetValue("ProviderName") as string ?? "";
                var desc = k.GetValue("DriverDesc") as string ?? "";
                if (!provider.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase) && !desc.Contains("Radeon", StringComparison.OrdinalIgnoreCase)) continue;
                if (Describe(k.GetValue("RadeonSoftwareVersion") as string, k.GetValue("DriverVersion") as string) is { } d) return d;
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>"26.11.2 (32.0.32029.2010)"; the driver version alone when AMD Software's isn't known.</summary>
    public static string? Describe(string? software, string? driver)
    {
        driver = driver?.Trim(); software = software?.Trim();
        if (string.IsNullOrEmpty(driver)) return string.IsNullOrEmpty(software) ? null : software;
        return string.IsNullOrEmpty(software) ? driver : $"{software} ({driver})";
    }
}
