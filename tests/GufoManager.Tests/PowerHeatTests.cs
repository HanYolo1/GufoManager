using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

public class PowerHeatTests
{
    private static SpeedResult Run(DateTime t, double tps, double? temp, double? watts, string power = "plugged in, balanced") =>
        new(t, "Qwen4-35B-A3B", "MTP part of the main weights", "0.42.0", 131072, 2, tps, 400, null, null, power, GpuTempC: temp, GpuWatts: watts);

    [Fact]
    public void A_hot_slower_run_is_explained_by_heat()
    {
        var before = Run(new DateTime(2026, 12, 13, 10, 0, 0), 60, 74, 70);
        var now = Run(new DateTime(2026, 12, 14, 10, 0, 0), 45, 96, 68);
        Assert.Equal("Speed fell 25% since 13 Dec: the GPU was at 96 °C (74 °C then), so it probably slowed itself down to cool off.",
            HeatNote.Explain(now, before));
    }

    [Fact]
    public void Power_mode_and_lower_watts_are_named()
    {
        var before = Run(new DateTime(2026, 12, 13), 60, 70, 70, "plugged in, best performance");
        var now = Run(new DateTime(2026, 12, 14), 40, 65, 40, "on battery, best power efficiency");
        var note = HeatNote.Explain(now, before)!;
        Assert.Contains("the PC was on battery, best power efficiency (plugged in, best performance then)", note);
        Assert.Contains("the GPU drew 40 W (70 W then)", note);
        Assert.DoesNotContain("°C", note);
    }

    [Fact]
    public void Nothing_is_said_when_not_clearly_slower_or_nothing_explains_it()
    {
        var before = Run(new DateTime(2026, 12, 13), 60, 70, 70);
        Assert.Null(HeatNote.Explain(Run(new DateTime(2026, 12, 14), 56, 98, 70), before)); // only 7% slower
        Assert.Null(HeatNote.Explain(Run(new DateTime(2026, 12, 14), 40, 72, 69), before)); // slower, but not hot, same power
        Assert.Null(HeatNote.Explain(Run(new DateTime(2026, 12, 14), 40, 98, 70), null));
    }

    [Fact]
    public void Previous_matches_the_same_setup_whatever_the_power()
    {
        var a = Run(new DateTime(2026, 12, 12), 60, 70, 70, "plugged in, best performance");
        var other = Run(new DateTime(2026, 12, 13), 30, 70, 70) with { Context = 32768 };
        var now = Run(new DateTime(2026, 12, 14), 40, 95, 70);
        Assert.Same(a, HeatNote.Previous(new[] { a, other, now }, now));
    }

    [Fact]
    public void Summarize_takes_the_hottest_and_the_average_power()
    {
        var t = DateTime.Now;
        var (temp, watts) = SpeedTest.Summarize(new[]
        {
            new GpuReading(t, 70, null, 50, null, 2000, 90),
            new GpuReading(t, 80, 88, 60, 66, 2100, 95),
            new GpuReading(t, null, null, null, null, null, null),
        });
        Assert.Equal(88, temp);
        Assert.Equal(58, watts); // (50 + 66) / 2: the board power when there is one
        Assert.Equal((null, null), SpeedTest.Summarize(Array.Empty<GpuReading>()));
    }

    [Fact]
    public void The_quietest_mode_within_ten_percent_is_suggested()
    {
        var t = new DateTime(2026, 12, 14);
        var all = new List<PowerModeResult>
        {
            new(t, "Turbo", "m", 43.2, 70, 92, null),
            new(t, "Silent", "m", 30.0, 35, 70, null),
            new(t, "Performance", "m", 41.0, 48, 80, null),
            new(t.AddDays(-1), "Performance", "m", 20.0, 48, 80, null), // older, replaced
            new(t, "Turbo", "other", 99, 70, 90, null),
        };
        var latest = PowerModes.Latest(all, "m");
        Assert.Equal(new[] { "Silent", "Performance", "Turbo" }, latest.Select(r => r.Mode));
        var s = PowerModes.Suggest(latest)!.Value;
        Assert.Equal("Performance", s.Mode);
        Assert.Equal("Performance: 95% of Turbo's speed (41.0 vs 43.2 tokens/s) at 48 W instead of 70 W, so it's quieter and cooler for nearly the same speed.", s.Why);
        Assert.Null(PowerModes.Suggest(latest.Take(1).ToList()));
    }

    [Fact]
    public void Modes_are_saved_and_read_back_and_guessed_from_windows()
    {
        var path = Path.Combine(Path.GetTempPath(), "gm-power-" + Guid.NewGuid().ToString("N") + ".jsonl");
        try
        {
            var p = new PowerModes(path);
            p.Save(new PowerModeResult(DateTime.Now, "Turbo", "m", 43.2, 70, 92, "plugged in, best performance"));
            File.AppendAllText(path, "not json\n");
            Assert.Single(p.Load());
        }
        finally { File.Delete(path); }
        Assert.Equal("Silent", PowerModes.Guess("on battery, best power efficiency"));
        Assert.Equal("Turbo", PowerModes.Guess("plugged in, best performance"));
        Assert.Equal("Performance", PowerModes.Guess("plugged in, balanced"));
    }

    [Fact]
    public void Only_ADLX_1_is_called()
    {
        Assert.True(GpuSensors.KnownVersion((1UL << 48) | (4UL << 32) | 7));
        Assert.False(GpuSensors.KnownVersion(2UL << 48));
        Assert.False(GpuSensors.KnownVersion(0));
        Assert.Equal("1.4.0.7", GpuSensors.VersionText((1UL << 48) | (4UL << 32) | 7));
    }
}
