using System.Text.Json.Nodes;
using GufoManager.Core.Gateway;
using GufoManager.Core.Mcp;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;
using Xunit;

namespace GufoManager.Tests;

/// <summary>Redesign, Work: tasks agents report, and the requests that belong to them.</summary>
public class AgentWorkTests
{
    private static readonly DateTime Now = new(2026, 12, 22, 14, 0, 0);
    private static WorkBook Book() => new(Path.Combine(Path.GetTempPath(), $"work-{Guid.NewGuid():N}.json"));
    private static MonitoredRequest Request(DateTime ended, string model = "Qwen 27", bool ok = true) =>
        new(ended, "a", model, "Hermes", "r1", new FinishedRequest(null, "/v1/chat/completions", 20, 40, 1000, PromptTokens: 100) { Ok = ok });

    [Fact]
    public void RequestsCountForTheStepUnderWay()
    {
        var b = Book();
        // The request that made it report, counted first or (the log is read later) last.
        b.Add("c1", "Hermes", true, Request(Now.AddSeconds(-5)));
        var t = b.Report("c1", "Hermes", "Tidy the notes", "Reading", WorkState.Working, Now);
        Assert.Single(b.Tasks);
        b.Add("c1", "Hermes", true, Request(Now.AddSeconds(-1)));
        b.Add("c1", "Hermes", true, Request(Now.AddMinutes(1)));
        Assert.Same(t, b.Report("c1", "Hermes", "Tidy the notes", "Writing", WorkState.Working, Now.AddMinutes(2)));
        b.Add("c1", "Hermes", true, Request(Now.AddMinutes(3), "Coder", ok: false));
        b.Add("c2", "Other", true, Request(Now.AddMinutes(3)));
        b.Report("c1", "Hermes", "Tidy the notes", null, WorkState.Done, Now.AddMinutes(4));

        Assert.Equal(2, b.Tasks.Count);
        Assert.Equal((WorkState.Done, Now.AddMinutes(4)), (t.State, t.Ended));
        Assert.Equal(new[] { "", "Reading", "Writing" }, t.Steps.Select(s => s.Name));
        Assert.Equal(4, t.Models.Sum(m => m.Requests));
        var last = Assert.Single(t.Steps[^1].Models);
        Assert.Equal(("Coder", 1, 1, 100L, 20L), (last.Model, last.Requests, last.Failed, last.TokensIn, last.TokensOut));
        // The same name again after it ended is a new task.
        Assert.NotSame(t, b.Report("c1", "Hermes", "Tidy the notes", null, WorkState.Working, Now.AddMinutes(5)));
    }

    [Fact]
    public void WorkThatIsNotReportedIsGroupedByTime()
    {
        var b = Book();
        b.Add("c1", "Hermes", true, Request(Now));
        b.Add("c1", "Hermes", true, Request(Now.AddMinutes(8)));
        b.Add("c1", "Hermes", true, Request(Now.AddMinutes(30)));
        b.Add("phone", "My phone", false, Request(Now));   // not an agent, and it reported nothing
        Assert.Equal(new[] { 1, 2 }, b.Tasks.Select(t => t.Models.Sum(m => m.Requests)));
        Assert.True(b.Tasks[1].Quiet(Now.AddMinutes(19)));
        Assert.False(b.Tasks[1].Quiet(Now.AddMinutes(17)));
    }

    [Fact]
    public void NamesAreShortAndKeptUntilCleared()
    {
        var file = Path.Combine(Path.GetTempPath(), $"work-{Guid.NewGuid():N}.json");
        try
        {
            var b = new WorkBook(file);
            b.Report("c1", "Hermes", new string('x', 500) + "\nsecond line", "a\u202Eb", WorkState.Working, Now);
            for (int i = 0; i < 80; i++) b.Report("c1", "Hermes", new string('x', 500), "step " + i, WorkState.Working, Now);
            for (int i = 0; i < 250; i++) b.Report("c2", "Other", "task " + i, null, WorkState.Working, Now);
            b.Report("c1", "Hermes", "Last", null, WorkState.Working, Now.AddMinutes(1));
            b.Save(Now, always: true);
            var again = new WorkBook(file);
            again.Load();
            Assert.Equal(WorkBook.Keep, again.Tasks.Count);
            Assert.Equal("Last", again.Tasks[0].Name);
            Assert.All(again.Tasks, t => Assert.True(t.Name.Length <= WorkBook.MaxName + 1 && t.Steps.Count <= WorkBook.MaxSteps));
            var old = again.Clear();
            again.Save(Now, always: true);
            Assert.DoesNotContain("Last", File.ReadAllText(file));
            again.Restore(old);
            Assert.Equal(WorkBook.Keep, again.Tasks.Count);
            File.WriteAllText(file, "[null, {\"Id\":\"x\",\"Steps\":null}, {}]");
            var odd = new WorkBook(file);
            odd.Load();
            Assert.Single(Assert.Single(odd.Tasks).Steps);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task OnlyAConnectionCanReport()
    {
        var server = new McpServer(new Echo(), "x");
        const string list = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""";
        const string call = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"report_progress","arguments":{"task":"t"}}}""";
        var limited = McpCaller.OtherDevice(false, null, connection: new Connection { Id = "c1", Groups = { "g" } });
        Assert.Contains("report_progress", await server.HandleTextAsync(list, limited));
        Assert.False((bool)JsonNode.Parse((await server.HandleTextAsync(call, limited))!)!["result"]!["isError"]!);
        Assert.DoesNotContain("report_progress", await server.HandleTextAsync(list, true));
        Assert.True((bool)JsonNode.Parse((await server.HandleTextAsync(call, true))!)!["result"]!["isError"]!);
    }

    private sealed class Echo : IMcpTools
    {
        public Task<McpToolResult> CallAsync(string name, JsonObject arguments, CancellationToken ct) => Task.FromResult(new McpToolResult(name));
    }
}
