using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using GufoManager.Core.Mcp;
using GufoManager.Core.Settings;

namespace GufoManager.Tests;

/// <summary>0.44.0: the optional MCP token that protects the control tools.</summary>
public class McpTokenTests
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

    private static string Call(string tool) =>
        $$$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{"id":"text"} } }""";

    [Fact]
    public async Task Without_the_token_control_tools_refuse_and_reading_tools_answer()
    {
        var tools = new FakeTools();
        var s = new McpServer(tools, "x");
        var stop = JsonNode.Parse((await s.HandleTextAsync(Call("stop_server"), authorized: false))!)!;
        Assert.True((bool)stop["result"]!["isError"]!);
        Assert.Contains("MCP token", (string?)stop["result"]!["content"]![0]!["text"]);
        var list = JsonNode.Parse((await s.HandleTextAsync(Call("list_servers"), authorized: false))!)!;
        Assert.False((bool)list["result"]!["isError"]!);
        Assert.Equal(new[] { "list_servers" }, tools.Calls);
        await s.HandleTextAsync(Call("stop_server"), authorized: true);
        Assert.Equal(new[] { "list_servers", "stop_server" }, tools.Calls);
    }

    private static McpHttpHost.Head H(params (string, string)[] headers) =>
        new("POST", "/mcp", headers.ToDictionary(h => h.Item1.ToLowerInvariant(), h => h.Item2));

    [Fact]
    public void Authorized_compares_the_bearer_token()
    {
        Assert.True(McpHttpHost.Authorized(H(), null));
        Assert.True(McpHttpHost.Authorized(H(("Authorization", "Bearer abc")), "abc"));
        Assert.True(McpHttpHost.Authorized(H(("Authorization", "bearer  abc ")), "abc"));
        Assert.False(McpHttpHost.Authorized(H(("Authorization", "Bearer abd")), "abc"));
        Assert.False(McpHttpHost.Authorized(H(("Authorization", "abc")), "abc"));
        Assert.False(McpHttpHost.Authorized(H(), "abc"));
    }

    [Fact]
    public async Task The_endpoint_passes_on_whether_the_token_came()
    {
        var tools = new FakeTools();
        var s = new McpServer(tools, "x");
        using var host = new McpHttpHost(0, (text, ok, ct) => s.HandleTextAsync(text, ok, ct), () => "secret");
        host.Start();
        using var http = new HttpClient();
        var url = McpHttpHost.Url(host.Port);
        var without = await (await http.PostAsync(url, new StringContent(Call("start_server"), Encoding.UTF8, "application/json"))).Content.ReadAsStringAsync();
        Assert.Contains("MCP token", without);
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(Call("start_server"), Encoding.UTF8, "application/json") };
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "secret");
        var with = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, with.StatusCode);
        Assert.Equal(new[] { "start_server" }, tools.Calls);
    }

    [Fact]
    public void Http_settings_carry_the_header_and_stdio_ones_do_not()
    {
        var http = new McpConnection(true, "http://127.0.0.1:41180/mcp", @"C:\Apps\GufoManager.exe", "tok");
        Assert.EndsWith("--header \"Authorization: Bearer tok\"", McpClientConfig.ClaudeCode(http));
        Assert.Equal("Bearer tok", (string?)JsonNode.Parse(McpClientConfig.Copilot(http))!["mcpServers"]!["gufo-manager"]!["headers"]!["Authorization"]);
        Assert.Equal("Bearer tok", (string?)JsonNode.Parse(McpClientConfig.LmStudio(http))!["mcpServers"]!["gufo-manager"]!["headers"]!["Authorization"]);
        Assert.Contains("      Authorization: 'Bearer tok'", McpClientConfig.Hermes(http));
        Assert.Contains("        Authorization: 'Bearer tok'", McpClientConfig.Continue(http));
        var stdio = http with { Http = false };
        Assert.DoesNotContain("Bearer", McpClientConfig.ClaudeCode(stdio) + McpClientConfig.Copilot(stdio) + McpClientConfig.Hermes(stdio));
        var none = http with { Token = null };
        Assert.DoesNotContain("Bearer", McpClientConfig.ClaudeCode(none) + McpClientConfig.Copilot(none) + McpClientConfig.LmStudio(none));
    }

    [Fact]
    public void The_bridge_reads_the_token_only_when_asked_for()
    {
        var path = Path.Combine(Path.GetTempPath(), "gm-token-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{"McpControl":true,"McpTokenRequired":true,"McpToken":"abc"}""");
            Assert.Equal("abc", McpBridge.TokenFrom(path));
            File.WriteAllText(path, """{"McpControl":true,"McpTokenRequired":false,"McpToken":"abc"}""");
            Assert.Null(McpBridge.TokenFrom(path));
            File.WriteAllText(path, "not json");
            Assert.Null(McpBridge.TokenFrom(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void The_token_is_in_use_only_with_control_and_never_exported()
    {
        var s = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\llm", McpControl = true, McpTokenRequired = true, McpToken = AppSettings.NewMcpToken() };
        Assert.Equal(43, s.McpToken.Length);
        Assert.Equal(s.McpToken, s.McpTokenInUse);
        Assert.DoesNotContain(s.McpToken, SettingsTransfer.Export(s));
        Assert.DoesNotContain("McpTokenInUse", System.Text.Json.JsonSerializer.Serialize(s, SettingsStore.Json));
        s.McpControl = false;
        Assert.Null(s.McpTokenInUse);
        var after = SettingsHistory.Read(System.Text.Json.JsonSerializer.Serialize(new AppSettings { McpToken = "other", McpTokenRequired = true }, SettingsStore.Json))!;
        var before = SettingsHistory.Read(System.Text.Json.JsonSerializer.Serialize(new AppSettings { McpToken = "one" }, SettingsStore.Json))!;
        var changes = string.Join("; ", SettingsHistory.Changes(before, after));
        Assert.DoesNotContain("other", changes);
        Assert.Contains("only with the token", changes);
        var target = new AppSettings { McpToken = "keep" };
        SettingsTransfer.ApplyInto(target, SettingsTransfer.Read(SettingsTransfer.Export(s)));
        Assert.Equal("keep", target.McpToken);
    }

    [Fact]
    public void A_required_token_that_is_missing_refuses_control()
    {
        var s = new AppSettings { McpControl = true, McpTokenRequired = true, McpToken = null };
        Assert.Equal("", s.McpTokenToCheck);
        Assert.False(McpHttpHost.Authorized(H(), s.McpTokenToCheck));
        Assert.False(McpHttpHost.Authorized(H(("Authorization", "Bearer ")), s.McpTokenToCheck));
        Assert.True(s.EnsureMcpToken());
        Assert.Equal(43, s.McpToken!.Length);
        Assert.False(s.EnsureMcpToken());
        Assert.Null(new AppSettings { McpControl = false, McpTokenRequired = true }.McpTokenToCheck);
    }

    [Fact]
    public async Task The_endpoint_refuses_control_when_the_token_is_missing()
    {
        var tools = new FakeTools();
        var s = new McpServer(tools, "x");
        using var host = new McpHttpHost(0, (text, ok, ct) => s.HandleTextAsync(text, ok, ct), () => "");
        host.Start();
        using var http = new HttpClient();
        var answer = await (await http.PostAsync(McpHttpHost.Url(host.Port), new StringContent(Call("start_server"), Encoding.UTF8, "application/json"))).Content.ReadAsStringAsync();
        Assert.Contains("MCP token", answer);
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public void Loading_a_file_keeps_control_as_it_is_here_and_leaves_a_token_when_one_is_required()
    {
        var here = new AppSettings { McpControl = true, McpTokenRequired = true, McpToken = null };
        var other = new AppSettings { McpControl = false, McpTokenRequired = false };
        SettingsTransfer.ApplyInto(here, other);
        Assert.True(here.McpControl);
        Assert.True(here.McpTokenRequired);
        Assert.False(string.IsNullOrEmpty(here.McpToken));
    }

    [Fact]
    public void Loading_a_file_keeps_who_may_use_the_gateway_from_other_devices_as_it_is_here()
    {
        var here = new AppSettings { GatewayNetwork = true, GatewayRequireKey = true, GatewayKey = "gm-here", GatewayOwnNetwork = false, GatewayRanges = new() { "100.64.0.0/10 NetBird" } };
        var other = new AppSettings { GatewayNetwork = false, GatewayRequireKey = false, GatewayKey = "gm-other", GatewayOwnNetwork = true, GatewayRanges = new() { "10.0.0.0/8" } };
        SettingsTransfer.ApplyInto(here, other);
        Assert.Equal((true, true, "gm-here", false), (here.GatewayNetwork, here.GatewayRequireKey, here.GatewayKey, here.GatewayOwnNetwork));
        Assert.Equal(new[] { "100.64.0.0/10 NetBird" }, here.GatewayRanges);
        // And an exported file never carries the key.
        Assert.DoesNotContain("gm-here", SettingsTransfer.Export(here));
    }
}
