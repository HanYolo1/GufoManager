namespace GufoManager.Core.Servers;

/// <summary>The speed-up a measurement ran with, for the bar's colour.</summary>
public enum SpeedUpKind { Off, Mtp, Draft }

/// <summary>One bar of the Benchmarks trend: a saved run, its length relative to the fastest shown.</summary>
public sealed record SpeedBar(string When, string Detail, double TokensPerSecond, double Fraction, SpeedUpKind Kind, string Value);

/// <summary>Reads which speed-up a measurement ran with from its settings text.</summary>
public static class SpeedChart
{
    public static SpeedUpKind KindOf(string mtpSource)
    {
        var s = mtpSource.ToLowerInvariant();
        if (s.Contains("off") || s.Contains("no draft")) return SpeedUpKind.Off;
        if (s.Contains("dflash") || s.Contains("dspark") || s.Contains("draft model")) return SpeedUpKind.Draft;
        return SpeedUpKind.Mtp;
    }
}
