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
            return Task.FromResult(new McpToolResult("{\"ok\":true}"));
        }
    }

    private static string Call(string tool) => "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\",\"arguments\":{\"id\":\"llm\"}}}";
    private const string List = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""";

    [Fact]
    public async Task Read_only_lists_and_runs_only_the_reading_tools()
    {
        var tools = new FakeTools();
        var server = new McpServer(tools, "test");
        var names = JsonNode.Parse((await server.HandleTextAsync(List, false, true))!)!["result"]!["tools"]!.AsArray().Select(t => (string)t!["name"]!).ToList();
        Assert.Equal(McpServer.Tools.Where(t => !t.Control).Select(t => t.Name), names);
        Assert.DoesNotContain("start_server", names);
        foreach (var control in McpServer.Tools.Where(t => t.Control).Select(t => t.Name))
        {
            var answer = JsonNode.Parse((await server.HandleTextAsync(Call(control), true, true))!)!["result"]!;
            Assert.True((bool)answer["isError"]!);
            Assert.Contains("Not from other devices", (string)answer["content"]![0]!["text"]!);
        }
        Assert.Empty(tools.Calls);   // even with the token, nothing was started or stopped
        var read = JsonNode.Parse((await server.HandleTextAsync(Call("list_servers"), false, true))!)!["result"]!;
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
        Assert.Equal("stop_server llm-3", McpServer.ControlCall(Call("stop_server").Replace("\"llm\"", "\"llm-3\"")));
        Assert.Null(McpServer.ControlCall(Call("list_servers")));
        Assert.Null(McpServer.ControlCall("nonsense"));
    }

    [Fact]
    public void Loading_a_settings_file_keeps_mcp_for_devices_as_it_is_here()
    {
        var here = new AppSettings { GatewayMcp = false, GatewayMcpControl = false };
        SettingsTransfer.ApplyInto(here, new AppSettings { GatewayMcp = true, GatewayMcpControl = true });
        Assert.False(here.GatewayMcp);
        Assert.False(here.GatewayMcpControl);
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
            Mcp = (text, from, control, ct) => server.HandleTextAsync(text, control, !control, ct),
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
