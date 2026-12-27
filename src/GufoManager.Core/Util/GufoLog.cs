using System.Text.RegularExpressions;

namespace GufoManager.Core.Util;

public enum LogLevel { Info, Warn, Error, Other }

public enum LogFilter { All, Requests, Errors }

/// <summary>One line of a Gufo server log, e.g. "2026-12-05 03:15:36 [INFO] [loader] event=load_completed ...".</summary>
public sealed record GufoLogLine(string Text, LogLevel Level, string? Category, bool IsHealthCheck)
{
    public bool IsRequest => Category == "http";
    /// <summary>Gufo Manager's own "==== time  gufo serve ..." line, written at each start.</summary>
    public bool IsStartMarker => Text.StartsWith("==== ", StringComparison.Ordinal);
}

/// <summary>A request the server received and hasn't finished: its id, path and the time it arrived ("16:41:46").</summary>
public sealed record OpenRequest(string Id, string Path, string? Time);

/// <summary>A request the server finished: when ("16:49:06"), its path, and what Gufo logged about it.</summary>
public sealed record FinishedRequest(string? Time, string Path, int? GeneratedTokens, double? DecodeTps, double? DurationMs,
    string Id = "", int? PromptTokens = null)
{
    /// <summary>Whether it was answered (status 2xx).</summary>
    public bool Ok { get; init; } = true;
    public int? Status { get; init; }
    /// <summary>Gufo's error code, or how it ended ("disconnected"), when it wasn't answered.</summary>
    public string? Problem { get; init; }
    public double? QueueMs { get; init; }
    /// <summary>From arriving to the first word, waiting included.</summary>
    public double? FirstWordMs { get; init; }
    public int? CachedTokens { get; init; }
    public double? PromptTps { get; init; }
    /// <summary>Percent of the speed-up's guesses that were right.</summary>
    public double? Acceptance { get; init; }
}

/// <summary>What a text server settled on when it loaded (Gufo's load_completed line).</summary>
public sealed record LoadSummary(int? Context, int? Sessions, string? Speculative, int? GpuUsedMiB, int? GpuTotalMiB = null);

/// <summary>Reads Gufo's key=value log lines so the log view can colour and filter them.</summary>
public static partial class GufoLog
{
    /// <summary>
    /// The last load_completed line since the last start marker, as Gufo reports it:
    /// context_tokens, sessions, speculative and gpu_device_used_mib. Null if the current run hasn't loaded.
    /// </summary>
    public static LoadSummary? LastLoad(IReadOnlyList<GufoLogLine> lines)
    {
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            var t = lines[i].Text;
            if (lines[i].IsStartMarker) return null;
            if (!t.Contains("event=load_completed", StringComparison.Ordinal)) continue;
            string? Value(string key)
            {
                var m = System.Text.RegularExpressions.Regex.Match(t, @"(?:^|\s)" + key + @"=(\S+)");
                return m.Success ? m.Groups[1].Value : null;
            }
            int? Int(string key) => int.TryParse(Value(key), out var v) ? v : null;
            return new LoadSummary(Int("context_tokens"), Int("sessions"), Value("speculative"), Int("gpu_device_used_mib"), Int("gpu_device_total_mib"));
        }
        return null;
    }

    /// <summary>
    /// Requests the server has received but not finished, since the last start marker: Gufo logs
    /// "request=r12 event=received" and later another event (completed, failed...) for the same id.
    /// Status checks (GET /v1/models) don't count.
    /// </summary>
    public static IReadOnlyList<OpenRequest> OpenRequests(IReadOnlyList<GufoLogLine> lines)
    {
        var open = new Dictionary<string, OpenRequest>();
        foreach (var l in lines)
        {
            if (l.IsStartMarker) { open.Clear(); continue; }
            if (!l.IsRequest || l.IsHealthCheck) continue;
            var m = RequestRegex().Match(l.Text);
            if (!m.Success) continue;
            var id = m.Groups[1].Value;
            if (m.Groups[2].Value == "received")
            {
                if (l.Text.Contains("path=/v1/models", StringComparison.Ordinal)) continue;
                var path = PathRegex().Match(l.Text);
                var time = TimeRegex().Match(l.Text);
                open[id] = new OpenRequest(id, path.Success ? path.Groups[1].Value : "", time.Success ? time.Groups[1].Value : null);
            }
            else open.Remove(id);
        }
        return open.Values.ToList();
    }


    /// <summary>The most requests in progress at the same time anywhere in the lines (counted again after each start).</summary>
    public static int MostOpen(IReadOnlyList<GufoLogLine> lines)
    {
        var open = new HashSet<string>(StringComparer.Ordinal);
        int most = 0;
        foreach (var l in lines)
        {
            if (l.IsStartMarker) { open.Clear(); continue; }
            if (!l.IsRequest || l.IsHealthCheck) continue;
            var m = RequestRegex().Match(l.Text);
            if (!m.Success) continue;
            if (m.Groups[2].Value == "received")
            {
                if (l.Text.Contains("path=/v1/models", StringComparison.Ordinal)) continue;
                open.Add(m.Groups[1].Value);
                most = Math.Max(most, open.Count);
            }
            else open.Remove(m.Groups[1].Value);
        }
        return most;
    }
    /// <summary>The same, read from the end of a log file (empty if there's no log).</summary>
    public static IReadOnlyList<OpenRequest> OpenRequestsIn(string logFile) =>
        File.Exists(logFile)
            ? OpenRequests(FileTail.Read(logFile, 192 * 1024).Split('\n')
                .Select(l => { l = l.TrimEnd('\r'); var i = l.LastIndexOf('\r'); return Parse(i >= 0 ? l[(i + 1)..] : l); }).ToList())
            : Array.Empty<OpenRequest>();

    /// <summary>"1 request in progress (since 16:41:46)" or "3 requests in progress (the oldest since 16:41:46)".</summary>
    public static string Describe(IReadOnlyList<OpenRequest> open)
    {
        if (open.Count == 0) return "";
        var since = open.Select(o => o.Time).FirstOrDefault(t => t is not null);
        return open.Count == 1
            ? $"1 request in progress{(since is null ? "" : $" (since {since})")}"
            : $"{open.Count} requests in progress{(since is null ? "" : $" (the oldest since {since})")}";
    }

    /// <summary>
    /// The last request the server finished (status 2xx, not a status check) since the last start marker, with
    /// what Gufo logged about it: generated_tokens, decode_tps and duration_ms. Null when there's none.
    /// </summary>
    public static FinishedRequest? LastFinished(IReadOnlyList<GufoLogLine> lines)
    {
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            if (lines[i].IsStartMarker) return null;
            if (AsFinished(lines[i]) is { } f) return f;
        }
        return null;
    }

    /// <summary>
    /// Every request the lines show finished well (status 2xx, not a status check), oldest first, with its id and
    /// tokens. Request ids start again at r1 after each start, so (time, id) tells two apart.
    /// </summary>
    public static IReadOnlyList<FinishedRequest> Finished(IReadOnlyList<GufoLogLine> lines) =>
        lines.Select(AsFinished).OfType<FinishedRequest>().ToList();

    /// <summary>The same, with the ones that failed or whose app hung up. Programs only looking around (GET) don't count.</summary>
    public static IReadOnlyList<FinishedRequest> Ended(IReadOnlyList<GufoLogLine> lines) =>
        lines.Select(l => AsFinished(l) ?? AsFailed(l)).OfType<FinishedRequest>().ToList();

    private static FinishedRequest? AsFailed(GufoLogLine l)
    {
        if (!l.IsRequest || l.IsHealthCheck) return null;
        var m = RequestRegex().Match(l.Text);
        if (!m.Success || m.Groups[2].Value == "received" || Value(l.Text, "method") is null or "GET") return null;
        int? status = int.TryParse(Value(l.Text, "status"), out var st) ? st : null;
        var outcome = Value(l.Text, "outcome");
        if (status is null && outcome is null) return null;   // a step on the way, not its end
        if (status is >= 200 and < 300) return null;
        var time = TimeRegex().Match(l.Text);
        return new FinishedRequest(time.Success ? time.Groups[1].Value : null, Value(l.Text, "path") ?? "", null, null, Number(l.Text, "duration_ms"), m.Groups[1].Value)
        { Ok = false, Status = status, Problem = Value(l.Text, "error_code") ?? (outcome is "completed" ? null : outcome) };
    }

    private static double? Number(string text, string key) =>
        double.TryParse(Value(text, key), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) && v >= 0 ? v : null;

    private static FinishedRequest? AsFinished(GufoLogLine l)
    {
        if (!l.IsRequest || l.IsHealthCheck) return null;
        var m = RequestRegex().Match(l.Text);
        if (!m.Success || m.Groups[2].Value != "completed") return null;
        if (l.Text.Contains("path=/v1/models", StringComparison.Ordinal)) return null;
        if (Value(l.Text, "status") is not { } st || !st.StartsWith('2')) return null;
        var time = TimeRegex().Match(l.Text);
        var num = System.Globalization.NumberStyles.Float;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return new FinishedRequest(time.Success ? time.Groups[1].Value : null, Value(l.Text, "path") ?? "",
            int.TryParse(Value(l.Text, "generated_tokens"), out var g) ? g : null,
            double.TryParse(Value(l.Text, "decode_tps"), num, inv, out var tps) ? tps : null,
            double.TryParse(Value(l.Text, "duration_ms"), num, inv, out var ms) ? ms : null,
            m.Groups[1].Value,
            int.TryParse(Value(l.Text, "prompt_tokens"), out var pt) ? pt : null)
        {
            Status = int.TryParse(st, out var code) ? code : null, QueueMs = Number(l.Text, "queue_ms"), FirstWordMs = Number(l.Text, "ttft_ms"),
            CachedTokens = int.TryParse(Value(l.Text, "cached_tokens"), out var cached) ? cached : null, PromptTps = Number(l.Text, "prefill_tps"),
            Acceptance = Number(l.Text, "acceptance_pct"),
        };
    }

    /// <summary>The lines at the end of a log file (empty if there's none), parsed.</summary>
    public static IReadOnlyList<GufoLogLine> Tail(string logFile, int bytes = 192 * 1024) =>
        File.Exists(logFile)
            ? FileTail.Read(logFile, bytes).Split('\n')
                .Select(l => { l = l.TrimEnd('\r'); var i = l.LastIndexOf('\r'); return Parse(i >= 0 ? l[(i + 1)..] : l); }).ToList()
            : Array.Empty<GufoLogLine>();

    private static string? Value(string text, string key)
    {
        var m = Regex.Match(text, @"(?:^|\s)" + key + @"=(\S+)");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>
    /// A card's activity line: "Working on 1 request · 45 s" while requests are open, else
    /// "Last answer at 16:49: 530 tokens, 68 tokens/s" (or "Last request at 16:49 took 38 s"), else "".
    /// Gufo logs a request when it arrives and when it ends, nothing in between, so there's no live speed.
    /// (Who is connected shows on its own line of the card.)
    /// </summary>
    public static string Activity(IReadOnlyList<OpenRequest> open, FinishedRequest? last, DateTime now)
    {
        if (open.Count > 0)
        {
            var oldest = open.Select(o => Since(o.Time, now)).Where(t => t is not null).Select(t => t!.Value).DefaultIfEmpty(TimeSpan.Zero).Max();
            return open.Count == 1 ? $"Working on 1 request  ·  {Elapsed(oldest)}" : $"Working on {open.Count} requests  ·  the oldest {Elapsed(oldest)}";
        }
        if (last is null) return "";
        var at = last.Time is { Length: >= 5 } t ? t[..5] : null;
        if (last.GeneratedTokens is { } n)
            return $"Last answer{(at is null ? "" : $" at {at}")}: {n:N0} tokens" + (last.DecodeTps is { } tps ? $", {tps:0} tokens/s" : "");
        return $"Last request{(at is null ? "" : $" at {at}")}" + (last.DurationMs is { } ms ? $" took {Elapsed(TimeSpan.FromMilliseconds(ms))}" : "");
    }

    /// <summary>How long ago a log time of day ("16:41:46") was; a time later than now is taken as yesterday's.</summary>
    public static TimeSpan? Since(string? time, DateTime now)
    {
        if (!TimeSpan.TryParseExact(time, @"hh\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture, out var tod)) return null;
        var at = now.Date + tod;
        if (at > now + TimeSpan.FromMinutes(1)) at -= TimeSpan.FromDays(1);
        return at > now ? TimeSpan.Zero : now - at;
    }

    /// <summary>"45 s", "3 min", "1 h 5 min"; under a second shows as "0.4 s".</summary>
    public static string Elapsed(TimeSpan t) =>
        t < TimeSpan.FromSeconds(1) ? $"{t.TotalSeconds:0.0} s" :
        t < TimeSpan.FromMinutes(1) ? $"{(int)t.TotalSeconds} s" :
        t < TimeSpan.FromHours(1) ? $"{(int)t.TotalMinutes} min" :
        $"{(int)t.TotalHours} h {t.Minutes} min";

    /// <summary>When the line was written (Gufo's "2026-12-05 14:19:23" prefix), or null for lines without one.</summary>
    public static DateTime? TimeOf(GufoLogLine l) =>
        l.Text.Length >= 19 && DateTime.TryParseExact(l.Text[..19], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    /// <summary>
    /// The log search: lines since <paramref name="since"/> that contain <paramref name="search"/> (any case). A request
    /// id on its own ("r21") finds that request's lines only. Start markers show only when nothing is searched.
    /// </summary>
    public static bool Matches(GufoLogLine l, string? search, DateTime? since)
    {
        bool searching = !string.IsNullOrWhiteSpace(search);
        if (l.IsStartMarker) return !searching;
        if (since is { } s && TimeOf(l) is { } t && t < s) return false;
        if (!searching) return true;
        var q = search!.Trim();
        return RequestIdRegex().IsMatch(q)
            ? RequestRegex().Match(l.Text) is { Success: true } m && m.Groups[1].Value == q
            : l.Text.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"^r\d+$")]
    private static partial Regex RequestIdRegex();

    [GeneratedRegex(@"(?:^|\s)request=(\S+)\s+event=(\S+)")]
    private static partial Regex RequestRegex();
    [GeneratedRegex(@"(?:^|\s)path=(\S+)")]
    private static partial Regex PathRegex();
    [GeneratedRegex(@"^\d{4}-\d\d-\d\d[ T](\d\d:\d\d:\d\d)")]
    private static partial Regex TimeRegex();

    public static GufoLogLine Parse(string text)
    {
        var m = LineRegex().Match(text);
        if (!m.Success)
        {
            // Lines without Gufo's prefix: Rust panics and other raw output.
            var lvl = text.Contains("panicked", StringComparison.OrdinalIgnoreCase) || text.StartsWith("error", StringComparison.OrdinalIgnoreCase)
                ? LogLevel.Error : LogLevel.Other;
            return new GufoLogLine(text, lvl, null, false);
        }
        var level = m.Groups[1].Value.ToUpperInvariant() switch
        {
            "INFO" or "DEBUG" or "TRACE" => LogLevel.Info,
            "WARN" or "WARNING" => LogLevel.Warn,
            "ERROR" or "FATAL" or "CRITICAL" => LogLevel.Error,
            _ => LogLevel.Other,
        };
        var category = m.Groups[2].Success ? m.Groups[2].Value : null;
        // Status checks (Gufo Manager's own, and any app's) ask GET /v1/models; they say nothing new.
        // While a model loads, a check can time out and is logged as a WARN "outcome=disconnected":
        // still a status check. Server errors (status=5xx) are not hidden.
        bool health = category == "http" && text.Contains("method=GET", StringComparison.Ordinal)
                      && text.Contains("path=/v1/models", StringComparison.Ordinal) && !text.Contains("status=5", StringComparison.Ordinal)
                      && level is LogLevel.Info or LogLevel.Warn;
        return new GufoLogLine(text, level, category, health);
    }

    public static bool Shows(GufoLogLine l, LogFilter filter, bool hideHealthChecks)
    {
        if (l.IsStartMarker) return true;
        if (hideHealthChecks && l.IsHealthCheck) return false;
        return filter switch
        {
            LogFilter.Requests => l.IsRequest,
            LogFilter.Errors => l.Level is LogLevel.Warn or LogLevel.Error,
            _ => true,
        };
    }

    [GeneratedRegex(@"^\d{4}-\d\d-\d\d[ T][\d:.]+Z?\s+\[(\w+)\](?:\s+\[([\w.-]+)\])?")]
    private static partial Regex LineRegex();
}