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