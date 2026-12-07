using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

public class LoginStartTests
{
    [Fact]
    public void WaitsOnlyAfterAStartWithWindows()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), LoginStart.Delay(atLogin: true, 60));
        Assert.Equal(TimeSpan.Zero, LoginStart.Delay(atLogin: false, 60));
    }

    [Fact]
    public void KeepsTheDelayBetweenNoneAndTenMinutes()
    {
        Assert.Equal(TimeSpan.Zero, LoginStart.Delay(true, -5));
        Assert.Equal(TimeSpan.FromMinutes(10), LoginStart.Delay(true, 5000));
    }

    [Theory]
    [InlineData(true, true, false, true)]    // on battery, asked to wait: wait
    [InlineData(true, true, true, false)]    // plugged in
    [InlineData(true, true, null, false)]    // Windows can't tell (a desktop): don't hold back
    [InlineData(true, false, false, false)]  // not asked
    [InlineData(false, true, false, false)]  // started by hand
    public void WaitsForPowerOnlyWhenAskedAndOnBattery(bool atLogin, bool onlyOnPower, bool? onPower, bool wait) =>
        Assert.Equal(wait, LoginStart.WaitForPower(atLogin, onlyOnPower, onPower));

    [Fact]
    public void DefaultsToAMinuteAndAnyPower()
    {
        var s = new AppSettings();
        Assert.Equal(60, s.LoginStartDelaySeconds);
        Assert.False(s.LoginStartOnlyOnPower);
    }
}
