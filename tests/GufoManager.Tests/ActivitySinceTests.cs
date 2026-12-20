using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>Ideas: "Since you were away" on the Activity page.</summary>
public class ActivitySinceTests
{
    private static ActivityEntry E(int minute, string text, bool problem = false) => new(new DateTime(2026, 12, 3, 14, minute, 0), text, problem);

    [Fact]
    public void Counts_what_happened_since_the_last_look_and_lists_the_problems()
    {
        var newestFirst = new[] { E(50, "Run: Coder"), E(40, "Voice stopped by itself", true), E(30, "Gateway on"), E(10, "Old problem", true) };
        var (line, problems) = ActivitySince.Summary(newestFirst, new DateTime(2026, 12, 3, 14, 20, 0));
        Assert.StartsWith("3 entries since ", line);
        Assert.EndsWith(", 1 of them a problem:", line);
        Assert.Single(problems);
        Assert.Contains("Voice stopped by itself", problems[0]);
    }

    [Fact]
    public void Says_nothing_the_first_time_or_when_nothing_happened()
    {
        var newestFirst = new[] { E(10, "Run: Coder") };
        Assert.Equal("", ActivitySince.Summary(newestFirst, null).Line);
        Assert.Equal("", ActivitySince.Summary(newestFirst, new DateTime(2026, 12, 3, 15, 0, 0)).Line);
        Assert.EndsWith("none of them a problem.", ActivitySince.Summary(newestFirst, new DateTime(2026, 12, 3, 14, 0, 0)).Line);
    }

    [Fact]
    public void Lists_at_most_three_problems_then_how_many_more()
    {
        var newestFirst = Enumerable.Range(0, 5).Select(i => E(50 - i, $"Crash {i}", true)).ToList();
        var (line, problems) = ActivitySince.Summary(newestFirst, new DateTime(2026, 12, 3, 14, 0, 0));
        Assert.EndsWith("5 of them problems:", line);
        Assert.Equal(4, problems.Count);
        Assert.Equal("and 2 more (Problems shows them all)", problems[3]);
    }
}
