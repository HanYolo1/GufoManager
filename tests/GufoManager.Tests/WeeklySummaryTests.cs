using GufoManager.Core.Servers;
using GufoManager.Core.Util;
using Xunit;

namespace GufoManager.Tests;

public class WeeklySummaryTests
{
    private static readonly DateTime Monday = new(2026, 12, 14);
    private static UsageRow Row(string day, string client, int req, double secs = 0, long timed = 0, string server = "Text: qwen4-35b-a3b-q8") =>
        new(day, server, client, req, req * 100, req * 50, secs, timed);

    [Fact]
    public void Weeks_start_on_Monday()
    {
        Assert.Equal(Monday, WeeklySummary.MondayOf(new DateTime(2026, 12, 20, 23, 0, 0)));
        Assert.Equal(Monday, WeeklySummary.MondayOf(Monday.AddHours(1)));
        Assert.Equal(new DateTime(2026, 12, 28), WeeklySummary.MondayOf(new DateTime(2027, 1, 1)));
    }

    [Fact]
    public void Use_names_the_busiest_apps()
    {
        var rows = new[] { Row("2026-12-14", "Notes Assistant", 30), Row("2026-12-15", "Python", 10), Row("2026-12-13", "Hermes", 99) };
        var w = WeeklySummary.Build(Monday, rows, Array.Empty<ActivityEntry>(), null, Array.Empty<string>());
        var use = Assert.Single(w.Lines, l => l.Topic == "Use");
        Assert.StartsWith("40 requests", use.Text);
        Assert.Contains("Most from: Notes Assistant 30, Python 10.", use.Text);
        Assert.False(w.Quiet);
    }

    [Fact]
    public void Speed_is_compared_with_the_week_before()
    {
        var rows = new[]
        {
            Row("2026-12-08", "Python", 5, secs: 10, timed: 1000),   // 100 tokens/s the week before
            Row("2026-12-15", "Python", 5, secs: 10, timed: 800),    // 80 now
        };
        var w = WeeklySummary.Build(Monday, rows, Array.Empty<ActivityEntry>(), null, Array.Empty<string>());
        var speed = Assert.Single(w.Lines, l => l.Topic == "Speed");
        Assert.Equal("qwen4-35b-a3b-q8 80 tokens/s, 20% slower than the week before (100).", speed.Text);
        Assert.True(speed.Problem);
    }

    [Fact]
    public void Stops_and_updates_come_from_Activity()
    {
        var a = new[]
        {
            new ActivityEntry(Monday.AddDays(1), "Gufo server stopped: Text model stopped by itself. The graphics driver reset the GPU.", true),
            new ActivityEntry(Monday.AddDays(2), "Gufo updated: Gufo 0.43.0 is installed"),
            new ActivityEntry(Monday.AddDays(2), "Gufo Manager updated: 0.57.0 to 0.58.0"),
            new ActivityEntry(Monday.AddDays(3), "Download finished: A Gufo model download has finished."),
            new ActivityEntry(Monday.AddDays(-1), "Gufo server stopped: Text model stopped by itself.", true),   // the week before
        };
        var w = WeeklySummary.Build(Monday, Array.Empty<UsageRow>(), a, null, Array.Empty<string>());
        Assert.Equal("1 unexpected stop. Activity on the Help page has each one.", Assert.Single(w.Lines, l => l.Topic == "Stops").Text);
        Assert.Equal("Gufo updated, Gufo Manager updated, 1 model download finished.", Assert.Single(w.Lines, l => l.Topic == "Updates").Text);
    }

    [Fact]
    public void Unused_models_only_once_usage_goes_back_30_days()
    {
        var recent = new[] { Row("2026-12-14", "Python", 1) };
        var installed = new[] { "qwen4-35b-a3b-q8", "qwen27-q8" };
        Assert.DoesNotContain(WeeklySummary.Build(Monday, recent, Array.Empty<ActivityEntry>(), null, installed).Lines, l => l.Topic == "Not used");
        var longer = recent.Append(Row("2026-11-01", "Python", 1, server: "Text: qwen27-q8")).ToArray();
        var w = WeeklySummary.Build(Monday, longer, Array.Empty<ActivityEntry>(), null, installed);
        Assert.Contains("qwen27-q8", Assert.Single(w.Lines, l => l.Topic == "Not used").Text);
    }

    [Fact]
    public void A_week_with_nothing_is_quiet_and_low_disk_is_a_problem()
    {
        var w = WeeklySummary.Build(Monday, Array.Empty<UsageRow>(), Array.Empty<ActivityEntry>(), new DiskState(100L << 30, 10L << 30, "C:"), Array.Empty<string>());
        Assert.True(w.Quiet);
        Assert.True(Assert.Single(w.Lines, l => l.Topic == "Disk").Problem);
        Assert.Equal("14 to 20 Dec", w.Range.Replace("Dec.", "Dec"));
    }

    [Fact]
    public void The_usage_book_keeps_the_time_spent_generating()
    {
        var path = Path.Combine(Path.GetTempPath(), "gm-usage-" + Guid.NewGuid().ToString("N") + ".json");
        var book = new UsageBook(path);
        book.Add(Monday, "Text: m", new CreditedRequest("Python", new FinishedRequest(null, "/v1/chat/completions", 200, 100, 2000)));
        book.Add(Monday, "Text: m", new CreditedRequest("Python", new FinishedRequest(null, "/v1/chat/completions", 50, null, 500)));
        var r = Assert.Single(book.Rows);
        Assert.Equal(2.0, r.DecodeSeconds, 3);
        Assert.Equal(200, r.TimedTokens);
        Assert.Equal(250, r.GeneratedTokens);
    }
}
