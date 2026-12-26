using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using GufoManager.Core.Mcp;

namespace GufoManager.Tests;

/// <summary>0.13.0: Gufo Manager's MCP server, its HTTP endpoint, the stdio bridge and the harness settings.</summary>
public class McpTests
{
    private sealed class FakeTools : IMcpTools
    {
        public List<string> Calls { get; } = new();
        public Task<McpToolResult> CallAsync(string name, JsonObject arguments, CancellationToken ct)
        {
            Calls.Add(name + (McpServer.Arg(arguments, "name") is { } id ? ":" + id : ""));
            return Task.FromResult(name == "stop_model" ? McpToolResult.Error("busy") : new McpToolResult("{\"ok\":true}"));
        }
    }

    private static async Task<JsonObject> Ask(McpServer s, string json) => (JsonObject)JsonNode.Parse((await s.HandleTextAsync(json))!)!;

    [Theory]
    [InlineData("2025-06-18", "2025-06-18")]
    [InlineData("2024-11-05", "2024-11-05")]
    [InlineData("2099-01-01", McpServer.LatestLegacyVersion)]   // unknown: offer ours, the client decides
    public async Task Initialize_agrees_a_version_and_offers_tools(string asked, string agreed)
    {
        var r = await Ask(new McpServer(new FakeTools(), "0.13.0", "hello"),
            $$$"""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"{{{asked}}}","capabilities":{},"clientInfo":{"name":"t","version":"1"} } }""");
        Assert.Equal(agreed, (string?)r["result"]!["protocolVersion"]);
        Assert.NotNull(r["result"]!["capabilities"]!["tools"]);
        Assert.Equal("gufo-manager", (string?)r["result"]!["serverInfo"]!["name"]);
        Assert.Equal("hello", (string?)r["result"]!["instructions"]);
    }

    [Fact]
    public async Task Tools_list_has_seven_read_tools_and_three_control_tools()
    {
        // Manage review L1: the group and setup tools only for a caller set up with them.
        var bare = await Ask(new McpServer(new FakeTools(), "x"), """{"jsonrpc":"2.0","id":"a","method":"tools/list"}""");
        Assert.Equal(10, bare["result"]!["tools"]!.AsArray().Count);
        var r = (JsonObject)JsonNode.Parse((await new McpServer(new FakeTools(), "x").HandleTextAsync("""{"jsonrpc":"2.0","id":"a","method":"tools/list"}""", new McpCaller { Authorized = true, CanManage = true }))!)!;
        var tools = r["result"]!["tools"]!.AsArray();
        Assert.Equal(new[] { "list_models", "memory_use", "list_groups", "recent_errors", "benchmark_results", "model_updates",
                             "settings_advice", "start_model", "stop_model", "switch_group",
                             "create_group", "edit_group", "delete_group", "add_setup", "edit_setup", "delete_setup", "set_default_setup" },   // report_progress: connections only
            tools.Select(t => (string?)t!["name"]));
        Assert.All(tools.Take(7), t => Assert.True((bool)t!["annotations"]!["readOnlyHint"]!));
        Assert.All(tools.Skip(7).Take(3), t => Assert.Contains("off until the user turns them on", (string?)t!["description"]));
        // Redesign: creating, editing and deleting, behind their own switch.
        Assert.All(tools.Skip(10), t => Assert.Contains("creating, editing and deleting groups and setups through MCP or the REST API is off", (string?)t!["description"]));
        Assert.All(tools.Skip(10), t => Assert.False((bool)t!["annotations"]!["readOnlyHint"]!));
        // 0.33.0: the new read tools take an optional argument or none, so calling them bare always works.
        Assert.All(tools.Skip(3).Take(4), t => Assert.Null(t!["inputSchema"]!["required"]));
        Assert.Equal("a", (string?)r["id"]);
    }

    [Theory]
    [InlineData("recent_errors")]
    [InlineData("benchmark_results")]
    [InlineData("model_updates")]
    [InlineData("settings_advice")]
    public async Task New_read_tools_need_the_app_running(string name)
    {
        var r = await new DirectoryFileTools("nowhere.json").CallAsync(name, new System.Text.Json.Nodes.JsonObject(), default);
        Assert.True(r.IsError);
        Assert.Contains("Open Gufo Manager first", r.Text);
    }

    [Fact]
    public async Task A_newer_client_without_initialize_is_answered_too()
    {
        var tools = new FakeTools();
        var r = await Ask(new McpServer(tools, "x"),
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"start_model","arguments":{"name":"asr"},"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28"}}}""");
        Assert.Equal("complete", (string?)r["result"]!["resultType"]);
        Assert.False((bool)r["result"]!["isError"]!);
        Assert.Equal("{\"ok\":true}", (string?)r["result"]!["content"]![0]!["text"]);
        Assert.Equal(new[] { "start_model:asr" }, tools.Calls);
    }

    [Fact]
    public async Task Refusals_are_tool_errors_and_unknown_tools_are_protocol_errors()
    {
        var s = new McpServer(new FakeTools(), "x");
        var refused = await Ask(s, """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"stop_model","arguments":{"name":"text"}}}""");
        Assert.True((bool)refused["result"]!["isError"]!);
        var unknown = await Ask(s, """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"rm_rf"}}""");
        Assert.Equal(-32602, (int)unknown["error"]!["code"]!);
        var method = await Ask(s, """{"jsonrpc":"2.0","id":5,"method":"server/discover"}""");
        Assert.Equal(-32601, (int)method["error"]!["code"]!);
        var parse = await Ask(s, "{not json");
        Assert.Equal(-32700, (int)parse["error"]!["code"]!);
    }

    [Fact]
    public async Task Notifications_get_no_answer_and_batches_answer_only_requests()
    {
        var s = new McpServer(new FakeTools(), "x");
        Assert.Null(await s.HandleTextAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));
        var batch = JsonNode.Parse((await s.HandleTextAsync(
            """[{"jsonrpc":"2.0","method":"notifications/initialized"},{"jsonrpc":"2.0","id":9,"method":"ping"}]"""))!)!.AsArray();
        Assert.Single(batch);
        Assert.Equal(9, (int)batch[0]!["id"]!);
    }

    // ---- The HTTP endpoint
    private static McpHttpHost.Head H(string method, string target, params (string, string)[] headers) =>
        new(method, target, headers.ToDictionary(h => h.Item1, h => h.Item2, StringComparer.OrdinalIgnoreCase));

    [Fact]
    public void The_endpoint_takes_only_local_POSTs_to_mcp()
    {
        Assert.Null(McpHttpHost.Refusal(H("POST", "/mcp", ("Host", "127.0.0.1:41180")), 41180));
        Assert.Null(McpHttpHost.Refusal(H("POST", "/mcp", ("Host", "localhost:41180"), ("Origin", "http://localhost:3000")), 41180));
        Assert.Equal(405, McpHttpHost.Refusal(H("GET", "/mcp", ("Host", "127.0.0.1:41180")), 41180)?.Status);
        Assert.Equal(404, McpHttpHost.Refusal(H("POST", "/v1/chat", ("Host", "127.0.0.1:41180")), 41180)?.Status);
        // DNS rebinding: a web site's name pointed at 127.0.0.1 still sends its own Host
        Assert.Equal(403, McpHttpHost.Refusal(H("POST", "/mcp", ("Host", "evil.example:41180")), 41180)?.Status);
        Assert.Equal(403, McpHttpHost.Refusal(H("POST", "/mcp", ("Host", "127.0.0.1:41180"), ("Origin", "https://evil.example")), 41180)?.Status);
        Assert.Equal(403, McpHttpHost.Refusal(H("POST", "/mcp", ("Host", "127.0.0.1:41180"), ("Origin", "null")), 41180)?.Status);
        Assert.Equal(403, McpHttpHost.Refusal(H("POST", "/mcp"), 41180)?.Status);
    }

    private static McpHttpHost StartHost(McpServer s)
    {
        var host = new McpHttpHost(0, (text, ct) => s.HandleTextAsync(text, ct));
        host.Start();
        return host;
    }

    [Fact]
    public async Task The_endpoint_answers_JSON_and_202_for_notifications_over_one_connection()
    {
        using var host = StartHost(new McpServer(new FakeTools(), "x"));
        using var http = new HttpClient();
        var url = McpHttpHost.Url(host.Port);
        var ok = await http.PostAsync(url, new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("application/json", ok.Content.Headers.ContentType?.MediaType);
        Assert.Contains("list_models", await ok.Content.ReadAsStringAsync());
        var note = await http.PostAsync(url, new StringContent("""{"jsonrpc":"2.0","method":"notifications/initialized"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Accepted, note.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await http.GetAsync(url)).StatusCode);
        using var fromPage = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent("{}") };
        fromPage.Headers.Add("Origin", "https://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(fromPage)).StatusCode);
    }

    [Fact]
    public async Task The_endpoint_refuses_a_wrong_host_before_reading_the_body()
    {
        using var host = StartHost(new McpServer(new FakeTools(), "x"));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, host.Port);
        var s = tcp.GetStream();
        // Only the head is sent: the answer comes without waiting for the body it announces.
        await s.WriteAsync(Encoding.ASCII.GetBytes("POST /mcp HTTP/1.1\r\nHost: evil.example\r\nContent-Length: 1000\r\n\r\n"));
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var answer = await new StreamReader(s).ReadToEndAsync(cts.Token);
        Assert.StartsWith("HTTP/1.1 403", answer);
        Assert.Contains("Connection: close", answer);
    }

    [Fact]
    public async Task The_endpoint_reads_chunked_bodies_and_refuses_huge_ones()
    {
        using var host = StartHost(new McpServer(new FakeTools(), "x"));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, host.Port);
        var s = tcp.GetStream();
        var body = """{"jsonrpc":"2.0","id":7,"method":"ping"}""";
        var req = $"POST /mcp HTTP/1.1\r\nHost: 127.0.0.1:{host.Port}\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n" +
                  $"{body.Length:x}\r\n{body}\r\n0\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(req));
        var answer = await new StreamReader(s).ReadToEndAsync();
        Assert.StartsWith("HTTP/1.1 200", answer);
        Assert.Contains("\"id\":7", answer);

        using var http = new HttpClient();
        var big = await http.PostAsync(McpHttpHost.Url(host.Port), new StringContent(new string('x', McpHttpHost.MaxBody + 1)));
        Assert.Equal((HttpStatusCode)413, big.StatusCode);
    }

    [Fact]
    public async Task One_connection_past_the_limit_is_told_it_is_busy()
    {
        using var host = StartHost(new McpServer(new FakeTools(), "x"));
        var idle = new List<TcpClient>();
        try
        {
            for (int i = 0; i < McpHttpHost.MaxConnections; i++)
            {
                var c = new TcpClient();
                await c.ConnectAsync(IPAddress.Loopback, host.Port);
                idle.Add(c);
            }
            await Task.Delay(300);   // let the listener take them all

            using var extra = new TcpClient();
            await extra.ConnectAsync(IPAddress.Loopback, host.Port);
            var answer = await new StreamReader(extra.GetStream()).ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.StartsWith("HTTP/1.1 503", answer);
            Assert.Contains("Busy", answer);

            // Once one closes, the next is served again.
            idle[0].Dispose();
            idle.RemoveAt(0);
            await Task.Delay(300);
            using var http = new HttpClient();
            var ok = await http.PostAsync(McpHttpHost.Url(host.Port), new StringContent("""{"jsonrpc":"2.0","id":1,"method":"ping"}"""));
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }
        finally { foreach (var c in idle) c.Dispose(); }
    }

    [Theory]
    [InlineData("zz")]
    [InlineData("FFFFFFFF")]
    [InlineData("80000000")]
    [InlineData("123456789")]
    public async Task A_bad_chunk_size_gets_a_400(string size)
    {
        using var host = StartHost(new McpServer(new FakeTools(), "x"));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, host.Port);
        var s = tcp.GetStream();
        var req = $"POST /mcp HTTP/1.1\r\nHost: 127.0.0.1:{host.Port}\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n{size}\r\nabc\r\n0\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(req));
        var answer = await new StreamReader(s).ReadToEndAsync();
        Assert.StartsWith("HTTP/1.1 400", answer);
    }

    [Fact]
    public void A_taken_port_throws_so_the_app_can_say_so()
    {
        var holder = new TcpListener(IPAddress.Loopback, 0);
        holder.Start();
        try
        {
            using var host = new McpHttpHost(((IPEndPoint)holder.LocalEndpoint).Port, (_, _) => Task.FromResult<string?>(null));
            Assert.Throws<SocketException>(host.Start);
        }
        finally { holder.Stop(); }
    }

    // ---- The stdio bridge
    private static string TempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "gufo-mcp-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d);
        return d;
    }

    private const string ServersJson = """
        {
          "format": 1,
          "updated": "2026-12-06T18:00:00-05:00",
          "managerRunning": false,
          "activeGroup": { "id": "p1", "name": "Coding" },
          "servers": [ { "id": "text", "port": 8080, "model": "qwen4-35b-a3b", "running": true } ],
          "groups": [ { "id": "p1", "name": "Coding", "servers": [ "text" ] } ]
        }
        """;

    private static async Task<List<JsonObject>> RunBridge(McpBridge bridge, params string[] lines)
    {
        var output = new StringWriter { NewLine = "\n" };
        await bridge.RunAsync(new StringReader(string.Join("\n", lines) + "\n"), output);
        return output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => (JsonObject)JsonNode.Parse(l)!).ToList();
    }

    [Fact]
    public async Task Without_the_app_the_bridge_answers_from_servers_json_read_only()
    {
        var dir = TempDir();
        try
        {
            var file = Path.Combine(dir, "servers.json");
            File.WriteAllText(file, ServersJson);
            // A port nothing listens on: the app isn't running.
            var free = new TcpListener(IPAddress.Loopback, 0); free.Start(); int port = ((IPEndPoint)free.LocalEndpoint).Port; free.Stop();
            using var http = new HttpClient();
            var bridge = new McpBridge(new Uri(McpHttpHost.Url(port)), new McpServer(new DirectoryFileTools(file), "x"), http);
            var answers = await RunBridge(bridge,
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}""",
                """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
                """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"list_models"}}""",
                """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"start_model","arguments":{"name":"text"}}}""",
                """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"list_groups"}}""");
            Assert.Equal(new[] { 1, 2, 3, 4 }, answers.Select(a => (int)a["id"]!));
            var list = (string)answers[1]["result"]!["content"]![0]!["text"]!;
            Assert.StartsWith("Gufo Manager isn't running", list);
            Assert.Contains("qwen4-35b-a3b", list);
            Assert.True((bool)answers[2]["result"]!["isError"]!);
            Assert.Contains("Open Gufo Manager first", (string)answers[2]["result"]!["content"]![0]!["text"]!);
            Assert.Contains("\"Coding\"", (string)answers[3]["result"]!["content"]![0]!["text"]!);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task With_the_app_running_the_bridge_passes_messages_on()
    {
        var tools = new FakeTools();
        using var host = StartHost(new McpServer(tools, "x"));
        using var http = new HttpClient();
        var bridge = new McpBridge(new Uri(McpHttpHost.Url(host.Port)), new McpServer(new DirectoryFileTools("nowhere.json"), "x"), http);
        var answers = await RunBridge(bridge,
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"memory_use"}}""");
        Assert.Single(answers);
        Assert.Equal("{\"ok\":true}", (string)answers[0]["result"]!["content"]![0]!["text"]!);
        Assert.Equal(new[] { "memory_use" }, tools.Calls);
    }

    [Fact]
    public void The_bridge_reads_the_port_from_settings_and_respects_off()
    {
        var dir = TempDir();
        try
        {
            var settings = Path.Combine(dir, "settings.json");
            File.WriteAllText(settings, """{ "McpEnabled": true, "McpPort": 41999 }""");
            Assert.Equal("http://127.0.0.1:41999/mcp", McpBridge.EndpointFrom(settings)?.ToString());
            File.WriteAllText(settings, """{ "mcpEnabled": false }""");
            Assert.Null(McpBridge.EndpointFrom(settings));
            File.WriteAllText(settings, """{ "McpPort": 80 }""");
            Assert.Equal(McpHttpHost.Url(McpSettings.DefaultPort), McpBridge.EndpointFrom(settings)?.ToString());
            Assert.Equal(McpHttpHost.Url(McpSettings.DefaultPort), McpBridge.EndpointFrom(Path.Combine(dir, "missing.json"))?.ToString());
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Stdio_answers_are_one_line() =>
        Assert.Equal("{\"a\":1}", McpBridge.OneLine("{\n  \"a\": 1\n}"));

    // ---- Harness settings
    private static readonly McpConnection Http = new(true, "http://127.0.0.1:41180/mcp", @"C:\Users\me\AppData\Local\Programs\GufoManager\GufoManager.exe");
    private static readonly McpConnection Stdio = Http with { Http = false };

    [Fact]
    public void Claude_Code_gets_a_command_per_transport()
    {
        Assert.Equal("claude mcp add --transport http --scope user gufo-manager http://127.0.0.1:41180/mcp", McpClientConfig.ClaudeCode(Http));
        Assert.Equal(@"claude mcp add --transport stdio --scope user gufo-manager -- C:\Users\me\AppData\Local\Programs\GufoManager\GufoManager.exe --mcp",
            McpClientConfig.ClaudeCode(Stdio));
        Assert.Contains("-- \"C:\\Program Files\\G\\GufoManager.exe\" --mcp", McpClientConfig.ClaudeCode(Stdio with { ExePath = @"C:\Program Files\G\GufoManager.exe" }));
    }

    [Fact]
    public void VS_Code_merge_keeps_other_servers_and_replaces_its_own_entry()
    {
        var merged = JsonNode.Parse(McpAppFiles.PlanCopilot(
            """{ "mcpServers": { "other": { "type": "stdio", "command": "npx" }, "gufo-manager": { "type": "http", "url": "old", "tools": ["list_models"] } }, "keep": 1 }""", Stdio).Text!)!;
        Assert.Equal("npx", (string?)merged["mcpServers"]!["other"]!["command"]);
        Assert.Equal("stdio", (string?)merged["mcpServers"]!["gufo-manager"]!["type"]);
        Assert.Equal("--mcp", (string?)merged["mcpServers"]!["gufo-manager"]!["args"]![0]);
        Assert.Equal(1, (int)merged["keep"]!);
        Assert.Equal("list_models", (string?)merged["mcpServers"]!["gufo-manager"]!["tools"]![0]);   // a choice of tools made by hand stays
        Assert.Equal("http://127.0.0.1:41180/mcp", (string?)JsonNode.Parse(McpAppFiles.PlanCopilot(null, Http).Text!)!["mcpServers"]!["gufo-manager"]!["url"]);
        Assert.Equal(McpClientConfig.HermesChange.CantMerge, McpAppFiles.PlanCopilot("{ broken", Http).Change);
        Assert.Equal(McpClientConfig.HermesChange.CantMerge, McpAppFiles.PlanCopilot("""{ "mcpServers": [] }""", Http).Change);
    }

    [Fact]
    public void Hermes_gets_a_section_at_the_end_when_it_has_none()
    {
        var yaml = "model:\r\n  provider: custom\r\n";
        var (change, added) = McpClientConfig.AddToHermes(yaml, Stdio);
        Assert.Equal(McpClientConfig.HermesChange.Added, change);
        Assert.StartsWith(yaml, added);
        Assert.Contains("mcp_servers:\r\n  gufo-manager:\r\n    command: 'C:\\Users\\me\\AppData\\Local\\Programs\\GufoManager\\GufoManager.exe'\r\n    args: ['--mcp']\r\n", added);
        Assert.Equal(McpClientConfig.HermesChange.AlreadyThere, McpClientConfig.AddToHermes(added!, Stdio).Change);
        Assert.Equal(McpClientConfig.HermesChange.Updated, McpClientConfig.AddToHermes(added!, Http).Change);
        Assert.EndsWith("mcp_servers:\n  gufo-manager:\n    url: 'http://127.0.0.1:41180/mcp'\n", McpClientConfig.AddToHermes("# mcp_servers: not yet", Http).Text);
    }

    [Fact]
    public void Hermes_gets_an_entry_in_its_existing_section()
    {
        // The shape of a real Hermes config: other servers in the section, more settings after it.
        var yaml = "model:\n  default: qwen\nmcp_servers:\n  unsloth-studio:\n    url: http://127.0.0.1:8888/mcp/\n    enabled: false\ncomputer_use:\n  backend: cua\n";
        var (change, text) = McpClientConfig.AddToHermes(yaml, Http);
        Assert.Equal(McpClientConfig.HermesChange.Added, change);
        Assert.Equal("model:\n  default: qwen\nmcp_servers:\n  gufo-manager:\n    url: 'http://127.0.0.1:41180/mcp'\n  unsloth-studio:\n    url: http://127.0.0.1:8888/mcp/\n    enabled: false\ncomputer_use:\n  backend: cua\n", text);

        // Entries indented by 4 get Gufo Manager's entry indented by 4 too; CRLF files stay CRLF.
        var wide = McpClientConfig.AddToHermes("mcp_servers:   # tools\r\n    github:\r\n        command: npx\r\n", Stdio).Text!;
        Assert.StartsWith("mcp_servers:   # tools\r\n    gufo-manager:\r\n        command: 'C:\\Users\\me", wide);
        Assert.Contains("\r\n        args: ['--mcp']\r\n    github:\r\n        command: npx\r\n", wide);

        // An empty section gets the entry under it.
        Assert.Equal("mcp_servers:\n  gufo-manager:\n    url: 'http://127.0.0.1:41180/mcp'\nother: 1\n", McpClientConfig.AddToHermes("mcp_servers:\nother: 1\n", Http).Text);
    }

    [Fact]
    public void Hermes_is_left_alone_when_the_entry_is_there_or_the_section_is_unusual()
    {
        Assert.Equal(McpClientConfig.HermesChange.AlreadyThere,
            McpClientConfig.AddToHermes("mcp_servers:\n  other:\n    url: x\n  gufo-manager:\n    url: http://127.0.0.1:41180/mcp\n    enabled: true\n", Http).Change);
        Assert.Equal(McpClientConfig.HermesChange.Updated, McpClientConfig.AddToHermes("mcp_servers:\n  \"gufo-manager\":\n    url: x\n", Http).Change);
        // A gufo-manager setting deeper down isn't the entry.
        Assert.Equal(McpClientConfig.HermesChange.Added, McpClientConfig.AddToHermes("mcp_servers:\n  other:\n    gufo-manager: no\n", Http).Change);

        foreach (var odd in new[] { "mcp_servers: {}\n", "mcp_servers:\n\tgithub:\n\t\tcommand: npx\n", "mcp_servers:\n  a: 1\nmcp_servers:\n  b: 2\n" })
        {
            var (change, text) = McpClientConfig.AddToHermes(odd, Http);
            Assert.Equal(McpClientConfig.HermesChange.CantMerge, change);
            Assert.Null(text);
        }
    }

    [Fact]
    public void An_old_Hermes_entry_is_updated_and_keeps_its_other_settings()
    {
        // The real shape: an entry from an older Gufo Manager, without the MCP token, that Hermes marked enabled.
        var yaml = "mcp_servers:\n  unsloth-studio:\n    url: http://127.0.0.1:8888/mcp/\n    enabled: false\n  gufo-manager:\n    url: http://127.0.0.1:41180/mcp\n    enabled: true\ncomputer_use:\n  backend: cua\n";
        var withToken = Http with { Token = "secret-token-1234" };
        var plan = McpClientConfig.PlanHermes(yaml, withToken);
        Assert.Equal(McpClientConfig.HermesChange.Updated, plan.Change);
        Assert.Equal("mcp_servers:\n  unsloth-studio:\n    url: http://127.0.0.1:8888/mcp/\n    enabled: false\n  gufo-manager:\n    url: 'http://127.0.0.1:41180/mcp'\n    headers:\n      Authorization: 'Bearer secret-token-1234'\n    enabled: true\ncomputer_use:\n  backend: cua\n", plan.Text);
        // The preview hides the token.
        Assert.DoesNotContain("secret-token", plan.NewEntry);
        Assert.Contains("Bearer …1234", plan.NewEntry);
        Assert.Equal("gufo-manager:\n  url: http://127.0.0.1:41180/mcp\n  enabled: true", plan.OldEntry);
        // Once updated it's up to date; turning the token off takes the header out again.
        Assert.Equal(McpClientConfig.HermesChange.AlreadyThere, McpClientConfig.PlanHermes(plan.Text!, withToken).Change);
        var off = McpClientConfig.PlanHermes(plan.Text!, Http);
        Assert.Equal(McpClientConfig.HermesChange.Updated, off.Change);
        Assert.DoesNotContain("Authorization", off.Text);
        Assert.Contains("    enabled: true\n", off.Text);
    }

    [Fact]
    public void A_Hermes_entry_with_other_headers_or_on_one_line_is_left_alone()
    {
        Assert.Equal(McpClientConfig.HermesChange.CantMerge,
            McpClientConfig.PlanHermes("mcp_servers:\n  gufo-manager:\n    url: x\n    headers:\n      X-Other: 1\n", Http).Change);
        Assert.Equal(McpClientConfig.HermesChange.CantMerge,
            McpClientConfig.PlanHermes("mcp_servers:\n  gufo-manager: {url: x}\n", Http).Change);
        // CRLF files stay CRLF when updated.
        var crlf = McpClientConfig.PlanHermes("mcp_servers:\r\n  gufo-manager:\r\n    url: old\r\n", Http).Text!;
        Assert.Equal("mcp_servers:\r\n  gufo-manager:\r\n    url: 'http://127.0.0.1:41180/mcp'\r\n", crlf);
    }

    [Fact]
    public void Hermes_folder_is_found_like_hermes_finds_it()
    {
        Assert.Equal(@"D:\hermes-data", McpClientConfig.HermesHome(@" D:\hermes-data ", @"C:\Users\me\AppData\Local", @"C:\Users\me"));
        Assert.Equal(@"C:\Users\me\.hermes-work", McpClientConfig.HermesHome(@"~\.hermes-work", null, @"C:\Users\me"));
        Assert.Equal(@"C:\Users\me\AppData\Local\hermes", McpClientConfig.HermesHome(null, @"C:\Users\me\AppData\Local", @"C:\Users\me"));
        Assert.Equal(@"C:\Users\me\AppData\Local\hermes", McpClientConfig.HermesHome("", "", @"C:\Users\me"));
    }

    [Fact]
    public void Continue_gets_a_block_file()
    {
        var http = McpClientConfig.Continue(Http);
        Assert.Contains("schema: v1\nmcpServers:\n  - name: Gufo Manager\n    type: streamable-http\n    url: 'http://127.0.0.1:41180/mcp'", http);
        Assert.Contains("    type: stdio\n    command: 'C:\\Users", McpClientConfig.Continue(Stdio));
    }

    [Fact]
    public void A_backup_is_kept_before_a_config_changes()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "config.yaml");
            Assert.Null(McpClientConfig.Backup(path, DateTime.Now));
            File.WriteAllText(path, "old");
            var copy = McpClientConfig.Backup(path, new DateTime(2026, 12, 6, 18, 42, 0))!;
            Assert.EndsWith("config.yaml.gufo-backup-20261206-184200", copy);
            McpClientConfig.Write(path, "new");
            Assert.Equal(("old", "new"), (File.ReadAllText(copy), File.ReadAllText(path)));
        }
        finally { Directory.Delete(dir, true); }
    }
    [Fact]
    public void LM_Studio_gets_an_entry_and_an_old_one_is_brought_up_to_date()
    {
        var added = McpAppFiles.PlanLmStudio("{\n  \"mcpServers\": {}\n}", Http);
        Assert.Equal(McpClientConfig.HermesChange.Added, added.Change);
        Assert.Equal("http://127.0.0.1:41180/mcp", (string?)JsonNode.Parse(added.Text!)!["mcpServers"]!["gufo-manager"]!["url"]);
        Assert.Equal(McpClientConfig.HermesChange.Added, McpAppFiles.PlanLmStudio(null, Http).Change);
        Assert.Equal(McpClientConfig.HermesChange.AlreadyThere, McpAppFiles.PlanLmStudio(added.Text, Http).Change);

        // An old entry: other servers and the entry's own settings stay; the token is added, and hidden in the preview.
        var old = """{ "mcpServers": { "other": { "command": "npx" }, "gufo-manager": { "url": "http://127.0.0.1:41180/mcp", "disabled": false } } }""";
        var plan = McpAppFiles.PlanLmStudio(old, Http with { Token = "secret-token-1234" });
        Assert.Equal(McpClientConfig.HermesChange.Updated, plan.Change);
        var entry = JsonNode.Parse(plan.Text!)!["mcpServers"]!;
        Assert.Equal("npx", (string?)entry["other"]!["command"]);
        Assert.Equal("Bearer secret-token-1234", (string?)entry["gufo-manager"]!["headers"]!["Authorization"]);
        Assert.False((bool)entry["gufo-manager"]!["disabled"]!);
        Assert.DoesNotContain("secret-token", plan.NewEntry);

        foreach (var odd in new[] { "{ broken", "[]", """{ "mcpServers": [] }""", """{ "mcpServers": { "gufo-manager": { "url": "x", "headers": { "X-Other": "1" } } } }""", """{ "mcpServers": {}, "mcpServers": {} }""" })
            Assert.Equal(McpClientConfig.HermesChange.CantMerge, McpAppFiles.PlanLmStudio(odd, Http).Change);
    }

    [Fact]
    public void LM_Studio_folder_follows_its_home_pointer()
    {
        Assert.Equal(@"D:\lms", McpAppFiles.LmStudioHome(@"C:\Users\me", _ => " D:\\lms \n"));
        Assert.Equal(@"C:\Users\me\.lmstudio", McpAppFiles.LmStudioHome(@"C:\Users\me", _ => null));
        Assert.Equal(@"C:\Users\me\.lmstudio", McpAppFiles.LmStudioHome(@"C:\Users\me", _ => "relative\\path"));
    }

    [Fact]
    public void Continue_gets_an_item_in_its_mcpServers_list()
    {
        var yaml = "name: Local\nversion: 1.0.0\nschema: v1\nmodels:\n  - name: qwen\n    provider: openai\nmcpServers:\n  - name: GitHub\n    type: stdio\n    command: npx\ncontext:\n  - provider: code\n";
        var plan = McpAppFiles.PlanContinue(yaml, Http);
        Assert.Equal(McpClientConfig.HermesChange.Added, plan.Change);
        Assert.Equal("name: Local\nversion: 1.0.0\nschema: v1\nmodels:\n  - name: qwen\n    provider: openai\nmcpServers:\n  - name: GitHub\n    type: stdio\n    command: npx\n  - name: Gufo Manager\n    type: streamable-http\n    url: 'http://127.0.0.1:41180/mcp'\ncontext:\n  - provider: code\n", plan.Text);
        Assert.Equal(McpClientConfig.HermesChange.AlreadyThere, McpAppFiles.PlanContinue(plan.Text!, Http).Change);

        // No list yet: one at the end. A list at the left edge keeps that layout.
        Assert.EndsWith("mcpServers:\n  - name: Gufo Manager\n    type: streamable-http\n    url: 'http://127.0.0.1:41180/mcp'\n", McpAppFiles.PlanContinue("name: Local\n", Http).Text);
        var flush = McpAppFiles.PlanContinue("mcpServers:\n- name: GitHub\n  command: npx\n", Http).Text!;
        Assert.Equal("mcpServers:\n- name: GitHub\n  command: npx\n- name: Gufo Manager\n  type: streamable-http\n  url: 'http://127.0.0.1:41180/mcp'\n", flush);
    }

    [Fact]
    public void An_old_Continue_item_is_updated_and_keeps_its_other_settings()
    {
        var yaml = "mcpServers:\r\n  - name: Gufo Manager\r\n    type: streamable-http\r\n    url: http://127.0.0.1:9999/mcp\r\n    connectionTimeout: 30\r\n  - name: GitHub\r\n    command: npx\r\n";
        var plan = McpAppFiles.PlanContinue(yaml, Http with { Token = "secret-token-1234" });
        Assert.Equal(McpClientConfig.HermesChange.Updated, plan.Change);
        Assert.Equal("mcpServers:\r\n  - name: Gufo Manager\r\n    type: streamable-http\r\n    url: 'http://127.0.0.1:41180/mcp'\r\n    requestOptions:\r\n      headers:\r\n        Authorization: 'Bearer secret-token-1234'\r\n    connectionTimeout: 30\r\n  - name: GitHub\r\n    command: npx\r\n", plan.Text);
        Assert.DoesNotContain("secret-token", plan.NewEntry);
        Assert.Contains("url: http://127.0.0.1:9999/mcp", plan.OldEntry);

        foreach (var odd in new[] { "mcpServers: []\n", "mcpServers:\n  github:\n    command: npx\n", "mcpServers:\n\t- name: x\n", "mcpServers:\n  - a\nmcpServers:\n  - b\n" })
            Assert.Equal(McpClientConfig.HermesChange.CantMerge, McpAppFiles.PlanContinue(odd, Http).Change);
    }

    [Fact]
    public void Continue_gets_a_model_with_the_connections_key_and_its_other_models_stay()
    {
        const string key = "gm-0123456789abcdef";
        var yaml = "name: mine\nmodels:\n  - name: Other\n    provider: ollama\n    model: x\nmcpServers:\n  - name: GitHub\n    command: npx\n";
        var plan = McpAppFiles.PlanContinueModel(yaml, "http://127.0.0.1:41100/v1", "qwen4", key);
        Assert.Equal(McpClientConfig.HermesChange.Added, plan.Change);
        Assert.Equal("name: mine\nmodels:\n  - name: Other\n    provider: ollama\n    model: x\n  - name: Gufo Manager\n    provider: openai\n    model: 'qwen4'\n" +
            "    apiBase: 'http://127.0.0.1:41100/v1'\n    apiKey: 'gm-0123456789abcdef'\nmcpServers:\n  - name: GitHub\n    command: npx\n", plan.Text);
        Assert.DoesNotContain(key, plan.NewEntry);   // the preview hides it
        Assert.Contains("…cdef", plan.NewEntry);
        Assert.Equal(McpClientConfig.HermesChange.AlreadyThere, McpAppFiles.PlanContinueModel(plan.Text!, "http://127.0.0.1:41100/v1", "qwen4", key).Change);
        var kept = plan.Text!.Replace("model: 'qwen4'\n", "model: 'qwen4'\n    roles:\n      - chat\n");
        var update = McpAppFiles.PlanContinueModel(kept, "http://127.0.0.1:41100/v1", "qwen4", "gm-fedcba9876543210");
        Assert.Equal(McpClientConfig.HermesChange.Updated, update.Change);
        Assert.Contains("roles:\n      - chat", update.Text);
        Assert.DoesNotContain(key, update.Text);
        Assert.Equal(McpClientConfig.HermesChange.CantMerge, McpAppFiles.PlanContinueModel("models: []\n", "u", "m", key).Change);
    }

    [Fact]
    public void Claude_Code_is_set_up_with_its_own_command_and_the_preview_hides_the_key()
    {
        var c = new McpConnection(true, "http://127.0.0.1:41100/mcp", "x.exe", "gm-0123456789abcdef");
        Assert.Equal(new[] { "mcp", "add", "--transport", "http", "--scope", "user", "gufo-manager", "http://127.0.0.1:41100/mcp", "--header", "Authorization: Bearer gm-0123456789abcdef" }, McpClientConfig.ClaudeAdd(c));
        Assert.DoesNotContain("0123456789", McpClientConfig.HideTokens(McpClientConfig.ClaudeCode(c)));
        var there = Path.Combine(@"C:\Users\me", ".local", "bin", "claude.exe");
        Assert.Equal(there, McpClientConfig.FindClaude(@".;relative;C:\Windows", @"C:\Users\me", p => p == there));
        Assert.Null(McpClientConfig.FindClaude(".", @"C:\Users\me", p => !Path.IsPathFullyQualified(p)));   // never one from the current folder
    }

    [Fact]
    public async Task The_program_with_a_connections_key_asks_the_Gateway_and_never_lists_every_model_itself()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "{\"GatewayEnabled\":true,\"GatewayPort\":41234}");
            Assert.Equal("http://127.0.0.1:41234/mcp", McpBridge.GatewayFrom(file)!.ToString());
            File.WriteAllText(file, "{\"GatewayEnabled\":false}");
            Assert.Null(McpBridge.GatewayFrom(file));
        }
        finally { File.Delete(file); }
        Assert.True((await new NoGatewayTools().CallAsync("list_models", new(), default)).IsError);
        Assert.Contains("\"GUFO_MANAGER_KEY\": \"gm-x\"", McpClientConfig.AsProgram(@"C:\a\GufoManager.exe", "gm-x"));
    }
}
