using GufoManager.Core.Util;
using Xunit;

namespace GufoManager.Tests;

/// <summary>0.39.0: other programs using the GPU.</summary>
public class GpuUseTests
{
    [Fact]
    public void Adds_engines_of_a_kind_and_takes_the_busiest_kind()
    {
        var use = GpuUse.Sum(new[]
        {
            ("pid_10_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 30.0),
            ("pid_10_luid_0x0_0x1_phys_0_eng_1_engtype_3D", 15.0),
            ("pid_10_luid_0x0_0x1_phys_0_eng_2_engtype_Compute", 40.0),
            ("pid_20_luid_0x0_0x1_phys_0_eng_0_engtype_Compute", 70.0),
            ("pid_20_luid_0x0_0x1_phys_0_eng_1_engtype_Compute", 60.0),
            ("pid_30_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 0.0),
            ("not a pid", 50.0),
        });
        Assert.Equal(45, use[10]);
        Assert.Equal(100, use[20]);   // never more than 100%
        Assert.False(use.ContainsKey(30));
    }

    [Fact]
    public void Names_the_programs_worth_naming()
    {
        var use = new Dictionary<int, double> { [1] = 61, [2] = 3, [3] = 2, [4] = 50, [5] = 8, [6] = 4 };
        var mem = new Dictionary<int, long> { [1] = 57L << 30, [2] = 2L << 30, [7] = 100 << 20 };
        var names = new Dictionary<int, string> { [1] = "llama-server", [2] = "Firefox", [3] = "Firefox", [4] = "gufo", [5] = "dwm", [6] = "Notepad", [7] = "Teams" };
        var others = GpuUse.Others(use, mem, new HashSet<int> { 4 }, p => names.GetValueOrDefault(p));
        Assert.Equal(new[] { "llama-server", "Firefox" }, others.Select(o => o.Name));   // server, desktop, small and idle left out
        var text = GpuUse.Describe(others);
        Assert.Equal("Also using the GPU: llama-server 61% · 57.0 GB, Firefox 3% · 2.0 GB. While they're busy, the servers answer more slowly.", text);
        Assert.Equal("", GpuUse.Describe(new List<GpuUser>()));
        Assert.Equal("Also using the GPU: Game 8%.", GpuUse.Describe(new[] { new GpuUser("Game", 8, 0) }));
    }
}
