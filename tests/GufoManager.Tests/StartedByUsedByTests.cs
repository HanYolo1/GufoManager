using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;
using Xunit;

namespace GufoManager.Tests;

public class StartedByTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-seen-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "servers-seen.json");
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static readonly DateTime T0 = new(2026, 12, 5, 16, 40, 0, DateTimeKind.Local);
    private static GufoProcess Server(int pid, int parent, DateTime started) =>
        new(pid, parent, @"""C:\Gufo\gufo.exe"" serve asr --port 8081", @"C:\Gufo\gufo.exe") { StartedAt = started };

    [Fact]
    public void Starter_is_recorded_at_first_sight_and_kept_after_it_exits()
    {
        var procs = new Dictionary<int, ProcessInfo>
        {
            [200] = new(200, 100, "cmd.exe", null, T0.AddSeconds(-1)),
            [100] = new(100, 4, "hermes.exe", null, T0.AddMinutes(-30)),
        };
        var server = Server(300, 200, T0);
        var o = new ServerOrigins(FilePath);
        o.Update(new[] { server }, pid => procs.GetValueOrDefault(pid), T0.AddSeconds(1), _ => true);
        Assert.Equal("started by hermes.exe via cmd.exe (seen at 16:40)", ServerOrigins.Label(o.For(300, T0)));

        // The starter exits; the record stays, here and after a restart of Gufo Manager (read back from the file).
        procs.Clear();
        o.Update(new[] { server }, pid => procs.GetValueOrDefault(pid), T0.AddMinutes(5), _ => true);
        Assert.Equal("hermes.exe", o.For(300, T0)?.GrandParent);
        var reloaded = new ServerOrigins(FilePath);
        Assert.Equal("started by hermes.exe via cmd.exe (seen at 16:40)", ServerOrigins.Label(reloaded.For(300, T0)));
    }

    [Fact]
    public void A_server_whose_starter_was_gone_stays_started_outside()
    {
        var o = new ServerOrigins(FilePath);
        o.Update(new[] { Server(300, 200, T0) }, _ => null, T0.AddHours(1), _ => true);
        Assert.Equal("started outside Gufo Manager", ServerOrigins.Label(o.For(300, T0)));
    }

    [Fact]
    public void A_reused_parent_pid_is_not_taken_for_the_starter()
    {
        // Pid 200 now belongs to a program that started after the server: not its starter.
        var o = new ServerOrigins(FilePath);
        o.Update(new[] { Server(300, 200, T0) }, pid => pid == 200 ? new ProcessInfo(200, 1, "notepad.exe", null, T0.AddMinutes(2)) : null,
            T0.AddMinutes(3), _ => true);
        Assert.Equal("started outside Gufo Manager", ServerOrigins.Label(o.For(300, T0)));
    }

    [Fact]
    public void Same_pid_with_another_start_time_is_another_server()
    {
        var o = new ServerOrigins(FilePath);
        o.Update(new[] { Server(300, 200, T0) }, pid => pid == 200 ? new ProcessInfo(200, 1, "hermes.exe", null, T0.AddMinutes(-1)) : null, T0, _ => true);
        Assert.Null(o.For(300, T0.AddHours(2)));
    }

    [Fact]
    public void Gone_servers_are_forgotten_but_not_when_the_pid_still_runs()
    {
        var o = new ServerOrigins(FilePath);
        var info = (Func<int, ProcessInfo?>)(pid => pid == 200 ? new ProcessInfo(200, 1, "hermes.exe", null, T0.AddMinutes(-1)) : null);
        o.Update(new[] { Server(300, 200, T0) }, info, T0, _ => true);
        o.Update(Array.Empty<GufoProcess>(), info, T0.AddMinutes(1), _ => true);   // empty list, but pid 300 still runs
        Assert.NotNull(o.For(300, T0));
        o.Update(Array.Empty<GufoProcess>(), info, T0.AddMinutes(2), _ => false);
        Assert.Empty(o.All);
        Assert.Empty(new ServerOrigins(FilePath).All);
    }

    [Fact]
    public void A_starter_read_at_start_time_is_used_after_it_exits()
    {
        // The start watcher read the parent chain right away; by the next poll the starter is gone.
        var o = new ServerOrigins(FilePath);
        var server = Server(300, 200, T0);
        o.Seen(server, new ProcessInfo(200, 100, "cmd.exe", null, T0.AddMilliseconds(-50)),
               new ProcessInfo(100, 4, "python.exe", null, T0.AddMinutes(-10)), T0.AddSeconds(1));
        o.Update(new[] { server }, _ => null, T0.AddSeconds(2), _ => true);
        Assert.Equal("started by python.exe via cmd.exe (seen at 16:40)", ServerOrigins.Label(o.For(300, T0)));
    }

    [Fact]
    public void Early_sightings_of_servers_never_listed_are_dropped()
    {
        var o = new ServerOrigins(FilePath);
        o.Seen(Server(301, 200, T0), new ProcessInfo(200, 1, "GufoManager.exe", null, T0.AddMinutes(-1)), null, T0);
        o.Update(Array.Empty<GufoProcess>(), _ => null, T0.AddMinutes(3), _ => true);
        // Had it been kept, a later listing would use it; it was dropped, so the lookup (gone) decides.
        o.Update(new[] { Server(301, 200, T0) }, _ => null, T0.AddMinutes(4), _ => true);
        Assert.Equal("started outside Gufo Manager", ServerOrigins.Label(o.For(301, T0)));
    }

    [Fact]
    public void Gufo_Managers_own_restart_is_labelled_as_such()
    {
        var s = new SeenServer(1, T0, "cmd.exe", "GufoManager.exe", T0);
        Assert.Equal("restarted by Gufo Manager (seen at 16:40)", ServerOrigins.Label(s));
    }

    [Fact]
    public void Starter_that_is_not_a_shell_is_named_alone()
    {
        Assert.Equal("started by hermes.exe (seen at 16:40)", ServerOrigins.Label(new SeenServer(1, T0, "hermes.exe", "explorer.exe", T0)));
    }
}

public class UsedByTests
{
    // Server gufo (pid 10) listens on 8080; Hermes (pid 20) has two connections, Code (pid 30) one,
    // Gufo Manager (pid 99) one, and pid 40 talks to another machine's port 8080.
    private static readonly List<TcpRow> Table = new()
    {
        new(8080, 0, 10, TcpState.Listen),
        new(8080, 50001, 10, TcpState.Established), new(50001, 8080, 20, TcpState.Established),
        new(8080, 50002, 10, TcpState.Established), new(50002, 8080, 20, TcpState.Established),
        new(8080, 50003, 10, TcpState.Established), new(50003, 8080, 30, TcpState.Established),
        new(8080, 50004, 10, TcpState.Established), new(50004, 8080, 99, TcpState.Established),
        new(8080, 61000, 10, TcpState.Established),                      // from another computer
        new(50010, 8080, 40, TcpState.Established),                      // to some other machine's 8080
        new(8081, 0, 11, TcpState.Listen),
    };

    private static string Name(int pid) => pid switch { 20 => "Hermes", 30 => "Visual Studio Code", _ => $"process {pid}" };

    [Fact]
    public void Clients_come_from_the_connection_table()
    {
        var use = ServerUsers.Find(Table, 8080, ignorePid: 99);
        Assert.Equal(new Dictionary<int, int> { [20] = 2, [30] = 1 }, use.ClientPids);
        Assert.Equal(1, use.FromOtherComputers);
        Assert.False(ServerUsers.Find(Table, 8081).Any);
        Assert.False(ServerUsers.Find(Table, 9999).Any);
    }

    [Fact]
    public void Every_running_Gufo_Manager_is_left_out()
    {
        // 99 is this Gufo Manager, 20 another one (a test copy checking the same server): neither is a user.
        var use = ServerUsers.Find(Table, 8080, new HashSet<int> { 99, 20 });
        Assert.Equal(new Dictionary<int, int> { [30] = 1 }, use.ClientPids);
        Assert.Equal(1, use.FromOtherComputers);
    }

    [Fact]
    public void Another_Gufo_Manager_shares_this_ones_usage_row()
    {
        var rows = new[]
        {
            new UsageRow("2026-12-15", "Text: q", UsageTracker.Self, 2, 10, 20),
            new UsageRow("2026-12-15", "Text: q", "GufoManager", 1, 5, 5),
            new UsageRow("2026-12-15", "Text: q", "Hermes", 1, 1, 1),
        };
        var totals = UsageBook.Sum(rows);
        Assert.Equal(new[] { UsageTracker.Self, "Hermes" }, totals.Select(t => t.Client));
        Assert.Equal(3, totals[0].Requests);
    }

    [Fact]
    public void Text_shows_now_then_last_used()
    {
        var users = new ServerUsers();
        var t = new DateTime(2026, 12, 5, 16, 40, 0);
        users.Record(8080, ServerUsers.Find(Table, 8080, 99), Name, t);
        Assert.Equal("used by Hermes (2), Visual Studio Code (1), other computers (1)", users.Text(8080, t));
        Assert.StartsWith("Connected now: Hermes (2)", users.Warning(8080));

        users.Record(8080, ServerUse.None, Name, t.AddMinutes(5));
        Assert.Equal("last used by Hermes, Visual Studio Code, other computers, 5 min ago", users.Text(8080, t.AddMinutes(5)));
        Assert.Null(users.Warning(8080));
        Assert.Equal("", users.Text(8081, t));
    }
}
