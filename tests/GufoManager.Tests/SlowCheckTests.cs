using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>0.50.0: "Why is it slow?"</summary>
public class SlowCheckTests
{
    private static SlowFacts Calm() => new("Text model", true, new GpuReading(DateTime.Now, 60, 65, 50, 60, 2900, 30),
        "plugged in, best performance", Array.Empty<GpuUser>(), 30L << 30, 64L << 30, false, 0.3, false, null, "26.11.2", 1, 1);

    [Fact]
    public void A_calm_PC_has_no_reasons_but_says_what_was_checked()
    {
        var r = SlowCheck.Explain(Calm());
        Assert.Empty(r.Reasons);
        Assert.Equal("Nothing stands out right now.", r.Summary);
        Assert.Contains(r.Checked, c => c.StartsWith("GPU temperature and power: GPU 65 °C, 60 W", StringComparison.Ordinal));
        Assert.Contains("AMD driver: 26.11.2", r.Checked);
    }

    [Fact]
    public void Heat_battery_other_programs_spill_and_a_full_context_are_named_with_a_fix()
    {
        var f = Calm() with
        {
            Gpu = new GpuReading(DateTime.Now, 88, 97, 40, 45, 2100, 90),
            Power = "on battery, balanced",
            Others = new[] { new GpuUser("Blender", 70, 4L << 30) },
            ServerBytes = 80L << 30,
            ContextShare = 0.95,
            SpeedUpOff = true,
            Busy = 2, Sessions = 2,
        };
        var r = SlowCheck.Explain(f);
        var titles = r.Reasons.Select(x => x.Title).ToList();
        Assert.Equal("The GPU is hot (97 °C)", titles[0]);
        Assert.Contains("The PC is on battery", titles);
        Assert.Contains("Blender (70%) is using the GPU", titles);
        Assert.Contains("The server doesn't fit in the GPU's own memory", titles);
        Assert.Contains("It's answering 2 requests at once", titles);
        Assert.Contains("The last request filled 95% of the context", titles);
        Assert.Contains("The speed-up is off", titles);
        Assert.All(r.Reasons, x => Assert.False(string.IsNullOrEmpty(x.Detail)));
    }

    [Fact]
    public void A_stopped_server_says_only_that()
    {
        var r = SlowCheck.Explain(Calm() with { Running = false });
        Assert.Equal("Text model isn't running", Assert.Single(r.Reasons).Title);
    }

    [Fact]
    public void A_driver_change_since_the_last_measurement_is_a_reason()
    {
        var f = new SlowFacts("Text", true, null, "", Array.Empty<GpuUser>(), null, null, false, null, false, null,
            "26.12.1 (32.0.1)", 1, 1, "26.11.2 (32.0.0)", "3 Dec");
        var r = Assert.Single(SlowCheck.Explain(f).Reasons, x => x.Title.Contains("driver changed", StringComparison.Ordinal));
        Assert.Contains("26.11.2", r.Detail);
        Assert.DoesNotContain(SlowCheck.Explain(f with { MeasuredDriver = "26.12.1 (32.0.1)" }).Reasons, x => x.Title.Contains("driver", StringComparison.Ordinal));
    }

    [Fact]
    public void A_server_running_elsewhere_is_not_called_stopped()
    {
        var r = SlowCheck.Explain(Calm() with { Running = true, Elsewhere = true });
        Assert.DoesNotContain(r.Reasons, x => x.Title.Contains("isn't running", StringComparison.Ordinal));
        Assert.Contains(r.Checked, c => c.StartsWith("Runs outside Gufo Manager", StringComparison.Ordinal));
    }
}
