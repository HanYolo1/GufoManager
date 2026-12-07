using GufoManager.Core.Servers;

namespace GufoManager.Tests;

/// <summary>0.18.0: "Stop all" on the Server page and in the tray.</summary>
public class StopAllTests
{
    private static readonly ServerNow[] Now =
    {
        new("text", "Text server (qwen4)", true, "1 request in progress"),
        new("tts", "Speech (port 8082)", true),
        new("asr", "Speech to text (port 8085)", false),
    };

    [Fact]
    public void StopsOnlyWhatRunsAndStartsNothing()
    {
        var plan = ProfileSwitch.StopAll(Now);
        Assert.Equal(new[] { "text", "tts" }, plan.Stop.Select(s => s.Id));
        Assert.Empty(plan.Start);
        Assert.Empty(plan.Keep);
        Assert.True(plan.CutsSomethingOff);
        Assert.False(ProfileSwitch.StopAll(new[] { Now[1] }).CutsSomethingOff);
        Assert.Empty(ProfileSwitch.StopAll(new[] { Now[2] }).Stop);
    }

    [Fact]
    public void TheQuestionListsWhatStopsAndWhatItCutsOff()
    {
        var q = ProfileSwitch.StopAllPreview(ProfileSwitch.StopAll(Now), Array.Empty<string>());
        Assert.StartsWith("Stop all 2 servers Gufo Manager runs?", q);
        Assert.Contains("Text server (qwen4) (1 request in progress)", q);
        Assert.Contains("Speech (port 8082)", q);
        Assert.DoesNotContain("Speech to text", q);
        Assert.Contains("cuts off", q);
        Assert.DoesNotContain("other apps", q);
    }

    [Fact]
    public void ServersOtherAppsStartedAreAskedAboutSeparately()
    {
        var outside = new[] { "Embeddings on port 8083 (embeddinggemma-2), started by hermes.exe" };
        var q = ProfileSwitch.StopAllPreview(ProfileSwitch.StopAll(new[] { Now[1] }), outside);
        Assert.StartsWith("Stop all 1 server Gufo Manager runs?", q);
        Assert.Contains("Servers started by other apps (1) aren't included", q);
        var second = ProfileSwitch.StopOutsidePreview(outside);
        Assert.StartsWith("Also stop this server started by other apps?", second);
        Assert.Contains("hermes.exe", second);
        Assert.Contains("Manage this server", second);
    }
}
