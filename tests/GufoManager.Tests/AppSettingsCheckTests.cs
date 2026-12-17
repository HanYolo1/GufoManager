using GufoManager.Core.Util;

namespace GufoManager.Tests;

public class AppSettingsCheckTests
{
    private static readonly AppConfigFile File = new("OpenCode", @"C:\u\.config\opencode\opencode.json");
    private static readonly CheckServer Text = new("Text model", 8080, "qwen4-35b-a3b-q4", true, 131072);
    private static readonly CheckServer[] Servers = { Text, new("Embeddings", 8083, "embeddinggemma-2", false, null) };

    [Fact]
    public void A_matching_entry_is_fine()
    {
        var f = AppSettingsCheck.Check(File, AgentApps.OpenCode("http://127.0.0.1:8080/v1", "qwen4-35b-a3b-q4", 131072), Servers, 41180);
        var one = Assert.Single(f);
        Assert.False(one.Problem);
        Assert.Contains("Text model (port 8080, qwen4-35b-a3b-q4)", one.Text);
    }

    [Fact]
    public void Another_model_name_is_a_problem()
    {
        var f = AppSettingsCheck.Check(File, AgentApps.OpenCode("http://127.0.0.1:8080/v1", "qwen4-35b-a3b-q8", 131072), Servers, 41180);
        Assert.Contains(f, x => x.Problem && x.Text.Contains("doesn't name the model it serves, qwen4-35b-a3b-q4"));
    }

    [Fact]
    public void A_stopped_server_whose_served_name_is_not_known_is_not_a_problem()
    {
        // 0.59.2: stopped, the server's install id isn't the name apps send ("Qwen4-35B-A3B"), so it isn't compared.
        var servers = new[] { Text with { Running = false, Model = "qwen4-35b-a3b-q8", NameKnown = false } };
        var f = AppSettingsCheck.Check(File, AgentApps.OpenCode("http://127.0.0.1:8080/v1", "Qwen4-35B-A3B", 131072), servers, 41180);
        var one = Assert.Single(f);
        Assert.False(one.Problem);
        Assert.Contains("stopped now", one.Text);
    }

    [Fact]
    public void A_stopped_server_is_compared_by_the_name_it_answered_to_last()
    {
        var servers = new[] { Text with { Running = false, Model = "Qwen4-35B-A3B" } };
        var ok = AppSettingsCheck.Check(File, AgentApps.OpenCode("http://127.0.0.1:8080/v1", "Qwen4-35B-A3B", 131072), servers, 41180);
        Assert.DoesNotContain(ok, x => x.Problem);
        var other = AppSettingsCheck.Check(File, AgentApps.OpenCode("http://127.0.0.1:8080/v1", "Something-Else", 131072), servers, 41180);
        Assert.Contains(other, x => x.Problem);
    }

    [Fact]
    public void The_served_name_is_remembered_only_for_the_model_it_ran()
    {
        var p = new GufoManager.Core.Servers.ServerProfile { Model = "qwen4-35b-a3b-q8", LastServedModel = "Qwen4-35B-A3B", LastServedFor = "qwen4-35b-a3b-q8" };
        Assert.Equal("Qwen4-35B-A3B", p.KnownServedName);
        p.Model = "qwen3.8-27b-q8";
        Assert.Null(p.KnownServedName);
    }

    [Fact]
    public void A_larger_context_than_the_server_runs_is_a_problem()
    {
        var servers = new[] { Text with { Context = 65536 } };
        var f = AppSettingsCheck.Check(File, AgentApps.OpenCode("http://127.0.0.1:8080/v1", "qwen4-35b-a3b-q4", 131072), servers, 41180);
        Assert.Contains(f, x => x.Problem && x.Text.Contains("131,072") && x.Text.Contains("65,536"));
        Assert.DoesNotContain(AppSettingsCheck.Check(File, AgentApps.OpenCode("http://127.0.0.1:8080/v1", "qwen4-35b-a3b-q4", 32768), servers, 41180), x => x.Problem);
    }

    [Fact]
    public void A_gufo_entry_on_a_port_with_no_server_is_a_problem_but_other_local_servers_are_not()
    {
        var gone = AppSettingsCheck.Check(File, AgentApps.OpenCode("http://127.0.0.1:8090/v1", "qwen4-35b-a3b-q4", 8192), Servers, 41180);
        Assert.Contains(gone, x => x.Problem && x.Text.Contains("port 8090"));
        var ollama = """{ "providers": { "ollama": { "settings": { "baseURL": "http://localhost:11434/v1" } } } }""";
        Assert.Empty(AppSettingsCheck.Check(File, ollama, Servers, 41180));
    }

    [Fact]
    public void Mcp_entry_on_the_old_port_is_a_problem_and_other_mcp_servers_are_left_alone()
    {
        var copilot = new AppConfigFile("GitHub Copilot (tools)", "mcp-config.json");
        var text = """{ "mcpServers": { "gufo-manager": { "type": "http", "url": "http://127.0.0.1:41180/mcp" }, "other": { "url": "http://127.0.0.1:9000/mcp" } } }""";
        Assert.False(Assert.Single(AppSettingsCheck.Check(copilot, text, Servers, 41180)).Problem);
        var moved = Assert.Single(AppSettingsCheck.Check(copilot, text, Servers, 41190));
        Assert.True(moved.Problem);
        Assert.Contains("port 41180", moved.Text);
        Assert.Contains("port 41190", moved.Text);
    }

    [Fact]
    public void Vs_code_custom_endpoint_entries_are_read()
    {
        var vscode = new AppConfigFile("VS Code", "chatLanguageModels.json");
        var text = """[ { "name": "Gufo", "vendor": "customoai", "models": [ { "id": "qwen4-35b-a3b-q4", "url": "http://127.0.0.1:8080/v1/chat/completions", "maxInputTokens": 262144, "maxOutputTokens": 8192 } ] } ]""";
        var f = AppSettingsCheck.Check(vscode, text, Servers, 41180);
        Assert.Contains(f, x => x.Problem && x.Text.Contains("262,144"));
    }

    [Fact]
    public void Missing_files_are_skipped()
    {
        Assert.Empty(AppSettingsCheck.CheckAll(new[] { new AppConfigFile("Cline", @"Z:\nowhere\models.json") }, Servers, 41180));
    }

    [Fact]
    public void Hermes_yaml_mcp_entry_is_matched()
    {
        var hermes = new AppConfigFile("Hermes", "config.yaml");
        var text = "mcp_servers:\r\n  other:\r\n    url: 'http://127.0.0.1:9000/mcp'\r\n  gufo-manager:\r\n    url: 'http://127.0.0.1:41180/mcp'\r\n";
        Assert.False(Assert.Single(AppSettingsCheck.Check(hermes, text, Servers, 41180)).Problem);
        var after = "mcp_servers:\r\n  gufo-manager:\r\n    url: 'http://127.0.0.1:41180/mcp'\r\n  other:\r\n    url: 'http://127.0.0.1:9000/mcp'\r\n";
        Assert.False(Assert.Single(AppSettingsCheck.Check(hermes, after, Servers, 41180)).Problem);
    }
}
