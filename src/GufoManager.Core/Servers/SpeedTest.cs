using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GufoManager.Core.Servers;

/// <summary>One saved speed measurement.</summary>
public sealed record SpeedResult(
    DateTime Time, string Model, string MtpSource, string? GufoVersion, int Context, int Sessions,
    double TokensPerSecond, int Tokens, int? DraftTokens, int? DraftAccepted, string? Power = null)
{
    [JsonIgnore] public double? AcceptedShare => DraftTokens is > 0 && DraftAccepted is { } a ? (double)a / DraftTokens.Value : null;

    public string Describe() =>
        $"{TokensPerSecond:N1} tokens/s" + (AcceptedShare is { } s ? $", {s:P0} of draft tokens accepted" : "") + $" ({MtpSource})";
}

/// <summary>
/// Measures generation speed: the same fixed prompt, one warm-up and then <see cref="Runs"/>
/// runs; the median is kept. Results go to a history file, one JSON object per line.
/// </summary>
public sealed class SpeedTest
{
    public const string Prompt = "Write a Python function that parses an ISO 8601 date string without using datetime.fromisoformat, with docstring and three unit tests.";
    public int Runs { get; init; } = 3;
    public int MaxTokens { get; init; } = 400;

    public string HistoryPath { get; }

    public SpeedTest(string? historyPath = null) =>
        HistoryPath = historyPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GufoManager", "speed-history.jsonl");

    private static readonly JsonSerializerOptions Line = new() { WriteIndented = false };

    /// <summary>One run's numbers from a chat completion reply (usage and Gufo's timings).</summary>
    public sealed record RunNumbers(int Tokens, double? GenPerSecond, int? DraftTokens, int? DraftAccepted);

    public static RunNumbers ReadReply(JsonElement reply)
    {
        int tokens = reply.TryGetProperty("usage", out var u) && u.TryGetProperty("completion_tokens", out var ct) ? ct.GetInt32() : 0;
        double? gen = null; int? dn = null, da = null;
        if (reply.TryGetProperty("timings", out var t))
        {
            if (t.TryGetProperty("predicted_per_second", out var g) && g.ValueKind == JsonValueKind.Number) gen = g.GetDouble();
            if (t.TryGetProperty("draft_n", out var n) && n.ValueKind == JsonValueKind.Number) dn = n.GetInt32();
            if (t.TryGetProperty("draft_n_accepted", out var a) && a.ValueKind == JsonValueKind.Number) da = a.GetInt32();
        }
        return new RunNumbers(tokens, gen, dn, da);
    }

    /// <summary>The median of the runs' speeds (wall clock: tokens over the request's time).</summary>
    public static double Median(IReadOnlyList<double> values)
    {
        var s = values.Order().ToList();
        if (s.Count == 0) return 0;
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    public async Task<SpeedResult> RunAsync(string baseUrl, string model, string mtpSource, string? gufoVersion, int context, int sessions,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        var body = new
        {
            model,
            messages = new[] { new { role = "user", content = Prompt } },
            max_tokens = MaxTokens,
            temperature = 0,
            stream = false,
        };
        var speeds = new List<double>();
        RunNumbers last = new(0, null, null, null);
        for (int i = 0; i <= Runs; i++)
        {
            progress?.Report(i == 0 ? "Warming up..." : $"Run {i} of {Runs}...");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using var resp = await http.PostAsJsonAsync(baseUrl.TrimEnd('/') + "/chat/completions", body, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            sw.Stop();
            var n = ReadReply(doc.RootElement);
            if (i == 0) continue;
            last = n;
            speeds.Add(n.Tokens / Math.Max(0.001, sw.Elapsed.TotalSeconds));
        }
        var result = new SpeedResult(DateTime.Now, model, mtpSource, gufoVersion, context, sessions,
            Math.Round(Median(speeds), 1), last.Tokens, last.DraftTokens, last.DraftAccepted, Util.PowerState.Current());
        Save(result);
        return result;
    }

    public void Save(SpeedResult r)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath)!);
        File.AppendAllText(HistoryPath, JsonSerializer.Serialize(r, Line) + Environment.NewLine);
    }

    /// <summary>Saved results, oldest first (lines that don't parse are skipped).</summary>
    public List<SpeedResult> History()
    {
        var list = new List<SpeedResult>();
        if (!File.Exists(HistoryPath)) return list;
        try
        {
            foreach (var line in File.ReadAllLines(HistoryPath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try { if (JsonSerializer.Deserialize<SpeedResult>(line) is { } r) list.Add(r); }
                catch (JsonException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return list;
    }
}
