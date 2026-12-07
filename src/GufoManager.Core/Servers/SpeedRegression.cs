namespace GufoManager.Core.Servers;

/// <summary>A clear slowdown: the measurement after a Gufo update against the last one before it.</summary>
public sealed record SpeedDrop(SpeedResult Before, SpeedResult After)
{
    /// <summary>The new speed as a share of the old one (0.8 = 20% slower).</summary>
    public double Share => After.TokensPerSecond / Before.TokensPerSecond;
}

/// <summary>
/// The speed check after a Gufo update: the same fixed speed test, compared only with a measurement of the same
/// setup (model, speed-up, context, sessions, power source) on another Gufo version, so a difference is Gufo's.
/// </summary>
public static class SpeedRegression
{
    /// <summary>Slower than this share of the last measurement is a clear slowdown (runs vary by a few percent).</summary>
    public const double ClearDrop = 0.85;

    public static bool SameSetup(SpeedResult a, SpeedResult b) =>
        a.Model == b.Model && a.MtpSource == b.MtpSource && a.Context == b.Context && a.Sessions == b.Sessions && a.Power == b.Power;

    /// <summary>The latest earlier measurement of the same setup with a different, known Gufo version.</summary>
    public static SpeedResult? Baseline(IEnumerable<SpeedResult> history, SpeedResult now) =>
        history.Where(r => r.Time < now.Time && SameSetup(r, now) && r.GufoVersion is not null && r.GufoVersion != now.GufoVersion && r.TokensPerSecond > 0)
            .OrderBy(r => r.Time).LastOrDefault();

    /// <summary>Whether a check is worth running: some earlier measurement of this model exists on another version.</summary>
    public static bool HasEarlier(IEnumerable<SpeedResult> history, string model, string? gufoVersion) =>
        history.Any(r => r.Model == model && r.GufoVersion is not null && r.GufoVersion != gufoVersion && r.TokensPerSecond > 0);

    public static SpeedDrop? Check(IEnumerable<SpeedResult> history, SpeedResult now) =>
        Baseline(history, now) is { } b && now.TokensPerSecond < b.TokensPerSecond * ClearDrop ? new SpeedDrop(b, now) : null;

    /// <summary>"Qwen4-35B-A3B is 23% slower after the Gufo update: 41.2 tokens/s with Gufo 0.41.0, 53.5 with 0.40.0 (5 Dec)."</summary>
    public static string Describe(SpeedDrop d) =>
        $"{d.After.Model} is {1 - d.Share:P0} slower after the Gufo update: {d.After.TokensPerSecond:N1} tokens/s with Gufo " +
        $"{d.After.GufoVersion}, {d.Before.TokensPerSecond:N1} with {d.Before.GufoVersion} ({d.Before.Time:d MMM}).";
}
