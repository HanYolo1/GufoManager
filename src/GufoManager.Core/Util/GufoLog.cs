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