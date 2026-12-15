using System.Globalization;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>Portability: the same results under other cultures, and intervals that survive a clock going back.</summary>
public class CultureAndClockTests
{
    private static T Under<T>(string culture, Func<T> f)
    {
        var (c, ui) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);
            return f();
        }
        finally { (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (c, ui); }
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("tr-TR")]
    public void Server_arguments_rule_times_and_settings_read_the_same_in_other_cultures(string culture)
    {
        static string Args()
        {
            var p = SettingsStore.DefaultTextServer(); p.Model = "qwen4-35b-a3b-q4"; p.Context = 131072; p.Sessions = 2;
            return ServerArgs.Join(ServerArgs.Build(p, null));
        }
        Assert.Equal(Under("en-US", Args), Under(culture, Args));

        Assert.True(Under(culture, () => ProfileRules.TryTime("7:30", out var t) && t == new TimeSpan(7, 30, 0)));

        var s = new AppSettings { GpuTotalBytes = 128L << 30 };
        var json = Under("en-US", () => System.Text.Json.JsonSerializer.Serialize(s, SettingsStore.Json));
        Assert.Equal(json, Under(culture, () => System.Text.Json.JsonSerializer.Serialize(s, SettingsStore.Json)));
        Assert.Equal(128L << 30, Under(culture, () => System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, SettingsStore.Json)!.GpuTotalBytes));
    }

    [Fact]
    public void An_interval_is_due_when_the_clock_goes_back()
    {
        var last = new DateTime(2026, 10, 25, 2, 59, 50);
        Assert.False(Clock.Due(last, last.AddSeconds(5), TimeSpan.FromSeconds(30)));
        Assert.True(Clock.Due(last, last.AddSeconds(30), TimeSpan.FromSeconds(30)));
        // Daylight saving ends: 03:00 becomes 02:00, so "now" is an hour before the last check.
        Assert.True(Clock.Due(last, last.AddHours(-1).AddSeconds(10), TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void A_port_Windows_reserves_is_not_called_taken()
    {
        Assert.Contains("Windows reserves port 50000", ServerManager.PortProblem(50000, new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.AccessDenied)));
        Assert.Equal("another program has port 8080", ServerManager.PortProblem(8080, new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.AddressAlreadyInUse)));
    }
}
