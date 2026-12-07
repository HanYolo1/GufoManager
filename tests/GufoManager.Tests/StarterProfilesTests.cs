using GufoManager.Core.Servers;

namespace GufoManager.Tests;

public class StarterProfilesTests
{
    private static Starter Get(string name, bool bigFits = true) => StarterProfiles.All(bigFits).Single(s => s.Name == name);

    private static StarterPlan Plan(Starter s, List<ServerProfile> servers, string[] installed, long? free = 500L << 30,
                                    IEnumerable<TaskProfile>? profiles = null, Func<string, long?>? size = null) =>
        StarterProfiles.Plan(s, servers, installed.ToHashSet(), size ?? (_ => 20L << 30), servers.Select(p => p.Port), null, free,
                             profiles ?? Array.Empty<TaskProfile>());

    [Fact]
    public void FiveStartersWithTheChosenModels()
    {
        Assert.Equal(new[] { "Chat", "Coding", "Voice", "Search/RAG", "Art" }, StarterProfiles.All().Select(s => s.Name));
        Assert.Equal(new[] { "qwen4-35b-a3b-q4", "qwen3-asr", "qwen3-tts" }, Get("Voice").Parts.Select(p => p.Model));
        Assert.Equal(new[] { "qwen4-35b-a3b-q4", "embeddinggemma-2", "qwen3-reranker-0.6b" }, Get("Search/RAG").Parts.Select(p => p.Model));
        Assert.Equal("qwen-image-2.1-turbo", Assert.Single(Get("Art").Parts).Model);
        Assert.True(Get("Coding").Parts[0].Context > Get("Chat").Parts[0].Context);
    }

    [Fact]
    public void FallsBackToTheSmallerTextModelWhenQwen4DoesNotFit() =>
        Assert.Equal("qwen27-q4", Get("Chat", bigFits: false).Parts[0].Model);

    [Fact]
    public void ReusesAMatchingServerAndAddsTheRestOnFreePorts()
    {
        var text = new ServerProfile { Id = "text", Kind = ServerKind.Llm, Model = "qwen4-35b-a3b-q4", Context = StarterProfiles.ChatContext, Port = 8080 };
        var plan = Plan(Get("Voice"), new() { text }, new[] { "qwen4-35b-a3b-q4" });
        Assert.Same(text, Assert.Single(plan.Reused));
        Assert.Equal(new[] { 8081, 8082 }, plan.Added.Select(p => p.Port));
        Assert.Equal(new[] { "text" }.Concat(plan.Added.Select(p => p.Id)), plan.Profile.Servers);
        Assert.Equal(new[] { "qwen3-asr", "qwen3-tts" }, plan.Downloads);
        Assert.Equal(40L << 30, plan.DownloadBytes);
    }

    [Fact]
    public void AnotherContextMeansAnotherTextServer()
    {
        var text = new ServerProfile { Id = "text", Kind = ServerKind.Llm, Model = "qwen4-35b-a3b-q4", Context = StarterProfiles.ChatContext, Port = 8080 };
        var plan = Plan(Get("Coding"), new() { text }, new[] { "qwen4-35b-a3b-q4" });
        Assert.Empty(plan.Reused);
        var added = Assert.Single(plan.Added);
        Assert.Equal(StarterProfiles.CodingContext, added.Context);
        Assert.NotEqual(8080, added.Port);
        Assert.Empty(plan.Downloads);
    }

    [Fact]
    public void WarnsWhenTheDownloadsDoNotFitOnDisk()
    {
        var plan = Plan(Get("Art"), new(), Array.Empty<string>(), free: 10L << 30);
        Assert.True(plan.DiskShort);
        Assert.Contains("more than the free space", StarterProfiles.Preview(plan));
    }

    [Fact]
    public void UnknownSizesAreSaidAndNeverCountAsShort()
    {
        var plan = Plan(Get("Art"), new(), Array.Empty<string>(), free: 1, size: _ => null);
        Assert.False(plan.DiskShort);
        Assert.Contains("doesn't say how large", StarterProfiles.Preview(plan));
    }

    [Fact]
    public void ANameInUseGetsANumber()
    {
        var plan = Plan(Get("Chat"), new(), Array.Empty<string>(), profiles: new[] { new TaskProfile { Id = "chat", Name = "Chat" } });
        Assert.Equal("Chat 2", plan.Profile.Name);
        Assert.Contains("Gufo Manager's suggestion", StarterProfiles.Preview(plan));
    }
}
