using System.Text.Json.Nodes;
using GufoManager.Core.Gateway;
using GufoManager.Core.Mcp;
using GufoManager.Core.Servers;
using Xunit;

namespace GufoManager.Tests;

/// <summary>Redesign, tasks: who may start one, with what, and that they end.</summary>
public class AgentTasksTests
{
    private static Connection Phone(Action<Connection>? change = null)
    {
        var c = new Connection { Id = "p", Name = "My phone", Kind = ConnectionKind.Device, Approved = true, Tasks = true };
        change?.Invoke(c);
        return c;
    }

    [Fact]
    public void Off_by_default_and_over_a_VPN_only()
    {
        var on = new TaskSettings { FromDevices = true };
        Assert.Contains("Turned off", TaskRules.Refusal(new TaskSettings(), Phone(), "100.64.0.5"));
        Assert.Null(TaskRules.Refusal(on, Phone(), "100.64.0.5"));
        Assert.Contains("VPN", TaskRules.Refusal(on, Phone(), "192.168.1.31"));
        Assert.Contains("VPN", TaskRules.Refusal(on, Phone(), "100.128.0.1"));
        Assert.Null(TaskRules.Refusal(new TaskSettings { FromDevices = true, OwnNetwork = true }, Phone(), "192.168.1.31"));
        Assert.NotNull(TaskRules.Refusal(on, Phone(), null));
        foreach (var change in new Action<Connection>[] { c => c.Tasks = false, c => c.Paused = true, c => c.Approved = false, c => c.Kind = ConnectionKind.App })
            Assert.NotNull(TaskRules.Refusal(on, Phone(change), "100.64.0.5"));
        Assert.False(new Connection().Tasks);
    }

    [Fact]
    public void Agents_come_from_full_folders_and_folders_are_shown_by_name()
    {
        var found = TaskRules.Find(@".;bin;C:\Tools;C:\Other", @"C:\Users\me", p => p is @"C:\Other\claude.exe" or @"bin\claude.exe" or @"C:\Users\me\.local\bin\codex.exe");
        Assert.Equal(new[] { @"C:\Other\claude.exe", @"C:\Users\me\.local\bin\codex.exe" }, found.Select(a => a.Path));
        Assert.Null(TaskRules.ArgsFor("cmd", false));
        Assert.Equal(new[] { "notes (1)", "code", "Notes (3)" }, TaskRules.FolderNames(new[] { @"C:\a\notes", @"D:\code\", @"D:\b\Notes" }).Select(f => f.Name));
        var closed = new[] { @"C:\Windows", @"C:\Users\me\AppData", @"C:\Users\me\.claude" };
        string? Problem(string d) => TaskRules.FolderProblem(d, @"C:\Users\me", closed, x => x == @"C:\link");
        foreach (var bad in new[] { @"C:\", @"C:\Users\me\", @"C:\Users", @"C:\Windows\System32", @"C:\Users\ME\AppData\Roaming\x", @"C:\Users\me\.claude", @"\\pc\share\x", @"C:\NOPE~1\x", @"C:\link\x", "notes" })
            Assert.True(Problem(bad) is not null, bad);
        Assert.Null(Problem(@"C:\Users\me\notes"));
        Assert.Contains(TaskRules.ArgsFor("Claude Code", true)!, a => a.Contains("blockReadsOutsideWorkingDirectories"));
        Assert.Equal(new[] { "OneDrive", "OneDrive", "Dropbox", "Google Drive", null }, new[] { @"C:\Users\me\OneDrive\x", @"D:\OneDrive - Work", @"C:\Users\me\Dropbox (Personal)\a", @"G:\My Drive\a", @"C:\code\dropboxes" }.Select(TaskRules.SyncedBy));
        Assert.Null(TaskRules.ArgsFor("Codex", true));   // it could read any file, and use its own tool servers
        Assert.Contains("--strict-mcp-config", TaskRules.ArgsFor("Claude Code", true)!);
    }

    [Fact]
    public void A_device_changes_files_only_in_a_ticked_folder()
    {
        static string Mode(IReadOnlyList<string> args) => args[args.ToList().IndexOf("--permission-mode") + 1];
        var asks = TaskRules.ArgsFor("Claude Code", true)!;
        var changes = TaskRules.ArgsFor("Claude Code", true, true)!;
        Assert.Equal(("default", "acceptEdits"), (Mode(asks), Mode(changes)));
        Assert.Equal(asks.Where(a => a != "default"), changes.Where(a => a != "acceptEdits"));   // nothing else differs
        Assert.Contains(changes, a => a.Contains("\"blockWritesOutsideWorkingDirectories\":true"));
        foreach (var a in changes.Where(a => a.StartsWith('{'))) Assert.NotNull(JsonNode.Parse(a));
        Assert.Equal("user", changes[changes.ToList().IndexOf("--setting-sources") + 1]);   // not the folder's own, which a task might have changed
        Assert.Null(TaskRules.ArgsFor("Codex", true, true));
        Assert.Equal(TaskRules.ArgsFor("Claude Code", false), TaskRules.ArgsFor("Claude Code", false, true));   // here it keeps its own permissions

        var s = new TaskSettings { Folders = { @"C:\code", @"C:\notes" }, ChangeFolders = { @"c:\CODE", @"C:\gone" } };
        Assert.Equal(new[] { true, false, false, false }, new[] { @"C:\code", @"C:\notes", @"C:\gone", @"C:\code\sub" }.Select(s.MayChange));
        Assert.True(s.Copy().MayChange(@"C:\code"));
        Assert.False(new TaskSettings { Folders = { @"C:\code" } }.MayChange(@"C:\code"));

        // A file from before the tick, or with it empty, allows no changes.
        var file = Path.Combine(Path.GetTempPath(), $"connections-{Guid.NewGuid():N}.json");
        try
        {
            foreach (var extra in new[] { "", ",\"ChangeFolders\":null" })
            {
                File.WriteAllText(file, "{\"Format\":1,\"Tasks\":{\"FromDevices\":true,\"Folders\":[\"C:\\\\code\"]" + extra + "}}");
                var store = new ConnectionStore(file);
                store.Load();
                Assert.Null(store.Problem);
                Assert.True(store.Data.Tasks.FromDevices);
                Assert.False(store.Data.Tasks.MayChange(@"C:\code"));
            }
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Gufo_Managers_own_folders_cant_be_task_folders()
    {
        // A test copy keeps its settings beside the program, not in AppData.
        var closed = TaskRules.Closed(@"C:\Users\me", new[] { @"C:\Dev\copy\settings", @"C:\Dev\copy\app\", @"C:\Gufo", "" });
        string? Problem(string d) => TaskRules.FolderProblem(d, @"C:\Users\me", closed, _ => false);
        foreach (var bad in new[] { @"C:\Dev", @"C:\dev\COPY", @"C:\Dev\copy\settings", @"C:\Dev\copy\settings\x", @"C:\Dev\copy\app", @"C:\Gufo", @"C:\Gufo\models" })
            Assert.True(Problem(bad) is not null, bad);
        foreach (var fine in new[] { @"C:\Dev2", @"C:\Projects\notes", @"C:\Users\me\code" }) Assert.Null(Problem(fine));
    }

    [Fact]
    public void Taking_the_tick_the_key_or_the_connection_away_ends_a_devices_task()
    {
        TaskSettings Set(params string[] ticked) => new() { FromDevices = true, Folders = { @"C:\code", @"C:\code\site" }, ChangeFolders = ticked.ToList() };
        AgentTask Task(string? changes) => new("1", "x", "Claude Code", "code", "", "p", "My phone", "100.64.0.5", "k") { ChangesIn = changes };
        var phone = Phone(c => c.KeyHash = "k");
        var may = Task(@"C:\code");
        Assert.True(TaskRules.MayGoOn(Set(@"C:\code"), phone, may));
        Assert.False(TaskRules.MayGoOn(Set(), phone, may));
        Assert.False(TaskRules.MayGoOn(Set(@"C:\code\site"), phone, may));
        Assert.True(TaskRules.MayGoOn(Set(), phone, Task(null)));   // it never could change files
        Assert.False(TaskRules.MayGoOn(Set(@"C:\code"), null, may));
        Assert.False(TaskRules.MayGoOn(Set(@"C:\code"), Phone(c => c.KeyHash = "new"), may));
        Assert.False(TaskRules.MayGoOn(Set(@"C:\code"), Phone(c => { c.KeyHash = "k"; c.Paused = true; }), may));

        Assert.Equal(@"C:\code", TaskRules.ChangedThrough(@"C:\Code\site", new[] { @"C:\code" }));
        foreach (var other in new[] { @"C:\code", @"C:\code2", @"C:\" }) Assert.Null(TaskRules.ChangedThrough(other, new[] { @"C:\code" }));
    }

    [Fact]
    public async Task Only_a_connection_that_may_is_offered_tasks_and_groups()
    {
        var server = new McpServer(new Echo(), "x");
        async Task<string> Listed(McpCaller by) => (await server.HandleTextAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", by))!;
        async Task<bool> Refused(McpCaller by, string tool) =>
            (bool)JsonNode.Parse((await server.HandleTextAsync($$$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{} } }""", by))!)!["result"]!["isError"]!;

        var phone = McpCaller.OtherDevice(false, null, connection: Phone());   // tasks, but it may not start models
        Assert.Contains("start_task", await Listed(phone));
        Assert.DoesNotContain("start_model", await Listed(phone));
        Assert.False(await Refused(phone, "start_task"));
        Assert.True(await Refused(phone, "start_model"));
        Assert.True(await Refused(phone, "create_group"));
        foreach (var other in new[] { McpCaller.OtherDevice(true, null, manage: true, connection: Phone(c => c.Tasks = false)), McpCaller.OtherDevice(true, null, manage: true), new McpCaller { CanManage = true } })
        {
            Assert.DoesNotContain("start_task", await Listed(other));
            foreach (var t in TaskRules.Tools) Assert.True(await Refused(other, t));
        }
        var editor = McpCaller.OtherDevice(true, null, manage: true, connection: Phone(c => { c.Level = ConnectionLevel.Edit; c.AllModels = true; }));
        Assert.False(await Refused(editor, "create_group"));
        Assert.True(await Refused(editor, "edit_setup"));   // model settings stay the user's
        Assert.Equal(("POST", "stop_task", "abc"), GatewayHost.RestTool("POST", "/gufo/v1/tasks/abc/stop") is { } r ? (r.Method, r.Tool, (string?)r.Arguments["id"]) : default);
    }

    private static AgentTask New(string goal, string? connection = null) => new(Guid.NewGuid().ToString("N"), "Sort", "Sort", "temp", goal, connection, "you");
    private static string? Start(TaskRunner r, AgentTask t, string exe, string[]? args = null, Func<CancellationToken, Task<string?>>? prepare = null, string? hash = null) =>
        r.Start(t, exe, hash ?? TaskRules.HashOf(exe) ?? "", args ?? Array.Empty<string>(), Path.GetTempPath(), prepare);
    private static string System32(string exe) => Path.Combine(Environment.SystemDirectory, exe);
    private static async Task Ended(AgentTask t) { for (int i = 0; i < 100 && t.Going; i++) await Task.Delay(100); Assert.False(t.Going); }

    [Fact]
    public async Task The_goal_goes_in_on_standard_input_and_the_answer_comes_back()
    {
        var r = new TaskRunner();
        var t = New("b\r\n--help & calc\r\na\r\n");
        Assert.Null(Start(r, t, System32("sort.exe"), null));
        await Ended(t);
        Assert.Equal((WorkState.Done, ""), (t.State, t.Problem));
        Assert.Equal(new[] { "--help & calc", "Task:", "a", "b" }, t.Answer.Split("\r\n").Order(StringComparer.Ordinal));
        var none = New("x");
        Start(r, none, @"C:\not\there.exe", null);
        await Ended(none);
        Assert.Equal(WorkState.Failed, none.State);
        var held = New("x");
        Start(r, held, System32("sort.exe"), null, _ => Task.FromResult<string?>("No room."));
        await Ended(held);
        Assert.Equal((WorkState.Failed, "No room."), (held.State, held.Problem));
    }

    [Fact]
    public async Task A_changed_program_doesnt_run_and_nothing_is_left_running()
    {
        var r = new TaskRunner();
        var changed = New("x");
        Start(r, changed, System32("sort.exe"), hash: new string('0', 64));
        await Ended(changed);
        Assert.Contains("changed since", changed.Problem);

        // It ends at once and leaves a program behind, which ends with it. Its variables hold nothing of Gufo Manager's.
        Environment.SetEnvironmentVariable("GUFO_TEST_SECRET", "s3cret");
        var file = Path.Combine(Path.GetTempPath(), $"task-{Guid.NewGuid():N}.txt");
        try
        {
            var leaves = New("");
            Start(r, leaves, System32(@"WindowsPowerShell\v1.0\powershell.exe"), new[] { "-NoProfile", "-Command",
                $"$p = Start-Process ping.exe -ArgumentList '-n 60 127.0.0.1' -WindowStyle Hidden -PassThru; Set-Content '{file}' \"$($p.Id)|$env:GUFO_TEST_SECRET|\"; [Console]::Error.Write('the goal'); exit 3" });
            for (int i = 0; i < 300 && leaves.Going; i++) await Task.Delay(100);
            Assert.Equal((WorkState.Failed, "Sort ended with an error (3)."), (leaves.State, leaves.Problem));   // Activity gets this, not the error's text
            Assert.Contains("the goal", leaves.Error);
            var said = File.ReadAllText(file).Trim().Split('|');
            Assert.Equal("", said[1]);
            var gone = false;
            for (int i = 0; i < 50 && !gone; i++)
            {
                try { using var left = System.Diagnostics.Process.GetProcessById(int.Parse(said[0])); gone = left.HasExited; } catch (ArgumentException) { gone = true; }
                if (!gone) await Task.Delay(100);
            }
            Assert.True(gone, "a program it started still runs");
        }
        finally { Environment.SetEnvironmentVariable("GUFO_TEST_SECRET", null); File.Delete(file); }
    }

    [Fact]
    public async Task A_device_starts_ten_an_hour_at_most()
    {
        var r = new TaskRunner();
        for (int i = 0; i < TaskRules.PerHour; i++)
        {
            var t = New("", "phone");
            Assert.Null(Start(r, t, System32("sort.exe"), prepare: _ => Task.FromResult<string?>("no")));
            await Ended(t);
        }
        Assert.Contains("an hour", Start(r, New("", "phone"), System32("sort.exe")));
        Assert.Null(Start(r, New("", "laptop"), System32("sort.exe"), prepare: _ => Task.FromResult<string?>("no")));
    }

    [Fact]
    public async Task Stop_and_the_time_limit_end_it_and_devices_get_one_at_a_time()
    {
        var wait = new[] { "-n", "60", "127.0.0.1" };
        var r = new TaskRunner();
        AgentTask first = New("", "phone"), second = New("", "laptop"), mine = New("");
        Assert.Null(Start(r, first, System32("ping.exe"), wait));
        Assert.NotNull(Start(r, second, System32("ping.exe"), wait));
        Assert.Null(Start(r, mine, System32("ping.exe"), wait));
        r.StopAll("by you");
        await Ended(first); await Ended(mine);
        Assert.Equal((WorkState.Stopped, "by you"), (first.State, first.Problem));
        var slow = new TaskRunner { Limit = TimeSpan.FromSeconds(1) };
        var late = New("");
        Start(slow, late, System32("ping.exe"), wait);
        await Ended(late);
        Assert.Equal(WorkState.Failed, late.State);
    }

    [Fact]
    public void The_goal_and_answer_are_never_written()
    {
        var file = Path.Combine(Path.GetTempPath(), $"work-{Guid.NewGuid():N}.json");
        try
        {
            var b = new WorkBook(file);
            b.Note(New("a very private goal"), DateTime.Now);
            b.Save(DateTime.Now, always: true);
            Assert.DoesNotContain("private", File.ReadAllText(file));
            var again = new WorkBook(file);
            again.Load();
            Assert.Equal((WorkState.Stopped, "Started by you in temp"), (again.Tasks[0].State, again.Tasks[0].By));   // it ended with Gufo Manager
        }
        finally { File.Delete(file); }
    }

    private sealed class Echo : IMcpTools
    {
        public Task<McpToolResult> CallAsync(string name, JsonObject arguments, CancellationToken ct) => Task.FromResult(new McpToolResult(name));
    }
}
