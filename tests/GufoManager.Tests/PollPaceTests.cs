using GufoManager.Core.Util;

namespace GufoManager.Tests;

public class PollPaceTests
{
    [Theory]
    [InlineData(true, false, 2)]
    [InlineData(true, true, 2)]
    [InlineData(false, true, 2)]
    [InlineData(false, false, 6)]
    public void SlowsDownOnlyWhenHiddenAndQuiet(bool shown, bool busy, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), PollPace.Next(shown, busy));
}
