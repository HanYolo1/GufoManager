using System.Globalization;
using GufoManager.Core.Servers;

namespace GufoManager.Core.Util;

/// <summary>One line of the weekly summary: a heading word ("Use", "Speed"...) and what it says.</summary>
public sealed record WeekLine(string Topic, string Text, bool Problem = false);

/// <summary>The weekly summary for one week (Monday to Sunday).</summary>
public sealed record WeekSummary(DateTime Monday, IReadOnlyList<WeekLine> Lines, bool Quiet)
{
    /// <summary>"14 to 20 Dec".</summary>
    public string Range => (Monday.Month == Monday.AddDays(6).Month ? Monday.Day.ToString(CultureInfo.CurrentCulture) : Monday.ToString("d MMM", CultureInfo.CurrentCulture))
                           + " to " + Monday.AddDays(6).ToString("d MMM", CultureInfo.CurrentCulture);

    /// <summary>The notification's text: the use and problem lines, short.</summary>
    public string Brief => string.Join(" ", Lines.Where(l => l.Topic is "Use" or "Stops" or "Updates").Select(l => l.Text));
}

/// <summary>The models folder for the summary's disk line.</summary>
public sealed record DiskState(long ModelsBytes, long FreeBytes, string Drive);

/// <summary>
/// 0.58.0, the weekly summary (Usage page, and a Monday notification): requests per app, reply speed against the week
/// before, unexpected stops, updates, disk space and models not used lately. Built only from what Gufo Manager already
/// keeps on this PC: usage.json, Activity, the models folder.
/// </summary>
public static class WeeklySummary
{
    /// <summary>A model counts as not used lately after this long without a request (and only once usage goes back that far).</summary>
    public const int UnusedDays = 30;

    public static DateTime MondayOf(DateTime t)
    {
        var d = t.Date;
        return d.AddDays(-(((int)d.DayOfWeek + 6) % 7));
    }

    /// <summary>"2026-W51": the week's key, for "announced once".</summary>
    public static string Key(DateTime monday) => monday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static WeekSummary Build(DateTime monday, IReadOnlyList<UsageRow> usage, IReadOnlyList<ActivityEntry> activity,
        DiskState? disk, IReadOnlyList<string> installedModels)
    {
        var lines = new List<WeekLine>();
        string D(DateTime t) => UsageBook.DayOf(t);
        bool InWeek(UsageRow r, DateTime m) => string.CompareOrdinal(r.Day, D(m)) >= 0 && string.CompareOrdinal(r.Day, D(m.AddDays(7))) < 0;
        var week = usage.Where(r => InWeek(r, monday)).ToList();
        var before = usage.Where(r => InWeek(r, monday.AddDays(-7))).ToList();

        // Use: requests and tokens, the busiest apps.
        int requests = week.Sum(r => r.Requests);
        if (requests == 0) lines.Add(new WeekLine("Use", "No requests were counted."));   // 0.59.2: this week's own count; Use by app has its own period
        else
        {
            var apps = UsageBook.Sum(week).GroupBy(t => AppNames.Display(t.Client), StringComparer.OrdinalIgnoreCase)
                .Select(g => (App: g.Key, Requests: g.Sum(t => t.Requests))).OrderByDescending(a => a.Requests).ToList();
            long tokens = week.Sum(r => r.PromptTokens + r.GeneratedTokens);
            var top = string.Join(", ", apps.Take(3).Select(a => $"{a.App} {a.Requests:N0}"));
            lines.Add(new WeekLine("Use", $"{requests:N0} request{(requests == 1 ? "" : "s")}, {Tokens(tokens)} tokens. Most from: {top}{(apps.Count > 3 ? $" and {apps.Count - 3} more" : "")}."));
        }

        // Speed: generated tokens per second of generating, per server, against the week before.
        var speeds = new List<string>();
        bool slower = false;
        foreach (var g in week.GroupBy(r => r.Server))
        {
            var now = Speed(g);
            if (now is null) continue;
            var then = Speed(before.Where(r => r.Server == g.Key));
            var name = ServerName(g.Key);
            if (then is { } t && t > 0)
            {
                var change = (now.Value - t) / t;
                slower |= change <= -0.10;
                speeds.Add(Math.Abs(change) < 0.05 ? $"{name} {now:N0} tokens/s, as the week before"
                    : $"{name} {now:N0} tokens/s, {Math.Abs(change):P0} {(change < 0 ? "slower" : "faster")} than the week before ({t:N0})");
            }
            else speeds.Add($"{name} {now:N0} tokens/s");
        }
        if (speeds.Count > 0) lines.Add(new WeekLine("Speed", string.Join("; ", speeds) + ".", slower));

        // Unexpected stops, from Activity.
        var inWeek = activity.Where(e => e.Time >= monday && e.Time < monday.AddDays(7)).ToList();
        var stops = inWeek.Where(e => e.Problem && (e.Text.Contains("stopped by itself", StringComparison.Ordinal)
                                                    || e.Text.Contains("stopped unexpectedly", StringComparison.Ordinal)
                                                    || e.Text.Contains("keeps stopping", StringComparison.Ordinal)
                                                    || e.Text.Contains("couldn't be restarted", StringComparison.Ordinal))).ToList();
        lines.Add(stops.Count == 0
            ? new WeekLine("Stops", "No server stopped unexpectedly.")
            : new WeekLine("Stops", $"{stops.Count} unexpected stop{(stops.Count == 1 ? "" : "s")}. Activity on the Help page has each one.", true));

        // Updates done.
        var updates = inWeek.Where(e => e.Text.StartsWith("Gufo updated:", StringComparison.Ordinal)
                                        || e.Text.StartsWith("Gufo Manager updated:", StringComparison.Ordinal))
                            .Select(e => e.Text.Split(':', 2)[0].Trim()).ToList();
        int downloads = inWeek.Count(e => e.Text.StartsWith("Download finished", StringComparison.Ordinal));
        var parts = updates.GroupBy(u => u).Select(g => g.Count() == 1 ? g.Key : $"{g.Key} ({g.Count()} times)").ToList();
        if (downloads > 0) parts.Add($"{downloads} model download{(downloads == 1 ? "" : "s")} finished");
        if (parts.Count > 0) lines.Add(new WeekLine("Updates", Capital(string.Join(", ", parts)) + "."));

        // Disk.
        if (disk is not null)
            lines.Add(new WeekLine("Disk", $"Models take {MemoryPlan.Gb(disk.ModelsBytes)}; {MemoryPlan.Gb(disk.FreeBytes)} free on {disk.Drive}.",
                disk.FreeBytes < 20L * 1073741824));

        // Models not used lately: only once the usage record goes back far enough to say so.
        var end = monday.AddDays(7);
        var oldestDay = usage.Select(r => r.Day).DefaultIfEmpty("").Min(StringComparer.Ordinal)!;
        if (oldestDay.Length > 0 && string.CompareOrdinal(oldestDay, D(end.AddDays(-UnusedDays))) <= 0)
        {
            var used = usage.Where(r => string.CompareOrdinal(r.Day, D(end.AddDays(-UnusedDays))) >= 0)
                            .Select(r => ModelOf(r.Server)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var unused = installedModels.Where(m => !used.Contains(m)).ToList();
            if (unused.Count > 0)
                lines.Add(new WeekLine("Not used", $"No requests in {UnusedDays} days: {string.Join(", ", unused)}. Free up disk space on the Models page shows what removing them would save."));
        }

        bool quiet = requests == 0 && stops.Count == 0 && parts.Count == 0;
        return new WeekSummary(monday, lines, quiet);
    }

    private static double? Speed(IEnumerable<UsageRow> rows)
    {
        double secs = rows.Sum(r => r.DecodeSeconds);
        long tokens = rows.Sum(r => r.TimedTokens);
        return secs > 1 && tokens > 0 ? tokens / secs : null;
    }

    /// <summary>"Text: qwen4-35b-a3b-q8" to "qwen4-35b-a3b-q8"; the server label the usage book keeps.</summary>
    public static string ModelOf(string server) => server.Contains(": ", StringComparison.Ordinal) ? server[(server.IndexOf(": ", StringComparison.Ordinal) + 2)..] : server;
    private static string ServerName(string server) => ModelOf(server);

    private static string Tokens(long n) => n >= 1_000_000 ? $"{n / 1e6:0.#} million" : n >= 10_000 ? $"{n / 1000.0:N0} thousand" : n.ToString("N0", CultureInfo.CurrentCulture);
    private static string Capital(string t) => t.Length == 0 ? t : char.ToUpperInvariant(t[0]) + t[1..];
}
