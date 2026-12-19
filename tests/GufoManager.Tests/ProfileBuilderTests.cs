using GufoManager.Core.Servers;
using Xunit;

namespace GufoManager.Tests;

/// <summary>0.62.0: profiles from the servers and models you have.</summary>
public class ProfileBuilderTests
{
    private static readonly ModelOption Q8 = new(ServerKind.Llm, "qwen4-35b-a3b-q8", "Qwen4 35B-A3B Q8", Bytes: 37L << 30);
    private static readonly ModelOption Small = new(ServerKind.Llm, "qwen27-q4", "Qwen 27B Q4", Bytes: 16L << 30);
    private static readonly ModelOption Mine = new(ServerKind.Llm, @"C:\llm\fine-tune.gguf", "My fine-tune", OwnModel: "fine-tune", Engine: "llama", Bytes: 20L << 30);
    private static readonly ModelOption Embed = new(ServerKind.Embedding, "embeddinggemma-2", "EmbeddingGemma 2");

    [Fact]
    public void A_family_is_the_model_without_its_file_size()
    {
        Assert.Equal("qwen4-35b-a3b", ProfileBuilder.Family("qwen4-35b-a3b-q8"));
        Assert.Equal("qwen4-35b-a3b", ProfileBuilder.Family("Qwen4-35B-A3B-Q4"));
        Assert.Equal("embeddinggemma-2", ProfileBuilder.Family("embeddinggemma-2"));
        Assert.Equal("qwen3-tts", ProfileBuilder.Family("qwen3-tts"));
    }

    [Fact]
    public void A_starter_uses_the_models_you_have_and_downloads_only_what_you_have_none_of()
    {
        var options = new[] { Small, Q8, Mine, Embed };
        var rag = StarterProfiles.All().Single(s => s.Name == "Search/RAG");
        var (servers, notes) = ProfileBuilder.FromStarter(rag, options, id => id == "qwen3-reranker-0.6b" ? 1L << 30 : null);
        Assert.Equal("qwen4-35b-a3b-q8", servers[0].Model.Model);   // the same model in the file you have
        Assert.True(servers[0].Model.Installed);
        Assert.Equal("embeddinggemma-2", servers[1].Model.Model);
        Assert.False(servers[2].Model.Installed);                    // no reranker of yours: suggested, to download
        Assert.Contains("download, 1.0 GB", servers[2].Model.Label);
        Assert.Contains(notes, n => n.Contains("Qwen4 35B-A3B Q8") && n.Contains("qwen4-35b-a3b-q4"));
        Assert.Single(notes);
    }

    [Fact]
    public void Without_that_model_text_takes_the_largest_of_yours_that_fits()
    {
        var part = new StarterPart(ServerKind.Llm, "qwen4-35b-a3b-q4", 32768);
        Assert.Equal(Mine, ProfileBuilder.Pick(part, new[] { Small, Mine }));
        Assert.Equal(Small, ProfileBuilder.Pick(part, new[] { Small, Mine }, o => o.Bytes < (18L << 30)));
        Assert.Null(ProfileBuilder.Pick(part, new[] { Embed }));
        // A suggestion that isn't installed is never picked as yours.
        Assert.Null(ProfileBuilder.Pick(part, new[] { ProfileBuilder.Suggested(ServerKind.Llm, "qwen4-35b-a3b-q4", null) }));
    }

    [Fact]
    public void Building_reuses_matching_servers_adds_the_rest_stopped_and_lists_downloads()
    {
        var have = new ServerProfile { Id = "llm", Name = "Text", Kind = ServerKind.Llm, Model = "qwen4-35b-a3b-q8", Context = 32768, Port = 8080 };
        var tts = new ServerProfile { Id = "tts", Name = "Speech", Kind = ServerKind.Tts, Model = "qwen3-tts", Port = 8085 };
        var add = new[]
        {
            new NewServer(ServerKind.Llm, Q8, 32768),                          // same as "llm": reused
            new NewServer(ServerKind.Llm, Q8, 131072),                         // another context: a new server
            new NewServer(ServerKind.Llm, Mine),                               // your own model on another engine
            new NewServer(ServerKind.Rerank, ProfileBuilder.Suggested(ServerKind.Rerank, "qwen3-reranker-0.6b", null)),
        };
        var plan = ProfileBuilder.Build("Coding", new[] { tts }, add, new[] { have, tts }, new[] { 8080, 8085 }, null, Array.Empty<TaskProfile>());
        Assert.Equal(new[] { "llm" }, plan.Reused.Select(s => s.Id));
        Assert.Equal(3, plan.Added.Count);
        Assert.Equal("Coding text", plan.Added[0].Name);
        Assert.Equal(131072, plan.Added[0].Context);
        Assert.Equal(("My fine-tune", "fine-tune", "llama", ProfileBuilder.EngineContext),
            (plan.Added[1].Name, plan.Added[1].OwnModel, plan.Added[1].Engine, plan.Added[1].Context));
        Assert.Equal(plan.Added.Select(s => s.Port).Distinct().Count(), plan.Added.Count);
        Assert.DoesNotContain(plan.Added, s => s.Port is 8080 or 8085);
        Assert.Equal(new[] { "qwen3-reranker-0.6b" }, plan.Downloads);
        Assert.Equal(new[] { "tts", "llm" }.Concat(plan.Added.Select(s => s.Id)), plan.Profile.Servers);
        Assert.Equal(("coding", "Coding"), (plan.Profile.Id, plan.Profile.Name));
    }
}
