namespace GufoManager.Core.Servers;

/// <summary>
/// "Stop after N minutes unused": a server is idle when nothing has been connected, and its log
/// hasn't changed, for that long since it started. Connections are only sampled every few
/// seconds, so the log (Gufo writes a line per request) catches short requests the sampling misses.
/// </summary>
public static class IdleStop
{
    public static readonly int[] Choices = { 0, 15, 30, 60, 120 };

    /// <summary>The last sign of use: start time, last connection seen, last log write (any may be unknown).</summary>
    public static DateTime? LastActivity(params DateTime?[] signs) =>
        signs.Where(s => s is not null).Select(s => s!.Value).DefaultIfEmpty().Max() is var m && m != default ? m : null;

    /// <summary>True when the server should be stopped now.</summary>
    public static bool Due(int minutes, DateTime now, bool connectedNow, params DateTime?[] signs) =>
        minutes > 0 && !connectedNow && LastActivity(signs) is { } last && now - last >= TimeSpan.FromMinutes(minutes);

    public static string Describe(int minutes) => minutes switch
    {
        0 => "Never",
        < 60 => $"After {minutes} min unused",
        60 => "After 1 hour unused",
        _ => $"After {minutes / 60} hours unused",
    };
}
