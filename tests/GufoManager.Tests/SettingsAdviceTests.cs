using GufoManager.Core.Util;

namespace GufoManager.Tests;

public class SettingsAdviceTests
{
    private static string Received(int id) =>
        $"2026-12-06 10:00:{id % 60:00} [INFO] [http] request=r{id} event=received method=POST path=/v1/chat/completions body_bytes=900";
    private static string Completed(int id, int prompt, int generated) =>
        $"2026-12-06 10:00:{id % 60:00} [INFO] [http] request=r{id} event=completed method=POST path=/v1/chat/completions status=200 duration_ms=900 outcome=completed prompt_tokens={prompt} generated_tokens={generated}";

    /// <summary><paramref name="count"/> requests one after another, the largest with 9000 + 1000 tokens.</summary>
    private static List<GufoLogLine> OneAtATime(int count)
    {
        var lines = new List<string> { "==== started 2026-12-06 09:59:00 ====" };
        for (int i = 1; i <= count; i++) { lines.Add(Received(i)); lines.Add(Completed(i, i == 3 ? 9000 : 500, i == 3 ? 1000 : 100)); }
        return lines.Select(GufoLog.Parse).ToList();
    }

    [Fact]
    public void MeasuresTheLargestRequestAndHowManyRanAtOnce()
    {
        var m = SettingsAdvice.Measure(OneAtATime(25));
        Assert.Equal(25, m.Requests);
        Assert.Equal(10_000, m.LargestTokens);
        Assert.Equal(1, m.MostAtOnce);
    }

    [Fact]
    public void CountsOverlappingRequestsAndStartsAgainAfterARestart()
    {
        var lines = new[] { Received(1), Received(2), Received(3), Completed(1, 10, 1), Completed(2, 10, 1), Completed(3, 10, 1),
                            "==== started 2026-12-06 11:00:00 ====", Received(1), Received(2) }.Select(GufoLog.Parse).ToList();
        Assert.Equal(3, GufoLog.MostOpen(lines));
    }

    [Fact]
    public void WaitsForEnoughRequests()
    {
        var advice = SettingsAdvice.Advise(SettingsAdvice.Measure(OneAtATime(5)), 131_072, 2);
        Assert.Contains("Not enough to go on yet", Assert.Single(advice));
    }

    [Fact]
    public void SuggestsASmallerContextAndOneSessionWhenLittleIsUsed()
    {
        var advice = SettingsAdvice.Advise(SettingsAdvice.Measure(OneAtATime(25)), 131_072, 2);
        Assert.Equal(2, advice.Count);
        Assert.Contains("A context of 32k", advice[0]);
        Assert.Contains("1 session would leave GPU memory free", advice[1]);
    }

    [Fact]
    public void WarnsNearTheLimitAndWhenRequestsWait()
    {
        var advice = SettingsAdvice.Advise(new UsageMeasure(30, 11_000, 3, null), 12_288, 1);
        Assert.Contains("a larger context would help", advice[0]);
        Assert.Contains("the others waited", advice[1]);
    }

    [Theory]
    [InlineData(1_000, 8 * 1024)]
    [InlineData(10_000, 32 * 1024)]
    [InlineData(16_384, 32 * 1024)]
    public void SmallerIsAtLeastTwiceTheLargest(int tokens, int expected) => Assert.Equal(expected, SettingsAdvice.Smaller(tokens));
}
