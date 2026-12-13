using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;
using Xunit;

namespace GufoManager.Tests;

/// <summary>0.38.0: the AMD driver with each speed measurement, and the check after a driver update.</summary>
public class DriverWatchTests
{
    private const string Old = "26.11.2 (32.0.32029.2010)", New = "26.12.1 (32.0.32100.1000)";

    private static SpeedResult R(int day, double tps, string? gufo = "0.42.0", string? driver = Old) =>
        new(new DateTime(2026, 12, day, 12, 0, 0), "qwen4-35b-a3b", "mtp", gufo, 131072, 2, tps, 400, null, null, "mains", GpuDriver: driver);

    [Fact]
    public void Describes_the_driver()
    {
        Assert.Equal("26.11.2 (32.0.32029.2010)", GpuDriver.Describe("26.11.2", "32.0.32029.2010"));
        Assert.Equal("32.0.32029.2010", GpuDriver.Describe(null, "32.0.32029.2010"));
        Assert.Null(GpuDriver.Describe(" ", null));
    }

    [Fact]
    public void A_clear_drop_after_a_driver_update_is_found()
    {
        var history = new[] { R(1, 80, driver: Old), R(5, 84, driver: Old), R(6, 99, gufo: "0.41.0", driver: Old) };
        var now = R(10, 60, driver: New);
        Assert.True(SpeedRegression.HasEarlierOnDriver(history, "qwen4-35b-a3b", "0.42.0", Old));
        var drop = SpeedRegression.CheckDriver(history, now, Old);
        Assert.NotNull(drop);
        Assert.Equal(84, drop!.Before.TokensPerSecond);   // the latest on the same Gufo, not the other Gufo's 99
        Assert.Contains("slower after the AMD driver update", SpeedRegression.DescribeDriver(drop));
        Assert.Contains("26.11.2", SpeedRegression.DescribeDriver(drop));
        Assert.Null(SpeedRegression.CheckDriver(history, R(10, 80, driver: New), Old));   // within the usual spread
    }

    [Fact]
    public void Older_results_without_a_driver_are_not_compared() =>
        Assert.False(SpeedRegression.HasEarlierOnDriver(new[] { R(1, 80, driver: null) }, "qwen4-35b-a3b", "0.42.0", Old));

    [Fact]
    public void The_gufo_check_skips_a_baseline_on_another_driver()
    {
        var history = new[] { R(1, 90, gufo: "0.41.0", driver: Old), R(2, 95, gufo: "0.41.0", driver: New) };
        Assert.Equal(95, SpeedRegression.Baseline(history, R(10, 60, driver: New))!.TokensPerSecond);
        Assert.Null(SpeedRegression.Baseline(new[] { R(1, 90, gufo: "0.41.0", driver: Old) }, R(10, 60, driver: New)));
        Assert.NotNull(SpeedRegression.Baseline(new[] { R(1, 90, gufo: "0.41.0", driver: null) }, R(10, 60, driver: New)));
    }

    [Fact]
    public void Benchmarks_show_and_compare_the_driver()
    {
        var a = BenchmarkRun.From(R(1, 80, driver: Old));
        var b = BenchmarkRun.From(R(2, 60, driver: New));
        Assert.Contains("AMD driver 26.11.2", a.Detail);
        var c = Benchmarks.Compare(a, b);
        Assert.Contains("AMD driver", c.Warning);
    }

    [Fact]
    public void The_driver_is_about_this_pc_not_a_setting() =>
        Assert.DoesNotContain("26.11.2", SettingsTransfer.Export(new AppSettings { LastGpuDriver = Old }));
}
