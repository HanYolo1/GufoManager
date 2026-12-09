using GufoManager.Core.Gufo;

namespace GufoManager.Tests;

/// <summary>0.31.0: what a new Gufo changed, from the recorded 0.40.0 and 0.41.0 outputs and the made-up later Gufo.</summary>
public class GufoChangesTests
{
    private static GufoSurface Surface(string version)
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Fixtures", "gufo-" + version);
        var help = Directory.EnumerateFiles(dir, "serve-*-help.txt")
            .ToDictionary(f => Path.GetFileName(f)["serve-".Length..^"-help.txt".Length], File.ReadAllText);
        return GufoSurface.From(version, ModelCatalog.Parse(File.ReadAllText(Path.Combine(dir, "model-list.json"))), help);
    }

    [Fact]
    public void From040To041()
    {
        var c = GufoChanges.Between(Surface("0.40.0"), Surface("0.41.0"));
        var text = string.Join("\n", c.Lines()) + "\n" + c.Summary;
        Assert.Contains("qwen4-35b-a3b-q8", c.NewModels);
        Assert.Empty(c.GoneOptionsYouUse);
        Assert.False(c.IsEmpty);
        Assert.DoesNotContain("New model types", text, StringComparison.Ordinal);   // deepseek41flash is known
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "gufo-changes-040-041.txt"), text);
    }

    [Fact]
    public void TheSameGufoChangesNothing()
    {
        var c = GufoChanges.Between(Surface("0.41.0"), Surface("0.41.0"));
        Assert.True(c.IsEmpty);
        Assert.Empty(c.Lines());
    }

    [Fact]
    public void ALaterGufosNewDraftMethodTypeAndAnOptionYouUseAreReported()
    {
        var before = Surface("0.41.0");
        var after = Surface("future");
        var used = new Dictionary<string, IReadOnlyCollection<string>> { ["llm"] = new[] { "--sessions", "--stall-timeout-ms" } };
        var c = GufoChanges.Between(before, after, used);
        Assert.Equal(new[] { "eagle3" }, c.NewDraftMethods);
        Assert.Contains("qwen5_moe", c.NewTypes);
        Assert.Contains("qwen5-moe-q4", c.NewModels);
        Assert.Contains(("llm", "--eagle-model"), c.NewOptions);
        // The made-up help leaves out --stall-timeout-ms, which this text server passes: reported first.
        Assert.Contains(("llm", "--stall-timeout-ms"), c.GoneOptionsYouUse);
        Assert.StartsWith("Your Text (LLM) server passes --stall-timeout-ms", c.Lines()[0], StringComparison.Ordinal);
        Assert.Contains("new draft method: eagle3", c.Summary, StringComparison.Ordinal);
        // Kinds the made-up Gufo has no help for aren't counted as changed.
        Assert.DoesNotContain(c.GoneOptions, x => x.Kind == "asr");
    }

    [Fact]
    public void ASurfaceSurvivesSavingAndLoading()
    {
        var path = Path.Combine(Path.GetTempPath(), "gm-surface-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Surface("0.41.0").Save(path);
            var back = GufoSurface.Load(path)!;
            Assert.Equal("0.41.0", back.Version);
            Assert.True(GufoChanges.Between(Surface("0.41.0"), back).IsEmpty);
        }
        finally { File.Delete(path); }
    }
}
