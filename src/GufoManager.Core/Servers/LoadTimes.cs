namespace GufoManager.Core.Servers;

/// <summary>
/// Ideas: load times for setups that never ran here, estimated from the ones that did. Loading is mostly reading the
/// model's files, so a setup takes about as long per GB as the measured ones did on this PC.
/// </summary>
public static class LoadTimes
{
    private const double GiB = 1073741824.0;

    /// <summary>Seconds per GB over the setups measured here (their file sizes known), or null when none were.</summary>
    public static double? SecondsPerGb(IEnumerable<(long Bytes, int Seconds)> measured)
    {
        var m = measured.Where(x => x.Bytes > 0 && x.Seconds > 0).ToList();
        if (m.Count == 0) return null;
        return m.Sum(x => (double)x.Seconds) / (m.Sum(x => (double)x.Bytes) / GiB);
    }

    /// <summary>One setup: its measured seconds, else the estimate from its size (0 when neither is known).</summary>
    public static (int Seconds, bool Estimated) One(long bytes, int measuredSeconds, double? secondsPerGb)
    {
        if (measuredSeconds > 0) return (measuredSeconds, false);
        if (secondsPerGb is { } r && bytes > 0) return ((int)Math.Max(1, Math.Round(bytes / GiB * r)), true);
        return (0, false);
    }

    /// <summary>Setups loaded one after another: the sum; estimated when any part is. 0 when a part is unknown.</summary>
    public static (int Seconds, bool Estimated) Sum(IEnumerable<(long Bytes, int Seconds)> setups, double? secondsPerGb)
    {
        int total = 0; bool est = false;
        foreach (var s in setups)
        {
            var (secs, e) = One(s.Bytes, s.Seconds, secondsPerGb);
            if (secs <= 0) return (0, false);
            total += secs; est |= e;
        }
        return (total, est);
    }

    /// <summary>"Loads in about 40 s", "Loads in about 2 min"; "roughly" for an estimate; "" for 0.</summary>
    public static string Text(int seconds, bool estimated = false)
    {
        if (seconds <= 0) return "";
        var about = estimated ? "roughly" : "about";
        return seconds < 90 ? $"Loads in {about} {Math.Max(5, (seconds + 4) / 5 * 5)} s" : $"Loads in {about} {(seconds + 30) / 60} min";
    }
}
