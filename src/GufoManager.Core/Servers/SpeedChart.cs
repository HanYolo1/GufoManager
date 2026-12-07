namespace GufoManager.Core.Servers;

/// <summary>The speed-up a measurement ran with, for the bar's colour.</summary>
public enum SpeedUpKind { Off, Mtp, Draft }

/// <summary>One bar of the speed chart: a saved measurement, its length relative to the fastest shown.</summary>
public sealed record SpeedBar(string When, string Detail, double TokensPerSecond, double Fraction, SpeedUpKind Kind, string Value);

/// <summary>
/// The speed history as bars: one per measurement of a model, oldest first, labelled with what can change the
/// speed (Gufo version, speed-up, context and sessions, power).
/// </summary>
public static class SpeedChart
{
    /// <summary>The models with measurements, the most recently measured first.</summary>
    public static IReadOnlyList<string> Models(IEnumerable<SpeedResult> history) =>
        history.GroupBy(r => r.Model, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Max(r => r.Time)).Select(g => g.Key).ToList();

    public static SpeedUpKind KindOf(string mtpSource)
    {
        var s = mtpSource.ToLowerInvariant();
        if (s.Contains("off") || s.Contains("no draft")) return SpeedUpKind.Off;
        if (s.Contains("dflash") || s.Contains("dspark") || s.Contains("draft model")) return SpeedUpKind.Draft;
        return SpeedUpKind.Mtp;
    }

    public static IReadOnlyList<SpeedBar> Bars(IEnumerable<SpeedResult> history, string model)
    {
        var rows = history.Where(r => string.Equals(r.Model, model, StringComparison.OrdinalIgnoreCase)).OrderBy(r => r.Time).ToList();
        var max = rows.Count == 0 ? 0 : rows.Max(r => r.TokensPerSecond);
        return rows.Select(r =>
        {
            var parts = new List<string>();
            if (r.GufoVersion is { Length: > 0 } v) parts.Add($"Gufo {v}");
            parts.Add(r.MtpSource);
            parts.Add($"{(r.Context >= 1024 && r.Context % 1024 == 0 ? $"{r.Context / 1024}k" : r.Context.ToString("N0", CultureInfo.CurrentCulture))} context, {r.Sessions} session{(r.Sessions == 1 ? "" : "s")}");
            if (r.Power is { Length: > 0 } p) parts.Add(p);
            if (r.AcceptedShare is { } a) parts.Add($"{a:P0} of draft tokens accepted");
            return new SpeedBar(r.Time.ToString("d MMM HH:mm", CultureInfo.CurrentCulture), string.Join("  ·  ", parts), r.TokensPerSecond,
                max <= 0 ? 0 : r.TokensPerSecond / max, KindOf(r.MtpSource), $"{r.TokensPerSecond:N1} tokens/s");
        }).ToList();
    }
}
