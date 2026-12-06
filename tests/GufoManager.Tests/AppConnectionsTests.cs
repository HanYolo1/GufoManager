using GufoManager.Core.Servers;

namespace GufoManager.Tests;

/// <summary>0.9.3: "Connected now" and "Seen recently" on the Connect apps page.</summary>
public class AppConnectionsTests
{
    private static readonly DateTime T0 = new(2026, 12, 6, 16, 40, 0);
    private static string Name(int pid) => pid switch { 1 or 2 => "Hermes", 3 => "Visual Studio Code", _ => $"process {pid}" };

    private static Dictionary<int, ServerUse> Uses(params (int Port, int Pid, int Count)[] c) =>
        c.GroupBy(x => x.Port).ToDictionary(g => g.Key, g => new ServerUse(g.ToDictionary(x => x.Pid, x => x.Count), 0));

    [Fact]
    public void Programs_are_merged_by_name_and_keep_their_since_time()
    {
        var a = new AppConnections();
        a.Record(Uses((8080, 1, 1)), Name, T0);
        a.Record(Uses((8080, 1, 1), (8080, 2, 2)), Name, T0.AddSeconds(2));
        var hermes = Assert.Single(a.List(T0.AddSeconds(2)));
        Assert.Equal(("Hermes", 8080, 3, true), (hermes.Program, hermes.Port, hermes.Connections, hermes.Now));
        Assert.Equal(T0, hermes.Since);
    }

    [Fact]
    public void A_program_that_disconnects_is_seen_recently_and_restarts_its_since_time_when_back()
    {
        var a = new AppConnections();
        a.Record(Uses((8080, 1, 1), (8080, 3, 1)), Name, T0);
        a.Record(Uses((8080, 3, 1)), Name, T0.AddMinutes(1));
        var list = a.List(T0.AddMinutes(1));
        Assert.Equal(new[] { "Visual Studio Code", "Hermes" }, list.Select(s => s.Program));
        Assert.False(list[1].Now);
        Assert.Equal(T0, list[1].LastSeen);
        a.Record(Uses((8080, 1, 1), (8080, 3, 1)), Name, T0.AddMinutes(5));
        Assert.Equal(T0.AddMinutes(5), a.List(T0.AddMinutes(5)).Single(s => s.Program == "Hermes").Since);
    }

    [Fact]
    public void Recent_ones_from_an_earlier_day_drop_off()
    {
        var a = new AppConnections();
        a.Record(Uses((8080, 1, 1)), Name, T0);
        a.Record(Uses(), Name, T0.AddMinutes(1));
        Assert.Single(a.List(T0.AddMinutes(1)));
        a.Record(Uses(), Name, T0.AddDays(1));
        Assert.Empty(a.List(T0.AddDays(1)));
    }

    [Fact]
    public void Other_computers_count_as_one_line_per_server()
    {
        var a = new AppConnections();
        a.Record(new Dictionary<int, ServerUse> { [8080] = new(new Dictionary<int, int>(), 2) }, Name, T0);
        var o = Assert.Single(a.List(T0));
        Assert.Equal((UsageTracker.OtherComputers, 2), (o.Program, o.Connections));
    }

    [Theory]
    [InlineData("Visual Studio Code", "vscode")]
    [InlineData("Code", "vscode")]
    [InlineData("Hermes", "hermes")]
    [InlineData("hermes.exe", "hermes")]
    [InlineData("The curl executable", null)]
    [InlineData("Codex", null)]
    public void Setup_guides_are_matched_by_program_name(string program, string? guide) =>
        Assert.Equal(guide, AppConnections.GuideOf(program));
}
