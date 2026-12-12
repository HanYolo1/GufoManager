using System.Text.Json.Nodes;
using GufoManager.Core.Mcp;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

public class AgentAppsTests
{
    private const string Url = "http://127.0.0.1:8080/v1";
    private const string Model = "qwen4-35b-a3b-q4";

    [Theory]
    [InlineData(131072, 32768)]
    [InlineData(65536, 16384)]
    [InlineData(8192, 2048)]
    [InlineData(2048, 1024)]
    [InlineData(512, 512)]
    public void Reply_limit_is_a_quarter_of_the_context_within_bounds(int context, int reply) =>
        Assert.Equal(reply, AgentApps.ReplyLimit(context));

    [Fact]
    public void Copilot_gets_a_byok_provider_with_the_real_window()
    {
        var j = JsonNode.Parse(AgentApps.Copilot(Url, Model, 131072))!;
        var p = j["providers"]![0]!;
        Assert.Equal("gufo", (string?)p["name"]);
        Assert.Equal("completions", (string?)p["wireApi"]);
        Assert.Equal(Url, (string?)p["baseUrl"]);
        var m = j["models"]![0]!;
        Assert.Equal(Model, (string?)m["id"]);
        Assert.Equal("gufo", (string?)m["provider"]);
        Assert.Equal(131072, (int)m["maxContextWindowTokens"]!);
        Assert.Equal(32768, (int)m["maxOutputTokens"]!);
        Assert.True((int)m["maxOutputTokens"]! < (int)m["maxContextWindowTokens"]!);
    }

    [Fact]
    public void OpenCode_uses_the_v2_providers_schema_with_limits()
    {
        var j = JsonNode.Parse(AgentApps.OpenCode(Url, Model, 65536))!;
        Assert.Null(j["provider"]);   // 1.x's key
        var p = j["providers"]!["gufo"]!;
        Assert.Equal(Url, (string?)p["settings"]!["baseURL"]);
        Assert.Equal(65536, (int)p["models"]![Model]!["limit"]!["context"]!);
        Assert.Equal(16384, (int)p["models"]![Model]!["limit"]!["output"]!);
    }

    [Fact]
    public void Cline_gets_a_model_entry_with_its_window()
    {
        var j = JsonNode.Parse(AgentApps.Cline(Url, Model, 131072))!;
        Assert.Equal(1, (int)j["version"]!);
        var p = j["providers"]!["gufo"]!;
        Assert.Equal("openai-chat", (string?)p["provider"]!["protocol"]);
        var m = p["models"]![Model]!;
        Assert.Equal(131072, (int)m["contextWindow"]!);
        Assert.Equal(32768, (int)m["maxTokens"]!);
    }

    [Fact]
    public void OpenClaw_sends_reasoning_back()
    {
        var j = JsonNode.Parse(AgentApps.OpenClaw(Url, Model, 131072))!;
        var p = j["models"]!["providers"]!["gufo"]!;
        Assert.Equal("openai-completions", (string?)p["api"]);
        var m = p["models"]![0]!;
        Assert.True((bool)m["compat"]!["requiresReasoningContentOnAssistantMessages"]!);
        Assert.False((bool)m["compat"]!["supportsDeveloperRole"]!);
        Assert.Equal(131072, (int)m["contextWindow"]!);
    }

    [Fact]
    public void LmStudio_mcp_json_names_the_url_or_the_program()
    {
        var http = JsonNode.Parse(McpClientConfig.LmStudio(new McpConnection(true, "http://127.0.0.1:41180/mcp", @"C:\GM\GufoManager.exe")))!;
        Assert.Equal("http://127.0.0.1:41180/mcp", (string?)http["mcpServers"]!["gufo-manager"]!["url"]);
        var stdio = JsonNode.Parse(McpClientConfig.LmStudio(new McpConnection(false, "", @"C:\GM\GufoManager.exe")))!;
        Assert.Equal(@"C:\GM\GufoManager.exe", (string?)stdio["mcpServers"]!["gufo-manager"]!["command"]);
        Assert.Equal("--mcp", (string?)stdio["mcpServers"]!["gufo-manager"]!["args"]![0]);
    }
}
