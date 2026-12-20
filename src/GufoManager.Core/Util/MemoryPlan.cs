namespace GufoManager.Core.Util;

/// <summary>A server's share of the GPU's memory.</summary>
public sealed record MemoryUse(string Name, long Bytes);

/// <summary>How much GPU memory starting a model is expected to take, and where the number comes from.</summary>
public sealed record MemoryEstimate(long Bytes, bool Measured, string? Note = null)
{
    public string Source => Note ?? (Measured
        ? "measured on this PC when it last ran"
        : "the size of its model files; the context and sessions add more");
}

/// <summary>
/// The GPU memory planner: what's in use (Gufo servers, other programs), what's free, and whether a start
/// would pass the warning threshold. Used and per-server numbers come from Windows' GPU counters; the total
/// from Gufo's load line (Windows doesn't report it for this GPU).
/// </summary>
public sealed class MemoryPlan
{
    public const int MinWarnPercent = 50, MaxWarnPercent = 99, DefaultWarnPercent = 90;

    public long Total { get; }
    public long Used { get; }
    public IReadOnlyList<MemoryUse> Servers { get; }
    public int WarnPercent { get; }

    public MemoryPlan(long total, long used, IEnumerable<MemoryUse> servers, int warnPercent)
    {
        Total = Math.Max(0, total);
        Used = Math.Max(0, used);
        Servers = servers.Where(s => s.Bytes > 0).OrderByDescending(s => s.Bytes).ToList();
        WarnPercent = ClampWarn(warnPercent);
    }

    /// <summary>GPU memory in GB as Task Manager and Gufo's log count it (1 GB = 1024 MiB), e.g. "39.3 GB".</summary>
    public static string Gb(double bytes) => $"{bytes / 1073741824.0:0.0} GB";

    public static int ClampWarn(int percent) => Math.Clamp(percent, MinWarnPercent, MaxWarnPercent);

    public long ServersBytes => Servers.Sum(s => s.Bytes);
    /// <summary>Everything on the GPU that isn't a Gufo server (the desktop, browsers, games...).</summary>
    public long Other => Math.Max(0, Used - ServersBytes);
    public long Free => Math.Max(0, Total - Math.Max(Used, ServersBytes));
    public double Percent => Total > 0 ? Math.Max(Used, ServersBytes) * 100.0 / Total : 0;
    public bool OverWarning => Total > 0 && Percent >= WarnPercent;

    /// <summary>A share of the total, 0 to 1, for drawing the bar.</summary>
    public double Fraction(long bytes) => Total > 0 ? Math.Clamp(bytes / (double)Total, 0, 1) : 0;
    public double WarnFraction => WarnPercent / 100.0;

    /// <summary>"GPU memory 42.5 of 118.5 GB (36%)".</summary>
    public string Summary => $"GPU memory {Gb(Math.Max(Used, ServersBytes))} of {Gb(Total)} ({Percent:0}%)";

    /// <summary>"Text server 39.3 GB, other programs 3.2 GB, 76.0 GB free".</summary>
    public string Breakdown
    {
        get
        {
            var parts = Servers.Select(s => $"{s.Name} {Gb(s.Bytes)}").ToList();
            if (Other >= 100_000_000) parts.Add($"other programs {Gb(Other)}");
            parts.Add(Free > 0 ? $"{Gb(Free)} free" : "nothing free");
            return string.Join(", ", parts);
        }
    }

    /// <summary>
    /// Ideas: what the bar says while a "Ready to run" row is pointed at: "Running Coder adds about 18.0 GB:
    /// 41.2 GB would stay free", or how short it falls.
    /// </summary>
    public string PreviewLine(string name, long bytes)
    {
        if (Total <= 0 || bytes <= 0) return "";
        var left = Free - bytes;
        if (left >= 0)
            return $"Running {name} adds about {Gb(bytes)}: {Gb(left)} would stay free" + (PercentAfter(bytes) >= WarnPercent ? $", past your {WarnPercent}% warning" : "");
        return bytes > Total ? $"{name} needs about {Gb(bytes)}, more than this GPU has"
            : $"{name} needs about {Gb(bytes)}; only {Gb(Free)} is free";
    }

    /// <summary>The part of the bar a preview takes: what fits in the free part (the rest is said in words).</summary>
    public double PreviewFraction(long bytes) => Fraction(Math.Min(Math.Max(0, bytes), Free));

    /// <summary>Use after a start, in percent of the total (0 when the total isn't known).</summary>
    public double PercentAfter(long extra) => Total > 0 ? (Math.Max(Used, ServersBytes) + Math.Max(0, extra)) * 100.0 / Total : 0;

    /// <summary>
    /// The question before a start that would take GPU memory past the warning, or null when it fits (or
    /// nothing is known to estimate with).
    /// </summary>
    public string? StartWarning(string what, MemoryEstimate? estimate)
    {
        if (estimate is null || estimate.Bytes <= 0 || Total <= 0) return null;
        var after = PercentAfter(estimate.Bytes);
        if (after < WarnPercent) return null;
        var past = after > 100 ? "more than this GPU has" : $"about {after:0}% of {Gb(Total)}";
        return $"Starting {what} needs about {Gb(estimate.Bytes)} of GPU memory ({estimate.Source}). " +
               $"That would bring GPU memory to {past}, past your {WarnPercent}% warning.\n\n" +
               $"In use now: {Breakdown}.\n\n" +
               "Without enough memory the server may fail to load, or Windows and other programs slow down. Start anyway?";
    }

    /// <summary>
    /// What a model is expected to take: what it used here last time if known (kept apart from Gufo's
    /// numbers), else the size of its model files. Null when neither is known.
    /// </summary>
    public static MemoryEstimate? Estimate(string model, IReadOnlyDictionary<string, long>? measured, long? fileBytes, bool streams = false)
    {
        // 0.60.2: a model Gufo streams from the SSD fills what's free with its expert cache, so neither its files nor
        // what it took last time (the memory free then) say what it needs: no estimate, so no warning from either.
        if (streams) return null;
        if (measured is not null && measured.TryGetValue(model.Trim(), out var m) && m > 0) return new MemoryEstimate(m, true);
        return fileBytes is > 0 ? new MemoryEstimate(fileBytes.Value, false) : null;
    }

    /// <summary>
    /// A line for the download question: how the largest model compares with the GPU. Information only:
    /// downloading doesn't use GPU memory.
    /// </summary>
    public static string? FitLine(long total, long free, IEnumerable<(string Name, long Bytes)> models)
    {
        var largest = models.Where(m => m.Bytes > 0).OrderByDescending(m => m.Bytes).FirstOrDefault();
        if (total <= 0 || largest.Bytes <= 0) return null;
        var many = models.Count(m => m.Bytes > 0) > 1;
        var who = many ? $"The largest, {largest.Name}," : $"{largest.Name}";
        if (largest.Bytes > total)
            return $"{who} needs at least {Gb(largest.Bytes)} of GPU memory to run, more than this GPU's {Gb(total)}.";
        var fitsNow = largest.Bytes <= free
            ? $"{Gb(free)} is free now"
            : $"only {Gb(free)} is free now, so stop a server first";
        return $"{who} needs at least {Gb(largest.Bytes)} of GPU memory to run (this GPU has {Gb(total)}; {fitsNow}).";
    }
}

/// <summary>Whether to keep the PC awake, by the chosen mode.</summary>
public static class KeepAwakePolicy
{
    public static bool ShouldStayAwake(Settings.KeepAwakeMode mode, bool anyServerRunning, bool anyRequestOpen) => mode switch
    {
        Settings.KeepAwakeMode.WhileServing => anyServerRunning,
        Settings.KeepAwakeMode.WhileWorking => anyRequestOpen,
        _ => false,
    };

    public static string Describe(Settings.KeepAwakeMode mode) => mode switch
    {
        Settings.KeepAwakeMode.WhileWorking => "While a server is answering a request",
        Settings.KeepAwakeMode.WhileServing => "While any server is running",
        _ => "Never (Windows' own sleep settings apply)",
    };
}
