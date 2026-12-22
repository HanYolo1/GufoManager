using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>v0.5: the GPU memory planner, fit hints, keep-awake and naming a port's holder.</summary>
public class MemoryPlannerTests
{
    private const long GiB = 1L << 30;
    // This PC: 118513 MiB total (Gufo's load line), 42.5 GB in use, the text server 39.3 GB of it.
    private static MemoryPlan Plan(long used = 42 * GiB, int warn = 90) =>
        new(118513L * 1048576, used, new[] { new MemoryUse("Text server", 39 * GiB) }, warn);

    [Fact]
    public void Splits_use_into_servers_other_programs_and_free()
    {
        var p = Plan();
        Assert.Equal(3 * GiB, p.Other);
        Assert.Equal(118513L * 1048576 - 42 * GiB, p.Free);
        Assert.Equal("GPU memory 42.0 GB of 115.7 GB (36%)", p.Summary);
        Assert.Equal("Text server 39.0 GB, other programs 3.0 GB, 73.7 GB free", p.Breakdown);
        Assert.False(p.OverWarning);
        Assert.Equal(0.9, p.WarnFraction);
    }

    [Fact]
    public void Servers_counted_above_the_adapter_total_are_not_negative()
    {
        // The counters are read at slightly different moments: servers can add up to more than "used".
        var p = new MemoryPlan(100 * GiB, 10 * GiB, new[] { new MemoryUse("A", 12 * GiB) }, 90);
        Assert.Equal(0, p.Other);
        Assert.Equal(88 * GiB, p.Free);
        Assert.Equal(12, p.Percent, 3);
    }

    [Fact]
    public void Start_that_fits_does_not_ask()
    {
        Assert.Null(Plan().StartWarning("the speech server", new MemoryEstimate(2 * GiB, false)));
        Assert.Null(Plan().StartWarning("the speech server", null));
    }

    [Fact]
    public void Start_past_the_warning_asks_and_says_why()
    {
        var q = Plan().StartWarning("the text server (Qwen4)", new MemoryEstimate(70 * GiB, true));
        Assert.NotNull(q);
        Assert.Contains("needs about 70.0 GB of GPU memory (measured on this PC when it last ran)", q);
        Assert.Contains("about 97% of 115.7 GB, past your 90% warning", q);
        Assert.Contains("In use now: Text server 39.0 GB, other programs 3.0 GB, 73.7 GB free.", q);
    }

    [Fact]
    public void Start_more_than_the_GPU_has_says_so()
    {
        var q = Plan().StartWarning("x", new MemoryEstimate(90 * GiB, false));
        Assert.Contains("more than this GPU has", q);
        Assert.Contains("the size of its model files", q);
    }

    [Fact]
    public void Warning_threshold_is_user_set_within_50_to_99()
    {
        Assert.Equal(50, Plan(warn: 10).WarnPercent);
        Assert.Equal(99, Plan(warn: 150).WarnPercent);
        Assert.NotNull(Plan(warn: 50).StartWarning("x", new MemoryEstimate(20 * GiB, false)));   // 62 of 115.7 GB = 53%
        Assert.Null(Plan(warn: 90).StartWarning("x", new MemoryEstimate(20 * GiB, false)));
        Assert.Equal(90, new AppSettings().GpuWarnPercent);
    }

    [Fact]
    public void Estimate_prefers_what_was_measured_here()
    {
        var measured = new Dictionary<string, long> { ["qwen4-35b"] = 39 * GiB };
        Assert.Equal(new MemoryEstimate(39 * GiB, true), MemoryPlan.Estimate(" qwen4-35b ", measured, 20 * GiB));
        Assert.Equal(new MemoryEstimate(20 * GiB, false), MemoryPlan.Estimate("other", measured, 20 * GiB));
        Assert.Null(MemoryPlan.Estimate("other", measured, null));
    }

    [Fact]
    public void Download_fit_line()
    {
        long total = 115 * GiB;
        Assert.Equal("big needs at least 20.0 GB of GPU memory to run (this GPU has 115.0 GB; 70.0 GB is free now).",
            MemoryPlan.FitLine(total, 70 * GiB, new[] { ("big", 20 * GiB) }));
        Assert.Equal("The largest, big, needs at least 80.0 GB of GPU memory to run (this GPU has 115.0 GB; only 70.0 GB is free now, so stop a server first).",
            MemoryPlan.FitLine(total, 70 * GiB, new[] { ("small", 1 * GiB), ("big", 80 * GiB) }));
        Assert.Contains("more than this GPU's 115.0 GB", MemoryPlan.FitLine(total, 70 * GiB, new[] { ("huge", 200 * GiB) }));
        Assert.Null(MemoryPlan.FitLine(0, 0, new[] { ("big", 20 * GiB) }));
    }

    [Fact]
    public void Largest_adapter_is_the_main_GPU()
    {
        var rows = new[]
        {
            ("luid_0x00000000_0x00016F9D_phys_0", 0L, 1240317952L),
            ("luid_0x00000000_0x00014337_phys_0", 41356038144L, 1125576704L),
        };
        Assert.Equal(41356038144L + 1125576704L, GpuMemory.LargestAdapter(rows));
        Assert.Null(GpuMemory.LargestAdapter(Array.Empty<(string, long, long)>()));
    }

    [Fact]
    public void Keep_awake_follows_the_mode_and_is_off_by_default()
    {
        Assert.Equal(KeepAwakeMode.Off, new AppSettings().KeepAwake);
        Assert.False(KeepAwakePolicy.ShouldStayAwake(KeepAwakeMode.Off, true, true));
        Assert.True(KeepAwakePolicy.ShouldStayAwake(KeepAwakeMode.WhileWorking, true, true));
        Assert.False(KeepAwakePolicy.ShouldStayAwake(KeepAwakeMode.WhileWorking, true, false));
        Assert.True(KeepAwakePolicy.ShouldStayAwake(KeepAwakeMode.WhileServing, true, false));
        Assert.False(KeepAwakePolicy.ShouldStayAwake(KeepAwakeMode.WhileServing, false, false));
    }

    [Fact]
    public void New_settings_reset_and_are_compared_on_import_but_measurements_stay_on_this_PC()
    {
        var s = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\m", GpuWarnPercent = 70, KeepAwake = KeepAwakeMode.WhileServing, GpuTotalBytes = 5 };
        s.MeasuredGpuBytes["a"] = 1;
        var exported = SettingsTransfer.Read(SettingsTransfer.Export(s));
        Assert.Equal(70, exported.GpuWarnPercent);
        Assert.Equal(KeepAwakeMode.WhileServing, exported.KeepAwake);
        Assert.Equal(0, exported.GpuTotalBytes);
        Assert.Empty(exported.MeasuredGpuBytes);

        var target = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\m", GpuTotalBytes = 9 };
        target.MeasuredGpuBytes["b"] = 2;
        Assert.Contains("GPU memory warning (%): 90 → 70", SettingsTransfer.Differences(target, exported));
        SettingsTransfer.ApplyInto(target, exported);
        Assert.Equal(70, target.GpuWarnPercent);
        Assert.Equal(9, target.GpuTotalBytes);
        Assert.Equal(2, target.MeasuredGpuBytes["b"]);
    }

    [Fact]
    public void Port_holder_is_named()
    {
        var tcp = new List<TcpRow>
        {
            new(8083, 0, 4242, TcpState.Listen),
            new(51000, 8083, 777, TcpState.Established),
        };
        Assert.Equal(4242, PortHolder.ListenerPid(tcp, 8083));
        Assert.Null(PortHolder.ListenerPid(tcp, 8084));
        Assert.Equal("Port 8083 is held by Hermes Agent (hermes.exe, PID 4242), not by a Gufo server. Close that program, or choose a different port.",
            ServerManager.ExternalReasonFor(8083, Array.Empty<GufoProcess>(), tcp, pid => PortHolder.Name("hermes.exe", "Hermes Agent", pid)));
        Assert.Equal("Another program is already using port 8084. Stop it, or choose a different port.",
            ServerManager.ExternalReasonFor(8084, Array.Empty<GufoProcess>(), tcp, _ => null));
        Assert.Equal("node.exe (PID 5)", PortHolder.Name("node.exe", "node", 5));
        Assert.Equal("node.exe (PID 5)", PortHolder.Name("node.exe", null, 5));
    }

    [Fact]
    public void A_preview_says_what_running_a_model_would_add()
    {
        var p = new MemoryPlan(100 * GiB, 40 * GiB, new[] { new MemoryUse("A", 30 * GiB) }, 90);
        Assert.Equal("Running Coder adds about 18.0 GB: 42.0 GB would stay free", p.PreviewLine("Coder", 18 * GiB));
        Assert.Equal(0.18, p.PreviewFraction(18 * GiB), 3);
        Assert.Contains("past your 90% warning", p.PreviewLine("Big", 55 * GiB));
        Assert.Equal("Huge needs about 70.0 GB; only 60.0 GB is free", p.PreviewLine("Huge", 70 * GiB));
        Assert.Equal(0.6, p.PreviewFraction(70 * GiB), 3);
        Assert.Contains("more than this GPU has", p.PreviewLine("Giant", 120 * GiB));
        Assert.Equal("", p.PreviewLine("None", 0));
    }
}
