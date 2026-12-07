using GufoManager.Core.Servers;

namespace GufoManager.Tests;

public class SpeedRegressionTests
{
    private static SpeedResult R(int day, string version, double tps, string model = "qwen", int context = 65536, string? power = null) =>
        new(new DateTime(2026, 12, day, 12, 0, 0), model, "MTP part of the main weights", version, context, 2, tps, 400, null, null, power);

    [Fact]
    public void FlagsAClearDropAgainstTheLastOlderVersion()
    {
        var history = new[] { R(1, "0.39.0", 60), R(3, "0.40.0", 50) };
        var drop = SpeedRegression.Check(history, R(5, "0.41.0", 40));
        Assert.NotNull(drop);
        Assert.Equal(50, drop.Before.TokensPerSecond);
        Assert.Equal(0.8, drop.Share, 3);
        Assert.Contains("20% slower", SpeedRegression.Describe(drop));
        Assert.Contains("0.40.0", SpeedRegression.Describe(drop));
    }

    [Fact]
    public void SmallDifferencesAreNotASlowdown() =>
        Assert.Null(SpeedRegression.Check(new[] { R(3, "0.40.0", 50) }, R(5, "0.41.0", 44)));

    [Fact]
    public void ComparesOnlyTheSameSetup()
    {
        var now = R(5, "0.41.0", 30);
        Assert.Null(SpeedRegression.Check(new[] { R(3, "0.40.0", 50, model: "other") }, now));
        Assert.Null(SpeedRegression.Check(new[] { R(3, "0.40.0", 50, context: 131072) }, now));
        Assert.Null(SpeedRegression.Check(new[] { R(3, "0.40.0", 50, power: "on battery") }, now));
        Assert.Null(SpeedRegression.Check(new[] { R(3, "0.41.0", 50) }, now));   // same version: not Gufo's doing
    }

    [Fact]
    public void ChecksOnlyWhenThereIsSomethingToCompare()
    {
        Assert.False(SpeedRegression.HasEarlier(Array.Empty<SpeedResult>(), "qwen", "0.41.0"));
        Assert.False(SpeedRegression.HasEarlier(new[] { R(3, "0.41.0", 50) }, "qwen", "0.41.0"));
        Assert.True(SpeedRegression.HasEarlier(new[] { R(3, "0.40.0", 50) }, "qwen", "0.41.0"));
    }
}
