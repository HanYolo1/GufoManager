using GufoManager.Core.Servers;
using Xunit;

namespace GufoManager.Tests;

public class AppConnectionsClearTests
{
    [Fact]
    public void Clear_forgets_only_the_apps_seen_earlier()
    {
        var apps = new AppConnections();
        var t = new DateTime(2026, 12, 19, 10, 0, 0);
        apps.Record(new Dictionary<int, ServerUse> { [8080] = new ServerUse(new Dictionary<int, int> { [1] = 1, [2] = 1 }, 0) }, pid => pid == 1 ? "code" : "hermes", t);
        apps.Record(new Dictionary<int, ServerUse> { [8080] = new ServerUse(new Dictionary<int, int> { [1] = 1 }, 0) }, pid => "code", t.AddMinutes(1));
        Assert.Equal(1, apps.ForgetEarlier());
        var left = apps.List(t.AddMinutes(1));
        Assert.Single(left);
        Assert.Equal("code", left[0].Program);
    }
}
