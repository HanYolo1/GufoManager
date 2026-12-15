namespace GufoManager.Core.Util;

/// <summary>
/// Intervals measured with the wall clock: when the clock goes back (daylight saving ends, or it's set by hand),
/// "now - last" is negative for a while. Counting that as elapsed keeps throttled checks (profile rules, scheduled
/// updates, keep-awake, the GPU-memory snapshot) from stalling for an hour. Deadlines use a Stopwatch instead.
/// </summary>
public static class Clock
{
    /// <summary>True when at least <paramref name="every"/> has passed since <paramref name="last"/>, or the clock went back since.</summary>
    public static bool Due(DateTime last, DateTime now, TimeSpan every) => now < last || now - last >= every;
}
