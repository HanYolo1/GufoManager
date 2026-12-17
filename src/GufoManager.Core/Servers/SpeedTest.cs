using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GufoManager.Core.Servers;

/// <summary>
/// One saved speed measurement. 0.28.0 added the quantization, prompt speed, time to first token and GPU memory
/// (null in older lines); 0.38.0 the AMD driver (<see cref="Util.GpuDriver"/>); 0.43.0 the GPU's hottest temperature
/// and average power during the runs (<see cref="Util.GpuSensors"/>).
/// </summary>
public sealed record SpeedResult(
    DateTime Time, string Model, string MtpSource, string? GufoVersion, int Context, int Sessions,
    double TokensPerSecond, int Tokens, int? DraftTokens, int? DraftAccepted, string? Power = null,
    string? Quantization = null, double? PromptPerSecond = null, double? TtftMs = null, int? GpuUsedMiB = null, string? GpuDriver = null,
    double? GpuTempC = null, double? GpuWatts = null)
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
    public sealed record RunNumbers(int Tokens, double? GenPerSecond, int? DraftTokens, int? DraftAccepted, double? PromptPerSecond = null, double? TtftMs = null);

    public static RunNumbers ReadReply(JsonElement reply)
    {
        int tokens = reply.TryGetProperty("usage", out var u) && u.TryGetProperty("completion_tokens", out var ct) ? ct.GetInt32() : 0;
        double? gen = null, prompt = null, ttft = null; int? dn = null, da = null;
        if (reply.TryGetProperty("timings", out var t))
        {
            if (t.TryGetProperty("predicted_per_second", out var g) && g.ValueKind == JsonValueKind.Number) gen = g.GetDouble();
            if (t.TryGetProperty("prompt_per_second", out var pp) && pp.ValueKind == JsonValueKind.Number) prompt = pp.GetDouble();
            if (t.TryGetProperty("draft_n", out var n) && n.ValueKind == JsonValueKind.Number) dn = n.GetInt32();
            if (t.TryGetProperty("draft_n_accepted", out var a) && a.ValueKind == JsonValueKind.Number) da = a.GetInt32();
        }
        if (u.ValueKind == JsonValueKind.Object && u.TryGetProperty("gufo", out var gu) && gu.ValueKind == JsonValueKind.Object &&
            gu.TryGetProperty("ttft_ms", out var f) && f.ValueKind == JsonValueKind.Number) ttft = f.GetDouble();
        // A prompt served whole from Gufo's cache (prompt_n 0, as for repeated runs) says nothing about prompt speed or
        // the first token's wait: Gufo then reports prompt_per_second 0 and a few ms.
        if (t.ValueKind == JsonValueKind.Object && t.TryGetProperty("prompt_n", out var pn) && pn.ValueKind == JsonValueKind.Number && pn.GetInt32() == 0)
            (prompt, ttft) = (null, null);
        return new RunNumbers(tokens, gen, dn, da, prompt, ttft);
    }

    /// <summary>The median of the runs' speeds (wall clock: tokens over the request's time).</summary>
    public static double Median(IReadOnlyList<double> values)
    {
        var s = values.Order().ToList();
        if (s.Count == 0) return 0;
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    public async Task<SpeedResult> RunAsync(string baseUrl, string model, string mtpSource, string? gufoVersion, int context, int sessions,
        IProgress<string>? progress = null, string? quantization = null, int? gpuUsedMiB = null,
        Func<Util.GpuReading?>? gpu = null, CancellationToken ct = default)
    {
        // 0.43.0: the GPU's temperature and power, read every half second while the measured runs go.
        var readings = new List<Util.GpuReading>();
        using var sampling = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task? sampler = null;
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
        var prompts = new List<double>();
        var ttfts = new List<double>();
        RunNumbers last = new(0, null, null, null);
        try
        {
        for (int i = 0; i <= Runs; i++)
        {
            progress?.Report(i == 0 ? "Warming up..." : $"Run {i} of {Runs}...");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using var resp = await http.PostAsJsonAsync(baseUrl.TrimEnd('/') + "/chat/completions", body, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            sw.Stop();
            var n = ReadReply(doc.RootElement);
            if (i == 0)
            {
                if (gpu is not null)
                    sampler = Task.Run(async () =>
                    {
                        while (!sampling.IsCancellationRequested)
                        {
                            if (gpu() is { } g) lock (readings) readings.Add(g);
                            try { await Task.Delay(500, sampling.Token).ConfigureAwait(false); } catch (TaskCanceledException) { }
                        }
                    }, CancellationToken.None);
                continue;
            }
            last = n;
            speeds.Add(n.Tokens / Math.Max(0.001, sw.Elapsed.TotalSeconds));
            if (n.PromptPerSecond is { } p) prompts.Add(p);
            if (n.TtftMs is { } f) ttfts.Add(f);
        }
        }
        finally
        {
            sampling.Cancel();
            if (sampler is not null) await sampler.ConfigureAwait(false);
        }
        var (temp, watts) = Summarize(readings);
        var result = new SpeedResult(DateTime.Now, model, mtpSource, gufoVersion, context, sessions,
            Math.Round(Median(speeds), 1), last.Tokens, last.DraftTokens, last.DraftAccepted, Util.PowerState.Current(),
            quantization, prompts.Count > 0 ? Math.Round(Median(prompts)) : null, ttfts.Count > 0 ? Math.Round(Median(ttfts)) : null, gpuUsedMiB, Util.GpuDriver.Current(), temp, watts);
        Save(result);
        return result;
    }

    /// <summary>The hottest temperature and the average power of the readings taken during the runs.</summary>
    public static (double? TempC, double? Watts) Summarize(IReadOnlyList<Util.GpuReading> readings)
    {
        var temps = readings.Select(r => r.Hottest).OfType<double>().ToList();
        var watts = readings.Select(r => r.Watts).OfType<double>().ToList();
        return (temps.Count > 0 ? Math.Round(temps.Max()) : null, watts.Count > 0 ? Math.Round(watts.Average()) : null);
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
