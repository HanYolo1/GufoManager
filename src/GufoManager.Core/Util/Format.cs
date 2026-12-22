namespace GufoManager.Core.Util;

public static class Format
{
    /// <summary>0.64.0: time since something started, as a clock: "0:42", "12:05", "1:02:05".</summary>
    public static string Elapsed(TimeSpan t) => t < TimeSpan.Zero ? "0:00"
        : t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";

    /// <summary>Ideas: a span in words: "less than a minute", "12 min", "2 h 5 min", "3 days".</summary>
    public static string Span(TimeSpan t) =>
        t < TimeSpan.FromMinutes(1) ? "less than a minute"
        : t < TimeSpan.FromHours(1) ? $"{(int)t.TotalMinutes} min"
        : t < TimeSpan.FromDays(1) ? $"{(int)t.TotalHours} h" + (t.Minutes > 0 ? $" {t.Minutes} min" : "")
        : (int)t.TotalDays == 1 ? "1 day" : $"{(int)t.TotalDays} days";

    public static string Size(double bytes) => bytes <= 0 ? "" : bytes >= 1e9 ? $"{bytes / 1e9:N1} GB" : $"{bytes / 1e6:N0} MB";

    public static string Duration(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}h{t.Minutes:00}m" :
        t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes}m{t.Seconds:00}s" : $"{Math.Max(0, (int)t.TotalSeconds)}s";

    public static string Speed(double bytesPerSecond) => $"{bytesPerSecond / 1e6:N0} MB/s";

    /// <summary>"today 14:05", "yesterday 09:10", or "3 Dec 2026".</summary>
    public static string When(DateTime t, DateTime? now = null)
    {
        var today = (now ?? DateTime.Now).Date;
        if (t.Date == today) return $"today {t:HH:mm}";
        if (t.Date == today.AddDays(-1)) return $"yesterday {t:HH:mm}";
        return t.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
    }
}
