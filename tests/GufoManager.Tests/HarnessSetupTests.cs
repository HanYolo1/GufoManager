using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>0.12.0: role-to-model settings for Hermes and Continue.</summary>
public class HarnessSetupTests
{
    private static DirectoryServer S(string? id, string kind, int port, string model) =>
        new(id, id ?? "elsewhere", kind, kind, port, ServerDirectory.BaseUrl(port), model, true, id is null);

    private static readonly DirectoryServer[] All =
    {
        S("text-2", "llm", 8090, "qwen27-q4"),
        S("text", "llm", 8080, "qwen4-35b-a3b"),
        S("asr", "asr", 8081, "qwen3-asr"),
        S("embedding", "embedding", 8083, "embeddinggemma-2"),
        S("rerank", "rerank", 8084, "qwen3-reranker-0.6b"),
    };

    [Fact]
    public void Roles_pick_the_main_text_server_by_id_then_the_others_by_kind()
    {
        var r = HarnessRoles.Pick(All, "text");
        Assert.Equal(("qwen4-35b-a3b", "qwen27-q4"), (r.Main!.Model, r.Second!.Model));
        Assert.Equal(("embeddinggemma-2", "qwen3-reranker-0.6b", "qwen3-asr"), (r.Embed!.Model, r.Rerank!.Model, r.Asr!.Model));
    }

    [Fact]
    public void Without_the_main_server_the_first_text_server_leads()
    {
        var r = HarnessRoles.Pick(All.Where(s => s.Id != "text"), "text");
        Assert.Equal("qwen27-q4", r.Main!.Model);
        Assert.Null(r.Second);
        Assert.True(HarnessRoles.Pick(Array.Empty<DirectoryServer>(), "text").IsEmpty);
    }

    [Fact]
    public void Hermes_puts_side_tasks_on_the_second_model_and_keeps_subagents_on_the_main_one()
    {
        var y = HarnessSetup.Hermes(HarnessRoles.Pick(All, "text"), "servers running now");
        Assert.Contains("  provider: custom\r\n  base_url: \"http://127.0.0.1:8080/v1\"\r\n  default: \"qwen4-35b-a3b\"", y);
        foreach (var task in HarnessSetup.HermesSideTasks)
            Assert.Contains($"  {task}:\r\n    base_url: \"http://127.0.0.1:8090/v1\"\r\n    api_key: \"none\"\r\n    model: \"qwen27-q4\"", y);
        Assert.DoesNotContain("\ndelegation:", y);
        Assert.Contains("#   STT_OPENAI_BASE_URL=http://127.0.0.1:8081/v1", y);
        Assert.Contains("Hermes has no setting for them", y);
    }

    [Fact]
    public void Hermes_with_one_text_server_has_no_side_task_block()
    {
        var y = HarnessSetup.Hermes(HarnessRoles.Pick(All.Where(s => s.Id is "text"), "text"), "x");
        Assert.DoesNotContain("auxiliary:", y);
        Assert.DoesNotContain("stt:", y);
    }

    [Fact]
    public void Continue_gets_a_model_per_role_with_the_reranker_in_cohere_format()
    {
        var y = HarnessSetup.Continue(HarnessRoles.Pick(All, "text"), "servers running now");
        Assert.Contains("    provider: openai\r\n    model: \"embeddinggemma-2\"\r\n    apiBase: \"http://127.0.0.1:8083/v1/\"", y);
        Assert.Contains("    roles:\r\n      - embed", y);
        Assert.Contains("    provider: cohere\r\n    model: \"qwen3-reranker-0.6b\"\r\n    apiBase: \"http://127.0.0.1:8084/v2/\"", y);
        Assert.Contains("      - rerank", y);
        Assert.Equal(2, y.Split("      - chat").Length - 1);   // main and second text models
        Assert.DoesNotContain("qwen3-asr", y);                 // Continue has no speech role
    }

    [Fact]
    public void Model_names_with_quotes_stay_valid_yaml_strings() =>
        Assert.Contains("default: \"my \\\"odd\\\" model\"",
            HarnessSetup.Hermes(HarnessRoles.Pick(new[] { S("text", "llm", 8080, "my \"odd\" model") }, "text"), "x"));
}
