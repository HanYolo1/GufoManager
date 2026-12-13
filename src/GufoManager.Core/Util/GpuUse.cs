using System.Management;
using System.Text.RegularExpressions;

namespace GufoManager.Core.Util;

/// <summary>Another program on the GPU: its name, how busy it keeps the GPU (0-100%) and the GPU memory it holds.</summary>
public sealed record GpuUser(string Name, double Percent, long Bytes);

/// <summary>
/// 0.39.0: how busy each process keeps the GPU, from Windows' "GPU Engine" counters, so the Server page can say which
/// other programs compete with the servers. Answers are limited by memory bandwidth, which every GPU user shares.
/// </summary>
public static partial class GpuUse
{
    /// <summary>Programs that are part of Windows' desktop and always use the GPU a little; not worth naming.</summary>
    private static readonly HashSet<string> Desktop = new(StringComparer.OrdinalIgnoreCase) { "dwm", "csrss", "System", "Idle", "explorer" };

    /// <summary>Busy share per process id; empty when the counters can't be read. The first reading after start is 0.</summary>
    public static Dictionary<int, double> ByProcess()
    {
        var rows = new List<(string Name, double Percent)>();
        try
        {
            using var q = new ManagementObjectSearcher("SELECT Name, UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine");
            foreach (ManagementObject o in q.Get())
                using (o) rows.Add((o["Name"] as string ?? "", Convert.ToDouble(o["UtilizationPercentage"] ?? 0.0, CultureInfo.InvariantCulture)));
        }
        catch (ManagementException) { }
        catch (System.Runtime.InteropServices.COMException) { }
        catch (UnauthorizedAccessException) { }
        return Sum(rows);
    }

    /// <summary>
    /// Per process: the busiest kind of engine (3D, Compute...), adding up that kind's engines
    /// ("pid_7048_luid_0x..._phys_0_eng_0_engtype_3D"), at most 100%.
    /// </summary>
    public static Dictionary<int, double> Sum(IEnumerable<(string Name, double Percent)> rows)
    {
        var byKind = new Dictionary<(int, string), double>();
        foreach (var (name, pct) in rows)
        {
            var m = EngineRegex().Match(name);
            if (!m.Success || pct <= 0) continue;
            var key = (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m.Groups[2].Value.ToLowerInvariant());
            byKind[key] = byKind.GetValueOrDefault(key) + pct;
        }
        return byKind.GroupBy(k => k.Key.Item1).ToDictionary(g => g.Key, g => Math.Min(100, g.Max(x => x.Value)));
    }

    /// <summary>
    /// The other programs worth naming: busy at least 5% of the time or holding at least 1 GB, leaving out the
    /// servers' own processes and Windows' desktop. One line per program name, busiest first.
    /// </summary>
    public static List<GpuUser> Others(IReadOnlyDictionary<int, double> use, IReadOnlyDictionary<int, long> memory,
        ISet<int> exclude, Func<int, string?> name)
    {
        var users = new Dictionary<string, (double Pct, long Bytes)>(StringComparer.OrdinalIgnoreCase);
        foreach (var pid in use.Keys.Union(memory.Keys))
        {
            if (exclude.Contains(pid)) continue;
            var pct = use.GetValueOrDefault(pid);
            var bytes = memory.GetValueOrDefault(pid);
            if (pct < 5 && bytes < 1L << 30) continue;
            if (name(pid) is not { Length: > 0 } n || Desktop.Contains(n)) continue;
            var u = users.GetValueOrDefault(n);
            users[n] = (Math.Min(100, u.Pct + pct), u.Bytes + bytes);
        }
        return users.Select(kv => new GpuUser(kv.Key, kv.Value.Pct, kv.Value.Bytes))
            .OrderByDescending(u => u.Percent).ThenByDescending(u => u.Bytes).ToList();
    }

    /// <summary>"Also using the GPU: llama-server 61% · 57.3 GB, Firefox 6%. While they're busy, the servers answer more slowly."</summary>
    public static string Describe(IReadOnlyList<GpuUser> others)
    {
        if (others.Count == 0) return "";
        static string One(GpuUser u) => u.Name + " " + string.Join(" · ", new[]
        {
            u.Percent >= 1 ? $"{u.Percent:N0}%" : null,
            u.Bytes >= 1L << 30 ? MemoryPlan.Gb(u.Bytes) : null,
        }.Where(x => x is not null));
        var text = "Also using the GPU: " + string.Join(", ", others.Take(4).Select(One)) + (others.Count > 4 ? $" and {others.Count - 4} more" : "") + ".";
        if (others.Any(u => u.Percent >= 20)) text += " While they're busy, the servers answer more slowly.";
        return text;
    }

    [GeneratedRegex(@"^pid_(\d+)_.*_engtype_(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex EngineRegex();
}
