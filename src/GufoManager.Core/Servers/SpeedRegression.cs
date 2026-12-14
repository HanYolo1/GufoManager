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

    /// <summary>
    /// The latest earlier measurement of the same setup with a different, known Gufo version, on the same AMD driver
    /// where both are known (0.38.0), so the difference is Gufo's.
    /// </summary>
    public static SpeedResult? Baseline(IEnumerable<SpeedResult> history, SpeedResult now) =>
        history.Where(r => r.Time < now.Time && SameSetup(r, now) && r.GufoVersion is not null && r.GufoVersion != now.GufoVersion && r.TokensPerSecond > 0
                           && (r.GpuDriver is null || now.GpuDriver is null || r.GpuDriver == now.GpuDriver))
            .OrderBy(r => r.Time).LastOrDefault();

    /// <summary>
    /// 0.38.0: after an AMD driver update, the latest earlier measurement of the same setup on the same Gufo version
    /// with the previous driver, so the difference is the driver's.
    /// </summary>
    public static SpeedResult? DriverBaseline(IEnumerable<SpeedResult> history, SpeedResult now, string previousDriver) =>
        history.Where(r => r.Time < now.Time && SameSetup(r, now) && r.GufoVersion == now.GufoVersion && r.GpuDriver == previousDriver && r.TokensPerSecond > 0)
            .OrderBy(r => r.Time).LastOrDefault();

    /// <summary>Whether a driver check is worth running: this model was measured on this Gufo with the previous driver.</summary>
    public static bool HasEarlierOnDriver(IEnumerable<SpeedResult> history, string model, string? gufoVersion, string previousDriver) =>
        history.Any(r => r.Model == model && r.GufoVersion == gufoVersion && r.GpuDriver == previousDriver && r.TokensPerSecond > 0);

    public static SpeedDrop? CheckDriver(IEnumerable<SpeedResult> history, SpeedResult now, string previousDriver) =>
        DriverBaseline(history, now, previousDriver) is { } b && now.TokensPerSecond < b.TokensPerSecond * ClearDrop ? new SpeedDrop(b, now) : null;

    /// <summary>"Qwen4-35B-A3B is 23% slower after the AMD driver update: 41.2 tokens/s with AMD Software 26.12.1 (...), 53.5 with 26.11.2 (...) (5 Dec)."</summary>
    public static string DescribeDriver(SpeedDrop d) =>
        $"{d.After.Model} is {1 - d.Share:P0} slower after the AMD driver update: {d.After.TokensPerSecond:N1} tokens/s with AMD Software " +
        $"{d.After.GpuDriver}, {d.Before.TokensPerSecond:N1} with {d.Before.GpuDriver} ({d.Before.Time:d MMM}).";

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
