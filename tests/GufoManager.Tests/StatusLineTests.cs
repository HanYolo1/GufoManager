using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>0.48.0: the Overview's "Is everything OK?" line.</summary>
public class StatusLineTests
{
    private static StatusFacts Good(int running = 2) =>
        new(running, 18L << 30, false, 90, null, null, Array.Empty<string>(), Array.Empty<string>(), null);

    [Fact]
    public void All_good_is_one_line_with_no_items()
    {
        var s = StatusLine.Build(Good());
        Assert.True(s.AllGood);
        Assert.Equal("All good: 2 servers running, 18.0 GB free, no updates.", s.Line);
        Assert.Empty(s.Items);
        Assert.Equal("All good: 1 server running, 18.0 GB free, Gufo 0.43.0 is available.", StatusLine.Build(Good(1) with { GufoUpdate = "0.43.0" }).Line);
        Assert.Equal("All good: no servers running, Gufo 0.43.0 and Gufo Manager 0.48.0 are available.",
            StatusLine.Build(Good(0) with { FreeBytes = null, GufoUpdate = "0.43.0", AppUpdate = "0.48.0" }).Line);
    }

    [Fact]
    public void Problems_open_a_list_each_with_where_to_fix_it()
    {
        var s = StatusLine.Build(Good() with
        {
            OverWarning = true, AppProblems = new[] { "Hermes", "Continue", "OpenCode" }, ModelProblems = new[] { "Qwen4 35B" }, LowDisk = 12L << 30,
        });
        Assert.False(s.AllGood);
        Assert.StartsWith("4 things need you: 2 servers running", s.Line);
        Assert.Equal(new[] { "Server", "Connect apps", "Models", "Models" }, s.Items.Select(i => i.PageName));
        Assert.Equal("Hermes, Continue and 1 more have settings that no longer match your servers.", s.Items[1].Text);
        Assert.Equal("Qwen4 35B failed its file check.", s.Items[2].Text);
        Assert.StartsWith("1 thing needs you", StatusLine.Build(Good() with { AppProblems = new[] { "Hermes" } }).Line);
    }
}
