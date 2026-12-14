using GufoManager.Core.Servers;
using Xunit;

namespace GufoManager.Tests;

public class OtherServersHealthTests
{
    private static readonly DateTime At = new(2026, 12, 13, 19, 35, 4);

    [Fact]
    public void ServerThatHasNotAnsweredYetIsLoading() =>
        Assert.Equal("loading, not answering yet (19:35)", ServerManager.HealthText(false, false, At));

    [Fact]
    public void ServerThatStoppedAnsweringSaysSo() =>
        Assert.Equal("not answering (19:35)", ServerManager.HealthText(false, true, At));

    [Fact]
    public void AnsweringServer() =>
        Assert.Equal("answering (19:35)", ServerManager.HealthText(true, true, At));

    [Fact]
    public void FailedCheckIsRetriedSoon() =>
        Assert.True(ServerManager.RecheckFailedAfter < ServerManager.RecheckRunningAfter);
}
