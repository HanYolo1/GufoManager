using GufoManager.Core.Util;

namespace GufoManager.Tests;

public class ContextMeterTests
{
    private static FinishedRequest F(int? prompt, int? generated) => new("14:19:23", "/v1/chat/completions", generated, null, null, "r1", prompt);

    [Fact]
    public void ShowsTheLastRequestAgainstTheContext()
    {
        var m = ContextMeter.Describe(F(41_000, 500), 131_072);
        Assert.NotNull(m);
        Assert.StartsWith("Last request: 41k of 128k context", m.Value.Text);
        Assert.False(m.Value.NearLimit);
    }

    [Fact]
    public void WarnsNearTheLimit()
    {
        var m = ContextMeter.Describe(F(120_000, 2_000), 131_072);
        Assert.True(m!.Value.NearLimit);
        Assert.Contains("Close to the limit", m.Value.Text);
    }

    [Fact]
    public void NothingWithoutNumbers()
    {
        Assert.Null(ContextMeter.Describe(null, 131_072));
        Assert.Null(ContextMeter.Describe(F(null, 20), 131_072));
        Assert.Null(ContextMeter.Describe(F(1000, 20), null));
    }
}
