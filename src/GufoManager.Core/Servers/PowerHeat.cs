using System.Globalization;
using System.Text.Json;

namespace GufoManager.Core.Servers;

/// <summary>
/// 0.43.0, heat watch: why a speed measurement came out slower than the last comparable one, from the GPU's
/// temperature and power during the runs and Windows' power mode. Only an explanation shown next to the speed
/// numbers: no alerts, no notifications.
/// </summary>
public static class HeatNote
{
    /// <summary>A measurement at least this much slower is explained (runs vary by a few percent).</summary>
    public const double Slower = 0.9;
    /// <summary>At or above this the GPU slows itself down to cool off (Strix Halo throttles near 100 °C).</summary>
    public const double Hot = 90;

    /// <summary>The latest earlier measurement of the same model, speed-up, context and sessions (any power state).</summary>
    public static SpeedResult? Previous(IEnumerable<SpeedResult> history, SpeedResult now) =>
        history.Where(r => r.Time < now.Time && r.Model == now.Model && r.MtpSource == now.MtpSource && r.Context == now.Context &&
                           r.Sessions == now.Sessions && r.TokensPerSecond > 0)
            .OrderBy(r => r.Time).LastOrDefault();

    /// <summary>
    /// "Speed fell 25% since 13 Dec: the GPU was at 96 °C (74 °C then), so it probably slowed itself down to cool off."
    /// Null when it isn't clearly slower, or nothing measured explains it.
    /// </summary>
    public static string? Explain(SpeedResult now, SpeedResult? before)
    {
        if (before is null || before.TokensPerSecond <= 0 || now.TokensPerSecond >= before.TokensPerSecond * Slower) return null;
        var reasons = new List<string>();
        if (now.GpuTempC is { } t && (t >= Hot || before.GpuTempC is { } bt && t >= bt + 10))
            reasons.Add($"the GPU was at {t:N0} °C{(before.GpuTempC is { } b ? $" ({b:N0} °C then)" : "")}, so it probably slowed itself down to cool off");
        if (now.Power != before.Power && !string.IsNullOrEmpty(now.Power) && !string.IsNullOrEmpty(before.Power))
            reasons.Add($"the PC was {now.Power} ({before.Power} then)");
        if (now.GpuWatts is { } w && before.GpuWatts is { } bw && w <= bw * 0.8)
            reasons.Add($"the GPU drew {w:N0} W ({bw:N0} W then): a quieter power mode or the battery holds it back");
        if (reasons.Count == 0) return null;
        var drop = 1 - now.TokensPerSecond / before.TokensPerSecond;
        return $"Speed fell {Math.Round(drop * 100):N0}% since {before.Time.ToString("d MMM", CultureInfo.InvariantCulture)}: " +
               string.Join("; ", reasons) + ".";
    }

    /// <summary>"GPU 72 °C, 55 W" for a measurement, or "" when it wasn't read.</summary>
    public static string Gpu(SpeedResult r) =>
        string.Join(", ", new[] { r.GpuTempC is { } t ? $"{t:N0} °C" : null, r.GpuWatts is { } w ? $"{w:N0} W" : null }.OfType<string>()) is { Length: > 0 } s ? "GPU " + s : "";
}

/// <summary>One power mode measured with the text server: its speed, the GPU's power and temperature.</summary>
public sealed record PowerModeResult(DateTime Time, string Mode, string Model, double TokensPerSecond, double? Watts, double? TempC, string? Windows)
{
    /// <summary>Tokens per second for each watt, to compare modes by efficiency.</summary>
    public double? PerWatt => Watts is > 0 ? TokensPerSecond / Watts.Value : null;
}

/// <summary>
/// 0.43.0, power modes: a one-time measurement of the text server in each of the laptop's power modes (on the ROG
/// Flow Z13: Silent, Performance, Turbo; the user switches them in Armoury Crate), and which one to use while a
/// server is busy. Gufo Manager never switches the mode itself.
/// </summary>
public sealed class PowerModes
{
    /// <summary>The modes offered, quietest first. "Windows" maps Windows' own power mode slider to them.</summary>
    public static readonly string[] Names = { "Silent", "Performance", "Turbo" };

    /// <summary>A guess at the Armoury Crate mode from Windows' power mode (Armoury Crate moves the slider with it).</summary>
    public static string Guess(string? windowsPower) =>
        windowsPower is null ? "Performance"
        : windowsPower.Contains("efficiency", StringComparison.OrdinalIgnoreCase) ? "Silent"
        : windowsPower.Contains("best performance", StringComparison.OrdinalIgnoreCase) ? "Turbo"
        : "Performance";

    private static readonly JsonSerializerOptions Line = new() { WriteIndented = false };
    public string Path { get; }

    public PowerModes(string path) => Path = path;

    public void Save(PowerModeResult r)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        File.AppendAllText(Path, JsonSerializer.Serialize(r, Line) + Environment.NewLine);
    }

    /// <summary>Every saved result; unreadable lines are skipped.</summary>
    public List<PowerModeResult> Load()
    {
        var list = new List<PowerModeResult>();
        if (!File.Exists(Path)) return list;
        try
        {
            foreach (var line in File.ReadAllLines(Path))
                try { if (line.Length > 0 && JsonSerializer.Deserialize<PowerModeResult>(line) is { } r) list.Add(r); }
                catch (JsonException) { }
        }
        catch (IOException) { }
        return list;
    }

    /// <summary>The latest result for each mode of one model, quietest mode first.</summary>
    public static List<PowerModeResult> Latest(IEnumerable<PowerModeResult> all, string model) =>
        all.Where(r => r.Model == model).GroupBy(r => r.Mode).Select(g => g.OrderBy(r => r.Time).Last())
            .OrderBy(r => Array.IndexOf(Names, r.Mode) is var i && i < 0 ? 99 : i).ToList();

    /// <summary>
    /// The mode to use while a server is busy: the quietest one within 10% of the fastest measured speed.
    /// "Performance: 95% of Turbo's speed (41.0 vs 43.2 tokens/s) at 48 W instead of 70 W." Null with fewer than two modes.
    /// </summary>
    public static (string Mode, string Why)? Suggest(IReadOnlyList<PowerModeResult> latest)
    {
        if (latest.Count < 2) return null;
        var fastest = latest.MaxBy(r => r.TokensPerSecond)!;
        var pick = latest.First(r => r.TokensPerSecond >= fastest.TokensPerSecond * 0.9);
        if (pick == fastest) return (pick.Mode, $"{pick.Mode} is the fastest measured ({pick.TokensPerSecond:N1} tokens/s); the quieter modes are more than 10% slower.");
        var share = pick.TokensPerSecond / fastest.TokensPerSecond;
        var watts = pick.Watts is { } pw && fastest.Watts is { } fw ? $" at {pw:N0} W instead of {fw:N0} W" : "";
        return (pick.Mode, $"{pick.Mode}: {Math.Round(share * 100):N0}% of {fastest.Mode}'s speed " +
                           $"({pick.TokensPerSecond:N1} vs {fastest.TokensPerSecond:N1} tokens/s){watts}, so it's quieter and cooler for nearly the same speed.");
    }
}
