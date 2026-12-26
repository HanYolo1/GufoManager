using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using GufoManager.Core.Gateway;
using GufoManager.Core.Mcp;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using Xunit;

namespace GufoManager.Tests;

/// <summary>Redesign: connections, each with its own key and only its own groups.</summary>
public class ConnectionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("gm-conn").FullName;
    private string FilePath => Path.Combine(_dir, ConnectionStore.FileName);
    public void Dispose() => Directory.Delete(_dir, true);

    private static readonly DateTime T0 = new(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);

    private static (Connection C, string Key) New(string name = "Phone", ConnectionKind kind = ConnectionKind.Device, ConnectionLevel level = ConnectionLevel.Use,
        bool approved = true, params string[] groups)
    {
        var c = new Connection { Id = name, Name = name, Kind = kind, Level = level, Groups = groups.ToList() };
        return (c, c.NewKey(DateTime.UtcNow, approved));
    }

    private static GatewayServer Server(string id, string model, bool running, string url = "http://127.0.0.1:1/v1") => new(id, id, "LLM", url, running ? model : "", model, running, Nickname: id, IsDefault: true);
    private static ModelGroup Group(string id, params string[] models) => new() { Id = id, Name = id, Models = models.ToList() };
    private static GatewaySnapshot Two(string url = "http://127.0.0.1:1/v1")
    {
        var groups = new[] { Group("coding", "a", "b"), Group("private", "c") };
        return new(new[] { Server("a", "model-a", true, url), Server("b", "model-b", false), Server("c", "model-c", true) }, groups, groups);
    }

    [Fact]
    public void The_file_has_no_key_and_comes_back_the_same()
    {
        var s = new ConnectionStore(FilePath);
        s.Load();
        var (c, key) = New(level: ConnectionLevel.Start, groups: "coding");
        s.Data.Connections.Add(c);
        s.Save();
        Assert.DoesNotContain(key, File.ReadAllText(FilePath));
        var again = new ConnectionStore(FilePath);
        again.Load();
        var found = ConnectionStore.Find(again.Data.Connections, key)!;
        Assert.Equal((c.Id, true, "coding"), (found.Id, found.MayStart, found.Groups.Single()));
        Assert.Null(ConnectionStore.Find(again.Data.Connections, key + "x"));
        Assert.Null(ConnectionStore.Find(again.Data.Connections, c.KeyHash));   // the hash itself opens nothing
        Assert.Null(ConnectionStore.Find(again.Data.Connections, null));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"Format\": 2, \"Connections\": [], \"ExistingKeyHash\": \"x\"}")]
    [InlineData("{\"Format\": 1, \"Connections\": [{\"Id\": \"x\", \"Level\": \"Everything\"}]}")]
    [InlineData("{\"Format\": 1, \"Connections\": [{\"Id\": \"x\", \"Level\": 9}]}")]
    public void A_file_it_cannot_read_lets_nobody_in_and_is_kept(string text)
    {
        File.WriteAllText(FilePath, text);
        var s = new ConnectionStore(FilePath);
        s.Load();
        Assert.NotNull(s.Problem);
        Assert.Empty(s.Data.Connections);
        Assert.Null(s.Data.ExistingKeyHash);
        s.Save();
        Assert.Contains(Directory.GetFiles(_dir), f => f.Contains("unreadable") && File.ReadAllText(f) == text);
    }

    [Fact]
    public void The_old_key_moves_once_and_restoring_old_settings_never_brings_a_removed_one_back()
    {
        var s = new ConnectionStore(FilePath);
        s.Load();
        var settings = new AppSettings { GatewayKey = "gm-old" };
        Assert.True(s.TakeOver(settings));
        Assert.Null(settings.GatewayKey);
        Assert.DoesNotContain("gm-old", File.ReadAllText(FilePath));
        Assert.True(new NetworkAccess { RequireKey = true, KeyHash = s.Data.ExistingKeyHash }.KeyOk("Bearer gm-old", null));
        s.Data.ExistingKeyHash = null;
        s.Save();
        var restored = new AppSettings { GatewayKey = "gm-old" };
        var next = new ConnectionStore(FilePath);
        next.Load();
        Assert.True(next.TakeOver(restored));
        Assert.Null(restored.GatewayKey);
        Assert.Null(next.Data.ExistingKeyHash);
        Assert.False(new NetworkAccess { RequireKey = true, KeyHash = null }.KeyOk("Bearer gm-old", null));
    }

    [Fact]
    public void It_sees_only_its_groups_models_and_nothing_says_there_are_others()
    {
        var all = Two();
        var use = all.For(New(groups: "coding").C);
        Assert.Equal(new[] { "a", "b" }, use.Servers.Select(s => s.Id));
        Assert.DoesNotContain(GatewayRouter.Names(use), n => n.Name.Contains('c') && n.Name.Contains("model-c"));
        var other = GatewayRouter.Resolve("model-c", use);
        var none = GatewayRouter.Resolve("model-x", use);
        Assert.Equal((404, 404), (other.Status, none.Status));
        Assert.Equal(GatewayHost.ErrorFor("Phone", "m", none), GatewayHost.ErrorFor("Phone", "m", other));
        Assert.False(use.StartAllowed);
        Assert.True(all.For(New(level: ConnectionLevel.Start, groups: "coding").C).StartAllowed);
        Assert.Empty(all.For(New(groups: "gone").C).Servers);   // its group was deleted: nothing, not everything
        var (c, _) = New(); c.AllModels = true;
        Assert.Equal(3, all.For(c).Servers.Count);
        Assert.Same(all, all.For(null));
    }

    private static McpHttpHost.Head Head(string target, string method = "GET") =>
        new(method, target, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["host"] = "192.168.1.20:41100" });

    [Fact]
    public void From_the_network_the_same_checks_apply_first()
    {
        IpRange.TryParse("192.168.1.0/24", out var lan, out _);
        var from = IPAddress.Parse("192.168.1.31");
        var net = new NetworkAccess { Ranges = new[] { lan! }, RequireKey = true, Local = () => Array.Empty<LocalNetwork>() };
        var (c, _) = New(groups: "coding");
        Assert.Null(GatewayHost.RemoteRefusal(Head("/v1/models"), 41100, from, net, c));
        Assert.Equal(401, GatewayHost.RemoteRefusal(Head("/v1/models"), 41100, from, net)!.Value.Status);
        Assert.Equal(403, GatewayHost.RemoteRefusal(Head("/v1/models"), 41100, IPAddress.Parse("10.0.0.1"), net, c)!.Value.Status);
        Assert.Equal(403, GatewayHost.RemoteRefusal(Head("/v1/models"), 41100, from, new NetworkAccess { Ranges = net.Ranges, Local = net.Local, Blocked = new[] { "192.168.1.31" } }, c)!.Value.Status);
        c.Paused = true;
        Assert.Contains("paused", GatewayHost.RemoteRefusal(Head("/v1/models"), 41100, from, net, c)!.Value.Text);
        c.Paused = false; c.Approved = false;
        Assert.Contains("approval", GatewayHost.RemoteRefusal(Head("/v1/models"), 41100, from, net, c)!.Value.Text);
    }

    [Fact]
    public void A_key_works_only_where_and_while_it_should()
    {
        var phone = IPAddress.Parse("192.168.1.31");
        var (app, _) = New("App", ConnectionKind.App);
        Assert.True(app.UsableFrom(null));
        Assert.False(app.UsableFrom(phone));
        var (c, _) = New(approved: false);
        Assert.True(c.UsableFrom(phone));
        c.OnlyFrom = "192.168.1.0/24"; Assert.True(c.UsableFrom(phone));
        c.OnlyFrom = "10.0.0.0/8"; Assert.False(c.UsableFrom(phone));
        c.OnlyFrom = "nonsense"; Assert.False(c.UsableFrom(phone));
        c.KeyMade = T0;
        Assert.False(c.Expired(T0.AddMinutes(59)));
        Assert.True(c.Expired(T0.AddMinutes(61)));
        c.Approved = true;
        Assert.False(c.Expired(T0.AddYears(1)));
    }

    [Fact]
    public async Task Through_the_Gateway_a_new_one_waits_for_the_ok_and_then_gets_its_models()
    {
        var (c, key) = New(approved: false, groups: "coding");
        using var gw = new GatewayHost(0, _ => Task.FromResult(Two())) { Connections = new[] { c } };
        var asked = new List<string>();
        gw.ApprovalNeeded += (x, from) => { lock (asked) asked.Add(x.Id + " " + from); };
        gw.Start();
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", key);
        using (var res = await http.GetAsync(GatewayHost.Url(gw.Port) + "/models")) Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal("Phone this PC", Assert.Single(asked));
        c.Approved = true;
        using (var still = await http.GetAsync(GatewayHost.Url(gw.Port) + "/models")) Assert.Equal(HttpStatusCode.Forbidden, still.StatusCode);   // the Gateway has its own copy
        gw.Connections = new[] { c };
        var list = await http.GetStringAsync(GatewayHost.Url(gw.Port) + "/models");
        Assert.Contains("model-a", list);
        Assert.DoesNotContain("model-b", list);   // stopped, and it may not start it
        Assert.DoesNotContain("model-c", list);
    }

    [Fact]
    public async Task Only_a_connection_that_may_start_models_starts_one()
    {
        var (use, useKey) = New("Use", groups: "coding");
        var (start, startKey) = New("Start", level: ConnectionLevel.Start, groups: "coding");
        var started = new List<string>();
        using var gw = new GatewayHost(0, _ => Task.FromResult(Two()))
        {
            Connections = new[] { use, start }, OthersMayStart = false,
            StartOnDemand = (s, by, ct) => { lock (started) started.Add($"{by.Label} {s.Id}"); return Task.FromResult<string?>("no: model-c is busy"); },
        };
        gw.Start();
        async Task<string> Ask(string? key, string model)
        {
            using var http = new HttpClient();
            if (key is not null) http.DefaultRequestHeaders.Authorization = new("Bearer", key);
            using var res = await http.PostAsync(GatewayHost.Url(gw.Port) + "/chat/completions", new StringContent("{\"model\":\"" + model + "\"}", Encoding.UTF8, "application/json"));
            Assert.False(res.IsSuccessStatusCode);
            return await res.Content.ReadAsStringAsync();
        }
        await Ask(null, "model-b");
        await Ask(useKey, "model-b");
        Assert.Empty(started);
        await Ask(startKey, "model-c");   // running, but not its
        Assert.Empty(started);
        Assert.DoesNotContain("model-c", await Ask(startKey, "model-b"));
        Assert.Equal("Start b", Assert.Single(started));
    }

    [Theory]
    [InlineData("remove", true)]
    [InlineData("pause", true)]
    [InlineData("narrow", true)]
    [InlineData("rename", false)]
    public async Task Taking_access_away_ends_the_answer_it_is_receiving(string what, bool ends)
    {
        // A server that starts an answer and never finishes it.
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        _ = Task.Run(async () =>
        {
            using var client = await server.AcceptTcpClientAsync();
            var st = client.GetStream();
            Assert.True(await st.ReadAsync(new byte[8192]) > 0);
            await st.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nTransfer-Encoding: chunked\r\n\r\n5\r\nhello\r\n"));
            await Task.Delay(TimeSpan.FromSeconds(20));
        });
        var (c, key) = New(groups: new[] { "coding", "private" });
        using var gw = new GatewayHost(0, _ => Task.FromResult(Two($"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/v1"))) { Connections = new[] { c } };
        gw.Start();
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", key);
        using var req = new HttpRequestMessage(HttpMethod.Post, GatewayHost.Url(gw.Port) + "/chat/completions") { Content = new StringContent("{\"model\":\"model-a\",\"stream\":true}", Encoding.UTF8, "application/json") };
        using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        var body = await res.Content.ReadAsStreamAsync();
        var buffer = new byte[64];
        Assert.True(await body.ReadAsync(buffer) > 0);
        var now = c.Copy();
        if (what == "pause") now.Paused = true;
        if (what == "narrow") now.Groups.Remove("private");
        if (what == "rename") now.Name = "Tablet";
        gw.Connections = what == "remove" ? Array.Empty<Connection>() : new[] { now };
        var more = Task.Run(async () => { try { return await body.ReadAsync(buffer); } catch (Exception e) when (e is IOException or HttpRequestException) { return 0; } });
        bool ended;
        try { await more.WaitAsync(TimeSpan.FromSeconds(ends ? 8 : 1)); ended = true; } catch (TimeoutException) { ended = false; }
        Assert.Equal(ends, ended);
    }

    private sealed class NoTools : IMcpTools
    {
        public List<string> Calls { get; } = new();
        public Task<McpToolResult> CallAsync(string name, JsonObject arguments, CancellationToken ct) { Calls.Add(name); return Task.FromResult(new McpToolResult("ok")); }
    }

    [Fact]
    public async Task Agent_tools_that_would_name_other_models_are_left_out_for_a_limited_connection()
    {
        var tools = new NoTools();
        var server = new McpServer(tools, "test");
        async Task<List<string>> Listed(McpCaller by) => JsonNode.Parse((await server.HandleTextAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", by))!)!["result"]!["tools"]!
            .AsArray().Select(t => (string)t!["name"]!).ToList();
        var use = await Listed(McpCaller.OtherDevice(false, null, connection: New(groups: "coding").C));
        Assert.Equal(new[] { "list_groups", "list_models", "recent_errors", "report_progress", "settings_advice" }, use.Order());
        var start = await Listed(McpCaller.OtherDevice(true, null, connection: New(level: ConnectionLevel.Start, groups: "coding").C));
        Assert.Contains("start_model", start);
        Assert.DoesNotContain("memory_use", start);
        Assert.DoesNotContain(start, n => McpServer.Tools.First(t => t.Name == n).Manage);
        foreach (var hidden in new[] { "benchmark_results", "memory_use", "model_updates", "start_model" })
            await server.HandleTextAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + hidden + "\",\"arguments\":{\"name\":\"a\"}}}",
                McpCaller.OtherDevice(false, null, connection: New(groups: "coding").C));
        Assert.Empty(tools.Calls);   // calling one that isn't listed runs nothing either
    }

    [Fact]
    public void Names_are_kept_short_clean_and_different()
    {
        var (c, _) = New("Phone");
        Assert.NotNull(ConnectionStore.NameProblem(" ", new[] { c }));
        Assert.NotNull(ConnectionStore.NameProblem("phone", new[] { c }));
        Assert.Null(ConnectionStore.NameProblem("phone", new[] { c }, c));
        Assert.Equal("ab", ConnectionStore.CleanName("a\u202Eb\n"));
        Assert.Equal(40, ConnectionStore.CleanName(new string('x', 90)).Length);
    }

    [Fact]
    public async Task On_this_pc_an_agent_gets_its_tools_through_the_Gateway_and_a_removed_one_gets_nothing()
    {
        var (c, key) = New("Agent", groups: "coding");
        c.Kind = ConnectionKind.Agent;
        var asked = new List<string?>();
        using var gw = new GatewayHost(0, _ => Task.FromResult(Two()))
        {
            Connections = new[] { c }, Mcp = (_, by, _, _, _) => { lock (asked) asked.Add(by.Connection?.Name); return Task.FromResult<string?>("{}"); },
        };
        gw.Start();
        async Task<HttpStatusCode> Ask(string? k, string path)
        {
            using var http = new HttpClient();
            if (k is not null) http.DefaultRequestHeaders.Authorization = new("Bearer", k);
            using var res = await http.PostAsync($"http://127.0.0.1:{gw.Port}{path}", new StringContent("{\"model\":\"nope\"}", Encoding.UTF8, "application/json"));
            return res.StatusCode;
        }
        Assert.Equal(HttpStatusCode.OK, await Ask(key, "/mcp"));
        Assert.Equal(HttpStatusCode.NotFound, await Ask(null, "/mcp"));   // without a key: the MCP endpoint itself
        Assert.Equal("Agent", Assert.Single(asked));
        gw.Connections = Array.Empty<Connection>();
        Assert.Equal(HttpStatusCode.Unauthorized, await Ask(key, "/mcp"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Ask(key, "/v1/chat/completions"));   // not taken as a program without a key
        Assert.Equal(HttpStatusCode.NotFound, await Ask("none", "/v1/chat/completions"));    // other apps' placeholder keys still pass
        gw.SharedKeyHash = Keys.Hash(key);
        Assert.Equal(HttpStatusCode.NotFound, await Ask(key, "/v1/chat/completions"));
    }
}
