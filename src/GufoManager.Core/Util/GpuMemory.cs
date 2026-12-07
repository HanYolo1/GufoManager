using System.Management;
using System.Text.RegularExpressions;

namespace GufoManager.Core.Util;

/// <summary>GPU memory per process, from Windows' "GPU Process Memory" counters (dedicated + shared).</summary>
public static partial class GpuMemory
{
    /// <summary>Bytes in use by each process id; empty when the counters can't be read.</summary>
    public static Dictionary<int, long> ByProcess()
    {
        var rows = new List<(string Name, long Dedicated, long Shared)>();
        try
        {
            using var q = new ManagementObjectSearcher(
                "SELECT Name, DedicatedUsage, SharedUsage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory");
            foreach (ManagementObject o in q.Get())
                using (o) rows.Add((o["Name"] as string ?? "", Convert.ToInt64(o["DedicatedUsage"] ?? 0L, CultureInfo.InvariantCulture), Convert.ToInt64(o["SharedUsage"] ?? 0L, CultureInfo.InvariantCulture)));
        }
        catch (ManagementException) { }
        catch (System.Runtime.InteropServices.COMException) { }
        catch (UnauthorizedAccessException) { }
        return Sum(rows);
    }

    /// <summary>Adds up the rows per pid (one per GPU adapter and memory segment: "pid_7048_luid_0x..._phys_0").</summary>
    public static Dictionary<int, long> Sum(IEnumerable<(string Name, long Dedicated, long Shared)> rows)
    {
        var d = new Dictionary<int, long>();
        foreach (var (name, ded, sh) in rows)
        {
            var m = PidRegex().Match(name);
            if (!m.Success) continue;
            var pid = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            d[pid] = d.GetValueOrDefault(pid) + ded + sh;
        }
        return d;
    }

    /// <summary>
    /// Bytes in use on the main GPU (the adapter using the most memory), from Windows' "GPU Adapter Memory"
    /// counters; null when they can't be read.
    /// </summary>
    public static long? AdapterUsed()
    {
        var rows = new List<(string Name, long Dedicated, long Shared)>();
        try
        {
            using var q = new ManagementObjectSearcher(
                "SELECT Name, DedicatedUsage, SharedUsage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUAdapterMemory");
            foreach (ManagementObject o in q.Get())
                using (o) rows.Add((o["Name"] as string ?? "", Convert.ToInt64(o["DedicatedUsage"] ?? 0L, CultureInfo.InvariantCulture), Convert.ToInt64(o["SharedUsage"] ?? 0L, CultureInfo.InvariantCulture)));
        }
        catch (ManagementException) { }
        catch (System.Runtime.InteropServices.COMException) { }
        catch (UnauthorizedAccessException) { }
        return LargestAdapter(rows);
    }

    /// <summary>The adapter with the most memory in use (dedicated + shared); null with no rows.</summary>
    public static long? LargestAdapter(IEnumerable<(string Name, long Dedicated, long Shared)> rows)
    {
        long? best = null;
        foreach (var (_, ded, sh) in rows)
            if (best is null || ded + sh > best) best = ded + sh;
        return best;
    }

    [GeneratedRegex(@"^pid_(\d+)_")]
    private static partial Regex PidRegex();
}
