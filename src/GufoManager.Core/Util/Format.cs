namespace GufoManager.Core.Util;

public static class Format
{
    public static string Size(double bytes) => bytes <= 0 ? "" : bytes >= 1e9 ? $"{bytes / 1e9:N1} GB" : $"{bytes / 1e6:N0} MB";

    public static string Duration(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}h{t.Minutes:00}m" :
        t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes}m{t.Seconds:00}s" : $"{Math.Max(0, (int)t.TotalSeconds)}s";

    public static string Speed(double bytesPerSecond) => $"{bytesPerSecond / 1e6:N0} MB/s";
}
