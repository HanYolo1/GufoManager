using System.Globalization;
using System.Text.Json;

namespace GufoManager.Core.Servers;

/// <summary>
/// Speed figures of a quality check, from Gufo's own per-question numbers in the `gufo eval --output` file (usage
/// and usage.gufo): generation and prompt speed, time to first token, MTP drafts, and time per question.
/// </summary>
public sealed record QualitySpeed(
    double? DecodePerSecond, double? PromptPerSecond, double? MedianTtftMs, double? DraftAcceptance,
    double? MedianSeconds, double? LowerQuartileSeconds, double? UpperQuartileSeconds, double? AverageTokens, double? MedianTokens)
{
    /// <summary>Reads the figures from a gufo eval result; null when it has none of them.</summary>
    public static QualitySpeed? FromResult(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("cases", out var cases) || cases.ValueKind != JsonValueKind.Array) return null;
            long tokens = 0, promptTokens = 0, drafts = 0, accepted = 0;
            double decodeMs = 0, prefillMs = 0;
            var ttft = new List<double>();
            var seconds = new List<double>();
            var perQuestion = new List<double>();
            foreach (var c in cases.EnumerateArray())
            {
                if (c.TryGetProperty("execution", out var ex) && ex.ValueKind == JsonValueKind.Object && Num(ex, "transport_ms") is { } ms)
                    seconds.Add(ms / 1000);
                if (!c.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) continue;
                if (Num(u, "completion_tokens") is { } ct) perQuestion.Add(ct);
                if (u.TryGetProperty("gufo", out var g) && g.ValueKind == JsonValueKind.Object)
                {
                    if (Num(g, "decode_ms") is { } d && d > 0 && Num(u, "completion_tokens") is { } t) { decodeMs += d; tokens += (long)t; }
                    if (Num(g, "prefill_ms") is { } p && p > 0 && Num(u, "prompt_tokens") is { } pt) { prefillMs += p; promptTokens += (long)pt; }
                    if (Num(g, "ttft_ms") is { } f) ttft.Add(f);
                }
                if (Num(u, "draft_tokens") is { } dn && Num(u, "draft_tokens_accepted") is { } da) { drafts += (long)dn; accepted += (long)da; }
            }
            if (seconds.Count == 0 && tokens == 0) return null;
            return new QualitySpeed(
                decodeMs > 0 ? Math.Round(tokens / (decodeMs / 1000), 1) : null,
                prefillMs > 0 ? Math.Round(promptTokens / (prefillMs / 1000)) : null,
                ttft.Count > 0 ? Math.Round(Quantile(ttft, 0.5)) : null,
                drafts > 0 ? Math.Round((double)accepted / drafts, 3) : null,
                seconds.Count > 0 ? Math.Round(Quantile(seconds, 0.5), 1) : null,
                seconds.Count > 0 ? Math.Round(Quantile(seconds, 0.25), 1) : null,
                seconds.Count > 0 ? Math.Round(Quantile(seconds, 0.75), 1) : null,
                perQuestion.Count > 0 ? Math.Round(perQuestion.Average()) : null,
                perQuestion.Count > 0 ? Math.Round(Quantile(perQuestion, 0.5)) : null);
        }
        catch (JsonException) { return null; }
    }

    private static double? Num(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    /// <summary>Linear-interpolated quantile, as spreadsheets and Python's statistics module (inclusive) compute it.</summary>
    public static double Quantile(IReadOnlyList<double> values, double q)
    {
        var s = values.Order().ToList();
        if (s.Count == 0) return 0;
        var pos = (s.Count - 1) * q;
        var lo = (int)Math.Floor(pos);
        var hi = Math.Min(lo + 1, s.Count - 1);
        return s[lo] + (s[hi] - s[lo]) * (pos - lo);
    }
}

public enum BenchmarkKind { Speed, Quality }

/// <summary>
/// One row of the Benchmarks table: a speed measurement or a quality check, with what it ran on. Only summaries:
/// a quality check's questions are read from disk when it's opened.
/// </summary>
public sealed record BenchmarkRun(
    BenchmarkKind Kind, string Id, DateTime Time, string Model, string? Quantization, string? GufoVersion, string Settings,
    double? TokensPerSecond, double? PromptPerSecond, double? MedianTtftMs, double? DraftAcceptance,
    int? Passed, int? Asked, int? CutOff, double? MedianSeconds, double? LowerQuartileSeconds, double? UpperQuartileSeconds,
    double? AverageTokens, int? GpuUsedMiB, double? TotalSeconds, bool Imported, string? GpuDriver = null)
{
    public string When => Time.ToString("d MMM HH:mm", CultureInfo.CurrentCulture);
    public string ModelWithQuant => Quantization is { Length: > 0 } q && !Model.Contains(q, StringComparison.OrdinalIgnoreCase) ? $"{Model} {q}" : Model;
    /// <summary>The run's name in a verdict: its quantization when known, else its model.</summary>
    public string ShortName => Quantization is { Length: > 0 } q ? q : Model;
    public string SpeedText => TokensPerSecond is { } t ? $"{t:N1} tok/s" : "-";
    public string ScoreText => Passed is { } p && Asked is { } n ? $"{p}/{n}" : "-";
    public string CutOffText => Kind == BenchmarkKind.Quality && CutOff is { } c ? c.ToString(CultureInfo.CurrentCulture) : "-";
    public string GufoText => GufoVersion ?? "-";
    public string KindText => Kind == BenchmarkKind.Speed ? "Speed" : "Quality";

    /// <summary>Everything about the run on one line, for the row's tooltip and the picked run's details.</summary>
    public string Detail
    {
        get
        {
            var parts = new List<string> { KindText == "Speed" ? "Speed measurement" : "Quality check, " + Benchmarks.QuestionsLabel };
            parts.Add(GufoVersion is null ? "Gufo version not recorded" : "Gufo " + GufoVersion);
            if (GpuDriver is not null) parts.Add("AMD driver " + GpuDriver);
            if (Settings.Length > 0) parts.Add(Settings);
            if (GpuUsedMiB is { } g) parts.Add($"GPU {Benchmarks.GiB(g)} in use");
            if (TotalSeconds is { } s) parts.Add(Util.Format.Duration(TimeSpan.FromSeconds(s)));
            if (Imported) parts.Add("imported from a file");
            return string.Join(" · ", parts);
        }
    }

    public static BenchmarkRun From(SpeedResult r) => new(
        BenchmarkKind.Speed, Benchmarks.SpeedId(r), r.Time, r.Model, r.Quantization, r.GufoVersion,
        Benchmarks.SettingsText(r.Context, r.Sessions, r.MtpSource),
        r.TokensPerSecond, r.PromptPerSecond, r.TtftMs, r.AcceptedShare, null, null, null, null, null, null, r.Tokens, r.GpuUsedMiB, null, false, r.GpuDriver);

    public static BenchmarkRun From(QualityRun r) => new(
        BenchmarkKind.Quality, r.Id, r.Time, r.Model, r.Quantization, r.GufoVersion, r.Settings,
        r.Speed?.DecodePerSecond, r.Speed?.PromptPerSecond, r.Speed?.MedianTtftMs, r.Speed?.DraftAcceptance,
        r.Passed, r.Total, r.LengthFinishes, r.Speed?.MedianSeconds, r.Speed?.LowerQuartileSeconds, r.Speed?.UpperQuartileSeconds,
        r.Speed?.AverageTokens, r.GpuUsedMiB, r.Seconds, r.Imported);
}

/// <summary>One line of a comparison: what's measured, and the value for each run.</summary>
public sealed record BenchmarkMetric(string Name, string A, string B);

/// <summary>Two runs side by side: a one-line verdict, a warning when they aren't comparable, and the figures.</summary>
public sealed record BenchmarkComparison(string Verdict, string? Warning, IReadOnlyList<BenchmarkMetric> Metrics, EvalDiff? Questions,
    string NameA = "", string NameB = "");

/// <summary>A question's answers in two runs, read from gufo eval's output files when the question is opened.</summary>
public sealed record EvalAnswer(string Question, string? Expected, string? Extracted, string Verdict, string? Finish, int? Tokens, string Answer, string Reasoning)
{
    /// <summary>"Failed: answered C, expected B · 16,000 tokens, cut off at the token limit".</summary>
    public string Summary
    {
        get
        {
            var head = char.ToUpperInvariant(Verdict[0]) + Verdict[1..];
            var parts = new List<string> { Extracted is { Length: > 0 } x ? $"{head}: answered {x}, expected {Expected ?? "?"}" : $"{head}: no answer found, expected {Expected ?? "?"}" };
            if (Tokens is { } t) parts.Add($"{t:N0} tokens" + (Finish == "length" ? ", cut off at the token limit" : ""));
            return string.Join(" · ", parts);
        }
    }
    public bool HasReasoning => Reasoning.Length > 0;
}

/// <summary>The Benchmarks view: speed measurements and quality checks in one list, and comparing two of them.</summary>
public static class Benchmarks
{
    public const string QuestionsLabel = "Gufo's DS4 questions, measured on this PC";

    /// <summary>Speed within this share of each other is "the same speed": runs vary that much from one to the next.</summary>
    public const double SameSpeed = 0.03;

    public static string GiB(int mib) => $"{mib / 1024.0:N1} GiB";

    /// <summary>A speed measurement has no id of its own; its time is unique enough.</summary>
    public static string SpeedId(SpeedResult r) => "speed-" + r.Time.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);

    public static string SettingsText(int context, int sessions, string speedUp)
    {
        var parts = new List<string>();
        if (context > 0) parts.Add(Util.Display.ContextShort(context) + " context");
        if (sessions > 0) parts.Add($"{sessions} session{(sessions == 1 ? "" : "s")}");
        if (speedUp.Length > 0) parts.Add(speedUp);
        return string.Join(" · ", parts);
    }

    /// <summary>All runs, newest first.</summary>
    public static List<BenchmarkRun> Merge(IEnumerable<SpeedResult> speed, IEnumerable<QualityRun> quality) =>
        speed.Select(BenchmarkRun.From).Concat(quality.Select(BenchmarkRun.From))
            .OrderByDescending(r => r.Time).ThenBy(r => r.Kind).ToList();

    /// <summary>
    /// Redesign: a model's latest measured speed and quality, for the profile builder: "52 tok/s, 41/50 questions",
    /// "52 tok/s", or "" when it was never measured on this PC.
    /// </summary>
    public static string MeasuredText(IEnumerable<BenchmarkRun> runs, string model)
    {
        var mine = runs.Where(r => string.Equals(r.Model, model, StringComparison.OrdinalIgnoreCase)).OrderByDescending(r => r.Time).ToList();
        var parts = new List<string>();
        if (mine.FirstOrDefault(r => r.Kind == BenchmarkKind.Speed && r.TokensPerSecond is not null) is { } s) parts.Add($"{s.TokensPerSecond:N0} tok/s");
        if (mine.FirstOrDefault(r => r.Kind == BenchmarkKind.Quality && r.Passed is not null && r.Asked is > 0) is { } q) parts.Add($"{q.Passed}/{q.Asked} questions");
        return string.Join(", ", parts);
    }

    /// <summary>
    /// Ideas: the short form for a "Ready to run" row: "52 tok/s, scored 41/50", from the model's latest speed and
    /// quality results on this PC; "" when it was never measured.
    /// </summary>
    public static string RowText(IEnumerable<BenchmarkRun> runs, string model) =>
        string.Join(", ", new[] { RowSpeed(runs, model), RowScore(runs, model) }.Where(x => x.Length > 0));

    /// <summary>Review: the row itself shows only the speed ("52 tok/s"); the score goes to its tooltip.</summary>
    public static string RowSpeed(IEnumerable<BenchmarkRun> runs, string model)
    {
        var mine = runs.Where(r => string.Equals(r.Model, model, StringComparison.OrdinalIgnoreCase)).OrderByDescending(r => r.Time).ToList();
        return (mine.FirstOrDefault(r => r.Kind == BenchmarkKind.Speed && r.TokensPerSecond is not null)?.TokensPerSecond
            ?? mine.FirstOrDefault(r => r.TokensPerSecond is not null)?.TokensPerSecond) is { } t ? $"{t:N0} tok/s" : "";
    }

    /// <summary>"scored 41/50" from the latest quality check, or "".</summary>
    public static string RowScore(IEnumerable<BenchmarkRun> runs, string model) =>
        runs.Where(r => r.Kind == BenchmarkKind.Quality && r.Passed is not null && r.Asked is > 0 && string.Equals(r.Model, model, StringComparison.OrdinalIgnoreCase))
            .MaxBy(r => r.Time) is { } q ? $"scored {q.Passed}/{q.Asked}" : "";

    /// <summary>Builder ranking: the share of questions passed in the model's latest quality check, or null.</summary>
    public static double? QualityScore(IEnumerable<BenchmarkRun> runs, string model) =>
        runs.Where(r => r.Kind == BenchmarkKind.Quality && r.Passed is not null && r.Asked is > 0 && string.Equals(r.Model, model, StringComparison.OrdinalIgnoreCase))
            .MaxBy(r => r.Time) is { } q ? (double)q.Passed!.Value / q.Asked!.Value : null;

    /// <summary>The models that have runs, most recent first.</summary>
    public static List<string> Models(IEnumerable<BenchmarkRun> runs) =>
        runs.GroupBy(r => r.Model, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Max(r => r.Time)).Select(g => g.Key).ToList();

    /// <summary>
    /// Compares run <paramref name="a"/> with run <paramref name="b"/>; for two quality checks pass their questions
    /// (loaded from disk) to compare question by question.
    /// </summary>
    public static BenchmarkComparison Compare(BenchmarkRun a, BenchmarkRun b, QualityRun? qa = null, QualityRun? qb = null)
    {
        var nameA = a.ShortName; var nameB = b.ShortName;
        if (string.Equals(nameA, nameB, StringComparison.OrdinalIgnoreCase)) { nameA = $"{a.ShortName} ({a.When})"; nameB = $"{b.ShortName} ({b.When})"; }

        var diff = qa is not null && qb is not null ? QualityCheck.Compare(qa, qb) : null;
        var verdict = new List<string>();
        if (diff is not null)
        {
            var net = diff.OnlyA - diff.OnlyB;
            var changed = diff.OnlyA + diff.OnlyB;
            verdict.Add(changed == 0 ? "same answers graded the same"
                : $"{Signed(net)} question{(Math.Abs(net) == 1 ? "" : "s")} ({diff.OnlyA} gained, {diff.OnlyB} lost)");
        }
        if (a.TokensPerSecond is { } ta && b.TokensPerSecond is { } tb && tb > 0)
        {
            var change = ta / tb - 1;
            verdict.Add(Math.Abs(change) < SameSpeed ? "same speed" : change > 0 ? $"{change:P0} faster" : $"{-change:P0} slower");
        }
        if (a.GpuUsedMiB is { } ga && b.GpuUsedMiB is { } gb)
        {
            var d = ga - gb;
            verdict.Add(Math.Abs(d) < 256 ? "same GPU memory" : (d > 0 ? "+" : "-") + GiB(Math.Abs(d)));
        }
        var line = $"{nameA} vs {nameB}: " + (verdict.Count == 0 ? "nothing measured in both" : string.Join(", ", verdict));

        string? warning = null;
        var differences = new List<string>();
        if (!string.Equals(a.Settings, b.Settings, StringComparison.OrdinalIgnoreCase)) differences.Add($"settings ({a.Settings} vs {b.Settings})");
        if (a.Kind != b.Kind) differences.Add("a speed measurement and a quality check measure speed differently");
        if (diff is not null && diff.NotInBoth > 0) differences.Add($"{diff.NotInBoth} question{(diff.NotInBoth == 1 ? " was" : "s were")} asked in only one run (compared on the rest)");
        if (a.GufoVersion != b.GufoVersion && a.GufoVersion is not null && b.GufoVersion is not null) differences.Add($"Gufo {a.GufoVersion} vs {b.GufoVersion}");
        if (a.GpuDriver != b.GpuDriver && a.GpuDriver is not null && b.GpuDriver is not null) differences.Add($"AMD driver {a.GpuDriver} vs {b.GpuDriver}");
        if (differences.Count > 0) warning = "Not like for like: " + string.Join("; ", differences) + ".";

        var m = new List<BenchmarkMetric>();
        void Add(string name, string? x, string? y) { if (x is not null || y is not null) m.Add(new(name, x ?? "-", y ?? "-")); }
        if (a.Kind == BenchmarkKind.Quality || b.Kind == BenchmarkKind.Quality)
        {
            Add("Score", Score(a), Score(b));
            Add("Answers cut off at the token limit", a.Kind == BenchmarkKind.Quality ? a.CutOffText : null, b.Kind == BenchmarkKind.Quality ? b.CutOffText : null);
            Add("Time per question, median (middle half)", Spread(a), Spread(b));
            Add("Tokens per question, average", a.Kind == BenchmarkKind.Quality ? N0(a.AverageTokens) : null, b.Kind == BenchmarkKind.Quality ? N0(b.AverageTokens) : null);
        }
        Add("Generation", Tps(a.TokensPerSecond, 1), Tps(b.TokensPerSecond, 1));
        Add("Prompt", Tps(a.PromptPerSecond, 0), Tps(b.PromptPerSecond, 0));
        Add("Time to first token, median", a.MedianTtftMs is { } fa ? $"{fa:N0} ms" : null, b.MedianTtftMs is { } fb ? $"{fb:N0} ms" : null);
        Add("Draft tokens accepted", a.DraftAcceptance?.ToString("P1", CultureInfo.CurrentCulture), b.DraftAcceptance?.ToString("P1", CultureInfo.CurrentCulture));
        Add("GPU memory in use", a.GpuUsedMiB is { } x1 ? GiB(x1) : null, b.GpuUsedMiB is { } y1 ? GiB(y1) : null);
        Add("Total time", a.TotalSeconds is { } s1 ? Util.Format.Duration(TimeSpan.FromSeconds(s1)) : null, b.TotalSeconds is { } s2 ? Util.Format.Duration(TimeSpan.FromSeconds(s2)) : null);
        Add("Gufo", a.GufoVersion, b.GufoVersion);
        Add("AMD driver", a.GpuDriver, b.GpuDriver);
        Add("Settings", a.Settings, b.Settings);
        return new BenchmarkComparison(line, warning, m, diff, nameA, nameB);
    }

    private static string Signed(int n) => n > 0 ? "+" + n : n.ToString(CultureInfo.CurrentCulture);
    private static string? Score(BenchmarkRun r) => r.Passed is { } p && r.Asked is { } n && n > 0 ? $"{p}/{n} ({(double)p / n:P0})" : null;
    private static string? Tps(double? v, int decimals) => v is { } t ? t.ToString("N" + decimals, CultureInfo.CurrentCulture) + " tok/s" : null;
    private static string? N0(double? v) => v?.ToString("N0", CultureInfo.CurrentCulture);
    private static string? Spread(BenchmarkRun r) => r.MedianSeconds is { } m
        ? $"{m:N1} s" + (r.LowerQuartileSeconds is { } lo && r.UpperQuartileSeconds is { } hi ? $" ({lo:N1}-{hi:N1} s)" : "")
        : null;

    /// <summary>One bar of a model's trend: speed as the bar, the score beside it when it's a quality check.</summary>
    public static IReadOnlyList<SpeedBar> Trend(IEnumerable<BenchmarkRun> runs, string model)
    {
        var rows = runs.Where(r => string.Equals(r.Model, model, StringComparison.OrdinalIgnoreCase) && r.TokensPerSecond is not null)
            .OrderBy(r => r.Time).ToList();
        var max = rows.Count == 0 ? 0 : rows.Max(r => r.TokensPerSecond!.Value);
        return rows.Select(r => new SpeedBar(r.When, r.Detail, r.TokensPerSecond!.Value, max <= 0 ? 0 : r.TokensPerSecond!.Value / max,
            SpeedChart.KindOf(r.Settings), r.SpeedText + (r.Kind == BenchmarkKind.Quality ? " · " + r.ScoreText : ""))).ToList();
    }
}
