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
        Assert.Null(TaskRules.ArgsFor("cmd"));
        Assert.Equal(new[] { "notes (1)", "code", "Notes (3)" }, TaskRules.FolderNames(new[] { @"C:\a\notes", @"D:\code\", @"D:\b\Notes" }).Select(f => f.Name));
        foreach (var bad in new[] { @"C:\", @"C:\Users\me\", @"C:\Windows\System32" }) Assert.NotNull(TaskRules.FolderProblem(bad, @"C:\Users\me", @"C:\Windows"));
        Assert.Null(TaskRules.FolderProblem(@"C:\Users\me\notes", @"C:\Users\me", @"C:\Windows"));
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
    private static string System32(string exe) => Path.Combine(Environment.SystemDirectory, exe);
    private static async Task Ended(AgentTask t) { for (int i = 0; i < 100 && t.Going; i++) await Task.Delay(100); Assert.False(t.Going); }

    [Fact]
    public async Task The_goal_goes_in_on_standard_input_and_the_answer_comes_back()
    {
        var r = new TaskRunner();
        var t = New("b\r\n--help & calc\r\na\r\n");
        Assert.Null(r.Start(t, System32("sort.exe"), Array.Empty<string>(), Path.GetTempPath()));
        await Ended(t);
        Assert.Equal((WorkState.Done, ""), (t.State, t.Problem));
        Assert.Equal(new[] { "--help & calc", "a", "b" }, t.Answer.Split("\r\n").Order(StringComparer.Ordinal));
        var none = New("x");
        r.Start(none, @"C:\not\there.exe", Array.Empty<string>(), Path.GetTempPath());
        await Ended(none);
        Assert.Equal(WorkState.Failed, none.State);
        var held = New("x");
        r.Start(held, System32("sort.exe"), Array.Empty<string>(), Path.GetTempPath(), _ => Task.FromResult<string?>("No room."));
        await Ended(held);
        Assert.Equal((WorkState.Failed, "No room."), (held.State, held.Problem));
    }

    [Fact]
    public async Task Stop_and_the_time_limit_end_it_and_devices_get_one_at_a_time()
    {
        var wait = new[] { "-n", "60", "127.0.0.1" };
        var r = new TaskRunner();
        AgentTask first = New("", "phone"), second = New("", "laptop"), mine = New("");
        Assert.Null(r.Start(first, System32("ping.exe"), wait, Path.GetTempPath()));
        Assert.NotNull(r.Start(second, System32("ping.exe"), wait, Path.GetTempPath()));
        Assert.Null(r.Start(mine, System32("ping.exe"), wait, Path.GetTempPath()));
        r.StopAll("by you");
        await Ended(first); await Ended(mine);
        Assert.Equal((WorkState.Stopped, "by you"), (first.State, first.Problem));
        var slow = new TaskRunner { Limit = TimeSpan.FromSeconds(1) };
        var late = New("");
        slow.Start(late, System32("ping.exe"), wait, Path.GetTempPath());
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
