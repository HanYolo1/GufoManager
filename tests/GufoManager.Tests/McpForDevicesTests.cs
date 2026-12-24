using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using GufoManager.Core.Gateway;
using GufoManager.Core.Mcp;
using GufoManager.Core.Settings;
using Xunit;

namespace GufoManager.Tests;

/// <summary>0.62.0: other devices reading Gufo Manager's MCP tools through the Gateway, never the control ones.</summary>
public class McpForDevicesTests
{
    private sealed class FakeTools : IMcpTools
    {
        public List<string> Calls { get; } = new();
        public Task<McpToolResult> CallAsync(string name, JsonObject arguments, CancellationToken ct)
        {
            Calls.Add(name);
            return Task.FromResult(name == "stop_server" && McpServer.Arg(arguments, "id") == "busy" ? McpToolResult.Error("busy") : new McpToolResult("{\"ok\":true}"));
        }

        public bool LastRemote;
        public Task<McpToolResult> CallAsync(string name, JsonObject arguments, bool remote, CancellationToken ct)
        {
            LastRemote = remote;
            return CallAsync(name, arguments, ct);
        }
    }

    private static string Call(string tool) => "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\",\"arguments\":{\"id\":\"llm\"}}}";
    private const string List = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""";

    [Fact]
    public async Task Read_only_lists_and_runs_only_the_reading_tools()
    {
        var tools = new FakeTools();
        var server = new McpServer(tools, "test");
        var names = JsonNode.Parse((await server.HandleTextAsync(List, McpCaller.OtherDevice(false, null)))!)!["result"]!["tools"]!.AsArray().Select(t => (string)t!["name"]!).ToList();
        Assert.Equal(McpServer.Tools.Where(t => !t.Control).Select(t => t.Name), names);
        Assert.DoesNotContain("start_server", names);
        foreach (var control in McpServer.Tools.Where(t => t.Control).Select(t => t.Name))
        {
            var answer = JsonNode.Parse((await server.HandleTextAsync(Call(control), new McpCaller { Authorized = true, ReadOnly = true }))!)!["result"]!;
            Assert.True((bool)answer["isError"]!);
            Assert.Contains("Not from other devices", (string)answer["content"]![0]!["text"]!);
        }
        Assert.Empty(tools.Calls);   // even with the token, nothing was started or stopped
        var read = JsonNode.Parse((await server.HandleTextAsync(Call("list_servers"), McpCaller.OtherDevice(false, null)))!)!["result"]!;
        Assert.False((bool)read["isError"]!);
        Assert.Equal(new[] { "list_servers" }, tools.Calls);
        // On this PC, unchanged: every tool is listed.
        Assert.Equal(McpServer.Tools.Count, JsonNode.Parse((await server.HandleTextAsync(List, true))!)!["result"]!["tools"]!.AsArray().Count);
    }

    [Fact]
    public void The_gateway_lets_mcp_through_only_when_turned_on_with_post_and_the_key()
    {
        IpRange.TryParse("192.168.1.0/24", out var lan, out _);
        var phone = IPAddress.Parse("192.168.1.31");
        NetworkAccess Access(bool mcp) => new() { Ranges = new[] { lan! }, Key = "gm-k", RequireKey = true, Mcp = mcp, Local = () => Array.Empty<LocalNetwork>() };
        McpHttpHost.Head Head(string method = "POST", string? auth = "Bearer gm-k") =>
            new(method, "/mcp", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["host"] = "192.168.1.20:41100", ["authorization"] = auth ?? "" });
        Assert.Equal(404, GatewayHost.RemoteRefusal(Head(), 41100, phone, Access(false))?.Status);
        Assert.Null(GatewayHost.RemoteRefusal(Head(), 41100, phone, Access(true)));
        Assert.Equal(405, GatewayHost.RemoteRefusal(Head("GET"), 41100, phone, Access(true))?.Status);
        Assert.Equal(401, GatewayHost.RemoteRefusal(Head(auth: "Bearer wrong"), 41100, phone, Access(true))?.Status);
        Assert.Equal(403, GatewayHost.RemoteRefusal(Head(), 41100, IPAddress.Parse("10.9.9.9"), Access(true))?.Status);
        Assert.Equal("MCP tools/call list_servers", GatewayHost.McpWhat(Call("list_servers")));
        Assert.Equal("MCP tools/list", GatewayHost.McpWhat(List));
        Assert.Equal("MCP", GatewayHost.McpWhat("not json"));
    }

    [Fact]
    public void Control_for_other_devices_needs_the_key_asked_for_and_set()
    {
        Assert.True(new NetworkAccess { Mcp = true, McpControl = true, RequireKey = true, Key = "gm-k" }.McpControlInEffect);
        Assert.False(new NetworkAccess { Mcp = true, McpControl = true, RequireKey = false, Key = "gm-k" }.McpControlInEffect);
        Assert.False(new NetworkAccess { Mcp = true, McpControl = true, RequireKey = true, Key = null }.McpControlInEffect);
        Assert.False(new NetworkAccess { Mcp = false, McpControl = true, RequireKey = true, Key = "gm-k" }.McpControlInEffect);
    }

    private static string Call(string tool, string id, int n) =>
        "{\"jsonrpc\":\"2.0\",\"id\":" + n + ",\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\",\"arguments\":{\"id\":\"" + id + "\"}}}";

    [Fact]
    public async Task Every_control_call_in_a_batch_is_reported_with_its_own_result()
    {
        var tools = new FakeTools();
        var server = new McpServer(tools, "test");
        var seen = new List<string>();
        var caller = McpCaller.OtherDevice(true, (tool, arg, r, _) => seen.Add($"{tool} {arg} {(r.IsError ? "refused" : "ok")}"));
        // A malformed element (method not a string) first, then a stop that works, one refused, and a read.
        var batch = "[{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":5}," + Call("stop_server", "llm-3", 2) + "," + Call("stop_server", "busy", 3) + "," + Call("list_servers", "x", 4) + "]";
        var answer = await server.HandleTextAsync(batch, caller);
        Assert.Equal(new[] { "stop_server llm-3 ok", "stop_server busy refused" }, seen);
        Assert.Equal(new[] { "stop_server", "stop_server", "list_servers" }, tools.Calls);
        Assert.True(tools.LastRemote);
        Assert.NotNull(answer);
    }

    [Fact]
    public async Task Other_devices_get_at_most_20_messages_and_3_control_calls_a_request()
    {
        var tools = new FakeTools();
        var server = new McpServer(tools, "test");
        var seen = new List<string>();
        var many = "[" + string.Join(",", Enumerable.Range(1, 21).Select(i => Call("list_servers", "x", i))) + "]";
        Assert.Contains("Too many messages", await server.HandleTextAsync(many, McpCaller.OtherDevice(true, null)));
        Assert.Empty(tools.Calls);
        var four = "[" + string.Join(",", Enumerable.Range(1, 4).Select(i => Call("start_server", "s" + i, i))) + "]";
        await server.HandleTextAsync(four, McpCaller.OtherDevice(true, (tool, arg, r, _) => seen.Add(arg + (r.IsError ? " refused" : ""))));
        Assert.Equal(3, tools.Calls.Count);
        Assert.Equal(new[] { "s1", "s2", "s3", "s4 refused" }, seen);
        // An id longer than 100 characters is cut in the report.
        seen.Clear();
        await server.HandleTextAsync(Call("start_server", new string('a', 300), 1), McpCaller.OtherDevice(true, (tool, arg, r, _) => seen.Add(arg)));
        Assert.True(seen[0].Length <= 101);
        // This PC: no limits.
        Assert.DoesNotContain("Too many", await server.HandleTextAsync(many, true));
    }

    [Fact]
    public void Folders_with_spaces_leave_nothing_behind()
    {
        Assert.Equal("can't open <path>/x.gguf: no such file", McpRedact.Text(@"can't open D:\My Models\Secret Project\x.gguf: no such file", null, null));
        Assert.Equal("<path>/a.gguf and <path>/b.gguf", McpRedact.Text(@"D:\m\a.gguf and E:\My Models\b.gguf", null, null));
        Assert.Equal("<path>/x.gguf", McpRedact.Text(@"C:\Users\Someone Else\My Models\x.gguf", null, null));
    }

    [Theory]
    [InlineData("open D:/My Models/Secret Project/x.gguf: no such file", "open <path>/x.gguf: no such file")]
    [InlineData("context 64k, --mmproj D:/My Models/Secret Project/x.gguf", "context 64k, --mmproj <path>/x.gguf")]
    [InlineData(@"open D:\My Models/Secret Project/x.gguf", "open <path>/x.gguf")]
    [InlineData("open //nas/My Share/Secret Project/x.gguf: no", "open <path>/x.gguf: no")]
    [InlineData("open C:/Users/Someone Else/My Models/x.gguf", "open <path>/x.gguf")]
    [InlineData(@"'C:\O'Brien Secret\models\x.gguf' is missing", "'<path>/x.gguf' is missing")]
    [InlineData(@"open D:\My O'Brien Files\x.gguf", "open <path>/x.gguf")]
    // What isn't part of a path stays.
    [InlineData("D:/m/x.gguf 61 tokens/s", "<path>/x.gguf 61 tokens/s")]
    [InlineData(@"D:\m\x.gguf: 61 tokens/s", "<path>/x.gguf: 61 tokens/s")]
    [InlineData("see https://example.com/a b/c and a / b, 12 tokens/s", "see https://example.com/a b/c and a / b, 12 tokens/s")]
    public void Forward_slashes_and_apostrophes_leave_no_folder_behind(string text, string expected) =>
        Assert.Equal(expected, McpRedact.Text(text, null, null));

    [Fact]
    public void Text_made_to_be_slow_is_redacted_quickly()
    {
        McpRedact.Text(@"warm up C:\a b\c gufo serve", null, null);
        foreach (var slow in new[]
        {
            @"C:\a" + string.Concat(Enumerable.Repeat(" b", 240_000)) + @"\",      // took over a minute, at a third of this length
            @"C:\a" + string.Concat(Enumerable.Repeat(" b", 240_000)),
            string.Concat(Enumerable.Repeat("a.", 80_000)),                        // one long word
            string.Concat(Enumerable.Repeat("C:", 80_000)),
            string.Concat(Enumerable.Repeat(@"\\a", 53_000)),
            string.Concat(Enumerable.Repeat("/home", 32_000)),
            string.Concat(Enumerable.Repeat("gufo ", 32_000)),
            "gufo" + new string(' ', 160_000),
            new string(' ', 160_000) + @"\",
            "C:/a" + string.Concat(Enumerable.Repeat(" b", 240_000)) + "/",
            "C:/a" + string.Concat(Enumerable.Repeat(" b'b", 120_000)),
            string.Concat(Enumerable.Repeat("//a", 80_000)),
        })
        {
            // The best of three tries: a busy build machine can stall one, but text that is really slow is slow each time.
            string clean = "";
            long ms = long.MaxValue;
            for (int i = 0; i < 3 && (clean == McpRedact.Withheld || ms >= 200); i++)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                clean = McpRedact.Text(slow, null, null);
                ms = clock.ElapsedMilliseconds;
            }
            Assert.NotEqual(McpRedact.Withheld, clean);   // quick by itself, not cut short by the time limit
            Assert.True(ms < 200, $"{slow[..12]}... took {ms} ms");
        }
    }

    [Fact]
    public void Paths_relative_to_a_drive_and_quoted_command_lines_are_redacted_too()
    {
        Assert.Equal("open <path>/x.gguf", McpRedact.Text(@"open D:secret\My Models\x.gguf", null, null));
        Assert.Equal("ran <command line>", McpRedact.Text(@"ran C:\Gufo\gufo.exe serve llm --model x", null, null));
        Assert.Equal("ratio a:b, 10:30", McpRedact.Text("ratio a:b, 10:30", null, null));
    }

    [Fact]
    public async Task What_the_caller_sent_comes_back_cut_short()
    {
        var server = new McpServer(new FakeTools(), "test");
        var big = new string('x', 100_000);
        Assert.True((await server.HandleTextAsync(Call(big), McpCaller.OtherDevice(true, null)))!.Length < 400);
        Assert.True((await server.HandleTextAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + big + "\"}", McpCaller.OtherDevice(true, null)))!.Length < 400);
        Assert.True(GatewayHost.ErrorFor("192.168.1.31", big, GatewayRoute.Fail("x", 404)).Length < 400);
        Assert.True(GatewayHost.ErrorFor("192.168.1.31", big, GatewayRoute.Fail("x", 503)).Length < 400);
    }

    private sealed class LeakyTools : IMcpTools
    {
        public const string Path = @"C:\Users\John Smith\models\secret\m.gguf";
        public Task<McpToolResult> CallAsync(string name, JsonObject arguments, CancellationToken ct) => name switch
        {
            "benchmark_results" => Task.FromResult(new McpToolResult(new JsonObject
            {
                ["runs"] = new JsonArray(new JsonObject { ["model"] = Path, ["settings"] = "context 64k, --mmproj " + Path, ["tokensPerSecond"] = 61.4 }),
            }.ToJsonString())),
            "model_updates" => Task.FromResult(new McpToolResult(new JsonObject { ["aFieldAddedLater"] = "see " + Path }.ToJsonString())),
            "start_server" => Task.FromResult(McpToolResult.Error("Couldn't create the log folder " + Path)),
            "stop_server" => Task.FromResult(new McpToolResult("Stopped it; its log is " + Path)),
            _ => throw new InvalidOperationException("Could not find file '" + Path + "'"),
        };
    }

    [Fact]
    public async Task Every_answer_to_another_device_is_redacted_and_this_pc_gets_the_full_text()
    {
        var server = new McpServer(new LeakyTools(), "test");
        var reported = new List<string>();
        foreach (var tool in McpServer.Tools.Select(t => t.Name))
        {
            string TextOf(string? answer) => (string)JsonNode.Parse(answer!)!["result"]!["content"]![0]!["text"]!;
            var remote = TextOf(await server.HandleTextAsync(Call(tool), McpCaller.OtherDevice(true, (_, _, r, _) => reported.Add(r.Text))));
            Assert.DoesNotContain("John", remote);
            Assert.DoesNotContain("Users", remote);
            Assert.DoesNotContain("secret", remote);
            Assert.Contains("m.gguf", remote);   // what it's about still shows
            Assert.Contains("John Smith", TextOf(await server.HandleTextAsync(Call(tool), true)));
        }
        // Activity on this PC keeps the full reason of each control call.
        Assert.Equal(McpServer.Tools.Count(t => t.Control), reported.Count);
        Assert.All(reported, r => Assert.Contains("John Smith", r));
        var numbers = JsonNode.Parse(McpRedact.Answer("{\"runs\":[{\"tokensPerSecond\":61.4,\"imported\":true}]}"))!["runs"]![0]!;
        Assert.Equal(61.4, (double)numbers["tokensPerSecond"]!);
        Assert.True((bool)numbers["imported"]!);
    }

    [Fact]
    public void Error_text_for_other_devices_has_no_paths_or_command_lines()
    {
        var line = @"2026-12-19 [ERROR] failed to load C:\Users\someone\.lmstudio\models\x\model.Q4_K_M.gguf: out of memory";
        var clean = McpRedact.Text(line);
        Assert.DoesNotContain(@"C:\", clean);
        Assert.DoesNotContain("someone", clean);
        Assert.Contains("model.Q4_K_M.gguf", clean);
        Assert.Contains("out of memory", clean);
        Assert.Equal("ran <command line>", McpRedact.Text(@"ran C:\Gufo\gufo.exe serve --port 8092 llm --model q"));
        Assert.Contains("<path>", McpRedact.Text(@"see \\server\share\logs\llm.log"));
    }

    [Fact]
    public void Paths_with_spaces_and_forward_slashes_dont_leak_the_user_name()
    {
        const string home = @"C:\Users\John Smith", user = "jsmith";
        foreach (var line in new[]
        {
            @"failed to open C:\Users\John Smith\.lmstudio\models\a.gguf: no such file",
            "failed to open C:/Users/John Smith/.lmstudio/models/a.gguf: no such file",
            @"log at D:\Users\John Smith\x\llm.log",
            "jsmith's cache /home/jsmith/.cache/hf/model.gguf",
        })
        {
            var clean = McpRedact.Text(line, home, user);
            Assert.DoesNotContain("John", clean);
            Assert.DoesNotContain("Smith", clean);
            Assert.DoesNotContain("jsmith", clean);
        }
        Assert.Contains("no such file", McpRedact.Text(@"failed to open C:\Users\John Smith\a.gguf: no such file", home, user));
    }

    [Fact]
    public void Ids_kinds_and_urls_stay_as_they_are_whatever_the_user_name()
    {
        // A user named like part of an id or a kind.
        foreach (var user in new[] { "qwen", "llm" })
        {
            var json = new JsonObject
            {
                ["activeProfile"] = new JsonObject { ["id"] = "qwen-main", ["name"] = "Coding" },
                ["servers"] = new JsonArray(new JsonObject { ["id"] = "qwen-main", ["kind"] = "llm", ["baseUrl"] = "http://127.0.0.1:8092/v1", ["model"] = "qwen4-35b-a3b-q8" }),
                ["profiles"] = new JsonArray(new JsonObject { ["id"] = "p1", ["servers"] = new JsonArray("qwen-main", "llm-2") }),
            };
            var before = json.ToJsonString();
            Assert.Equal(before, McpRedact.Json(json.DeepClone())!.ToJsonString());
            Assert.Equal("http://127.0.0.1:8092/v1", McpRedact.Text("http://127.0.0.1:8092/v1", @"C:\Users\" + user, user));
        }
        Assert.Equal("see http://localhost:41100/v1 now", McpRedact.Text("see http://localhost:41100/v1 now", null, null));
        Assert.Equal("ab", McpRedact.Text("ab", null, "ab"));   // names under 3 characters aren't replaced
    }

    [Fact]
    public void A_table_full_of_blocked_addresses_refuses_a_new_one()
    {
        using var gw = new GatewayHost(0, _ => Task.FromResult(GatewaySnapshot.Empty));
        var now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
        gw.Now = () => now;
        for (int i = 0; i < GatewayHost.MaxThrottled; i++)
            for (int k = 0; k < GatewayHost.BadKeyLimit; k++) gw.KeyThrottle($"10.{i / 65536 % 256}.{i / 256 % 256}.{i % 256}", failed: true);
        Assert.True(gw.KeyThrottle("192.168.50.50"));
        now += TimeSpan.FromSeconds(61);
        Assert.False(gw.KeyThrottle("192.168.50.50"));
    }

    [Fact]
    public void Model_paths_become_file_names_for_other_devices()
    {
        Assert.Equal("model.Q4_K_M.gguf", McpRedact.Model(@"C:\Users\someone\.lmstudio\models\model.Q4_K_M.gguf"));
        Assert.Equal("model.gguf", McpRedact.Model("/home/someone/model.gguf"));
        Assert.Equal("qwen4-35b-a3b-q8", McpRedact.Model("qwen4-35b-a3b-q8"));
        Assert.Equal("unsloth/Qwen3-8B-GGUF", McpRedact.Model("unsloth/Qwen3-8B-GGUF"));
        var json = new JsonObject { ["servers"] = new JsonArray(new JsonObject { ["id"] = "llm-2", ["model"] = @"C:\Users\someone\m.gguf", ["log"] = @"C:\Users\someone\llm.log" }) };
        var clean = McpRedact.Json(json)!.ToJsonString();
        Assert.DoesNotContain("someone", clean);
        Assert.Contains("\"model\":\"m.gguf\"", clean);
        Assert.Contains("llm-2", clean);
    }

    [Fact]
    public void Wrong_keys_count_per_ipv6_64_and_a_full_table_keeps_blocked_addresses()
    {
        Assert.Equal("2001:db8:1:2::/64", GatewayHost.ThrottleKey("2001:db8:1:2:aaaa:bbbb:cccc:dddd"));
        Assert.Equal("192.168.1.9", GatewayHost.ThrottleKey("::ffff:192.168.1.9"));
        using var gw = new GatewayHost(0, _ => Task.FromResult(GatewaySnapshot.Empty));
        var now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
        gw.Now = () => now;
        // One device rotating through its /64 is still blocked.
        for (int i = 1; i <= GatewayHost.BadKeyLimit; i++) gw.KeyThrottle($"2001:db8:1:2::{i:x}", failed: true);
        Assert.True(gw.KeyThrottle("2001:db8:1:2::ffff"));
        // Filling the table with other addresses doesn't free it.
        for (int i = 0; i < GatewayHost.MaxThrottled + 10; i++) gw.KeyThrottle($"10.{i / 65536 % 256}.{i / 256 % 256}.{i % 256}", failed: true);
        Assert.True(gw.KeyThrottle("2001:db8:1:2::1"));
    }

    [Fact]
    public void A_right_key_clears_only_its_own_address_not_the_whole_64()
    {
        using var gw = new GatewayHost(0, _ => Task.FromResult(GatewaySnapshot.Empty));
        const string bad = "2001:db8:1:2::bad", good = "2001:db8:1:2::900d";
        for (int i = 0; i < GatewayHost.BadKeyLimit - 1; i++) Assert.False(gw.KeyThrottle(bad, failed: true));
        gw.KeyThrottle(good, ok: true);
        gw.KeyThrottle(bad, failed: true);
        Assert.True(gw.KeyThrottle(bad));   // the count went on
        // A device that mistyped its own key starts over once it gets it right.
        const string phone = "2001:db8:9:9::1";
        for (int round = 0; round < 3; round++)
        {
            for (int i = 0; i < GatewayHost.BadKeyLimit - 1; i++) Assert.False(gw.KeyThrottle(phone, failed: true));
            Assert.False(gw.KeyThrottle(phone, ok: true));
        }
        Assert.False(gw.KeyThrottle(phone));
    }

    [Fact]
    public void Routing_errors_for_other_devices_name_no_servers_or_profiles()
    {
        const string full = "Model \"q\" (Main server) isn't running, and it isn't in task profile \"Coding\".";
        foreach (var status in new[] { 400, 404, 503 })
        {
            var route = GatewayRoute.Fail(full, status);
            Assert.Equal(full, GatewayHost.ErrorFor(null, "q", route));
            var remote = GatewayHost.ErrorFor("192.168.1.31", "q", route);
            Assert.DoesNotContain("Main server", remote);
            Assert.DoesNotContain("Coding", remote);
        }
        Assert.Contains("\"q\"", GatewayHost.ErrorFor("192.168.1.31", "q", GatewayRoute.Fail(full, 503)));
    }

    [Fact]
    public async Task A_control_call_cancelled_after_it_started_is_reported_as_maybe_done()
    {
        var server = new McpServer(new SlowTools(), "test");
        var seen = new List<McpOutcome>();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            server.HandleTextAsync(Call("stop_server", "llm-3", 1), McpCaller.OtherDevice(true, (t, a, r, o) => seen.Add(o)), cts.Token));
        Assert.Equal(new[] { McpOutcome.Cancelled }, seen);
    }

    private sealed class SlowTools : IMcpTools
    {
        public async Task<McpToolResult> CallAsync(string name, JsonObject arguments, CancellationToken ct)
        {
            await Task.Delay(5000, ct);
            return new McpToolResult("{}");
        }
    }

    [Fact]
    public void Wrong_keys_from_one_address_are_refused_for_a_minute()
    {
        using var gw = new GatewayHost(0, _ => Task.FromResult(GatewaySnapshot.Empty));
        var now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
        gw.Now = () => now;
        for (int i = 0; i < 4; i++) Assert.False(gw.KeyThrottle("192.168.1.9", failed: true));
        Assert.False(gw.KeyThrottle("192.168.1.9"));
        gw.KeyThrottle("192.168.1.9", failed: true);       // the 5th
        Assert.True(gw.KeyThrottle("192.168.1.9"));
        Assert.True(gw.KeyThrottle("192.168.1.9", ok: true));   // even the right key waits out the minute
        Assert.False(gw.KeyThrottle("192.168.1.10"));
        now += TimeSpan.FromSeconds(61);
        Assert.False(gw.KeyThrottle("192.168.1.9"));
        // Wrong keys spread out over more than a minute don't add up.
        for (int i = 0; i < 4; i++) { gw.KeyThrottle("10.0.0.2", failed: true); now += TimeSpan.FromSeconds(20); }
        gw.KeyThrottle("10.0.0.2", failed: true);
        Assert.False(gw.KeyThrottle("10.0.0.2"));
    }

    [Fact]
    public async Task An_mcp_body_over_1_mb_is_refused_while_reading()
    {
        var big = new string('x', McpHttpHost.MaxBody + 10);
        var text = "POST /mcp HTTP/1.1\r\nHost: x\r\nTransfer-Encoding: chunked\r\n\r\n" + (big.Length).ToString("x") + "\r\n" + big + "\r\n0\r\n\r\n";
        using var ms = new MemoryStream(Encoding.ASCII.GetBytes(text));
        var reader = new McpHttpHost.Reader(ms, 100 << 20);
        var head = await reader.ReadHeadAsync(CancellationToken.None);
        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadBodyAsync(head!, CancellationToken.None, McpHttpHost.MaxBody));
    }

    [Fact]
    public void Loading_a_settings_file_keeps_mcp_for_devices_as_it_is_here()
    {
        var here = new AppSettings { GatewayMcp = false, GatewayMcpControl = false, GatewayStartOnDemand = false, GatewayStartAny = false };
        SettingsTransfer.ApplyInto(here, new AppSettings { GatewayMcp = true, GatewayMcpControl = true, GatewayStartOnDemand = true, GatewayStartAny = true });
        Assert.False(here.GatewayMcp);
        Assert.False(here.GatewayMcpControl);
        Assert.False(here.GatewayStartOnDemand);
        Assert.False(here.GatewayStartAny);
    }

    [Fact]
    public async Task Another_device_reads_the_tools_and_this_pc_is_sent_to_its_own_endpoint()
    {
        // Listening on the network: CI only (see GatewayTests).
        if (Environment.GetEnvironmentVariable("CI") != "true") return;
        var lan = LocalNetworks.Read().FirstOrDefault(n => n.Address.AddressFamily == AddressFamily.InterNetwork)?.Address;
        if (lan is null) return;
        IpRange.TryParse(lan + "/32", out var just, out _);
        var tools = new FakeTools();
        var server = new McpServer(tools, "test");
        using var gw = new GatewayHost(0, _ => Task.FromResult(GatewaySnapshot.Empty))
        {
            Network = new NetworkAccess { Ranges = new[] { just! }, Key = "gm-k", RequireKey = true, Mcp = true, Local = () => Array.Empty<LocalNetwork>() },
            Mcp = (text, from, control, ct) => server.HandleTextAsync(text, McpCaller.OtherDevice(control, null), ct),
        };
        gw.Start();
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "gm-k");
        using var res = await http.PostAsync($"http://{lan}:{gw.Port}/mcp", new StringContent(List, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var names = JsonNode.Parse(await res.Content.ReadAsStringAsync())!["result"]!["tools"]!.AsArray().Select(t => (string)t!["name"]!).ToList();
        Assert.DoesNotContain("stop_server", names);
        using var local = await http.PostAsync(GatewayHost.Url(gw.Port).Replace("/v1", "") + "/mcp", new StringContent(List, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.NotFound, local.StatusCode);
    }
}
