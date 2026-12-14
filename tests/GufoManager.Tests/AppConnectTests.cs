using System.Text.Json.Nodes;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>0.55.0: one-click Connect changes only Gufo's own entry.</summary>
public sealed class AppConnectTests
{
    private static ConnectApp App(string id) => AppConnect.Apps(@"C:\home", @"C:\home\.copilot").Single(a => a.Id == id);

    [Fact]
    public void OpenCode_keeps_other_providers_and_settings_and_replaces_only_gufo()
    {
        var existing = """{ "theme": "dark", "providers": { "other": { "name": "X" }, "gufo": { "name": "old" } } }""";
        var plan = AppConnect.Plan(App("opencode"), existing, AgentApps.OpenCode("http://127.0.0.1:8080/v1", "qwen4", 65536));
        Assert.True(plan.Replaces);
        var after = JsonNode.Parse(plan.After)!;
        Assert.Equal("dark", after["theme"]!.ToString());
        Assert.Equal("X", after["providers"]!["other"]!["name"]!.ToString());
        Assert.Equal("Gufo", after["providers"]!["gufo"]!["name"]!.ToString());
        Assert.Contains("qwen4", plan.Entry);
    }

    [Fact]
    public void Copilot_replaces_its_gufo_provider_and_models_and_keeps_the_rest()
    {
        var existing = """{"providers":[{"name":"azure"},{"name":"gufo","baseUrl":"http://127.0.0.1:1/v1"}],"models":[{"id":"gpt","provider":"azure"},{"id":"old","provider":"gufo"}]}""";
        var plan = AppConnect.Plan(App("copilot"), existing, AgentApps.Copilot("http://127.0.0.1:8080/v1", "qwen4", 65536));
        var after = JsonNode.Parse(plan.After)!;
        Assert.Equal(new[] { "azure", "gufo" }, after["providers"]!.AsArray().Select(p => p!["name"]!.ToString()));
        Assert.Equal(new[] { "gpt", "qwen4" }, after["models"]!.AsArray().Select(p => p!["id"]!.ToString()));
    }

    [Fact]
    public void A_new_file_is_created_and_a_right_file_is_left_alone()
    {
        var snippet = AgentApps.Cline("http://127.0.0.1:8080/v1", "qwen4", 65536);
        var plan = AppConnect.Plan(App("cline"), null, snippet);
        Assert.True(plan.Creates);
        var again = AppConnect.Plan(App("cline"), plan.After, snippet);
        Assert.True(again.NoChange);
    }

    [Fact]
    public void Files_with_comments_or_odd_shapes_are_refused()
    {
        var snippet = AgentApps.OpenClaw("http://127.0.0.1:8080/v1", "qwen4", 65536);
        Assert.Contains("comments", Assert.Throws<InvalidDataException>(() => AppConnect.Plan(App("openclaw"), "{ // mine\n \"a\": 1 }", snippet)).Message);
        Assert.Throws<InvalidDataException>(() => AppConnect.Plan(App("openclaw"), """{ "models": [1, 2] }""", snippet));
        Assert.Throws<InvalidDataException>(() => AppConnect.Plan(App("openclaw"), "[]", snippet));
    }

    [Fact]
    public void A_key_written_twice_is_refused_and_the_old_entry_is_shown()
    {
        var snippet = AgentApps.OpenCode("http://127.0.0.1:8080/v1", "qwen4", 65536);
        Assert.Contains("twice", Assert.Throws<InvalidDataException>(() => AppConnect.Plan(App("opencode"), """{ "a": 1, "a": 2 }""", snippet)).Message);
        var plan = AppConnect.Plan(App("opencode"), """{ "providers": { "gufo": { "name": "mine", "extra": true } } }""", snippet);
        Assert.Contains("extra", plan.OldEntry);
        Assert.Equal("", AppConnect.Plan(App("copilot"), """{ "x": 1 }""", AgentApps.Copilot("http://127.0.0.1:8080/v1", "qwen4", 65536)).OldEntry);
    }

    [Fact]
    public void An_unknown_context_is_never_compared_or_called_zero()
    {
        var servers = new[] { new CheckServer("Text", 8080, "qwen4", true, 0) };
        var file = new AppConfigFile("OpenCode", "opencode.json");
        var found = AppSettingsCheck.Check(file, AgentApps.OpenCode("http://127.0.0.1:8080/v1", "qwen4", 65536), servers, 9000);
        Assert.DoesNotContain(found, f => f.Problem);
        Assert.DoesNotContain(found, f => f.Text.Contains("runs with 0", StringComparison.Ordinal));
    }
}
