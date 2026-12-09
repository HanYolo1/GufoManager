using GufoManager.Core.Gufo;
using GufoManager.Core.Models;

namespace GufoManager.Tests;

/// <summary>
/// 0.29.0: newer pinned files for installed models, and Gufo's own builds of experimental models. Uses Gufo 0.41.0's
/// real catalog, where qwen4-35b-a3b-q4 is "update available" (new revision, plus a DFlash2 draft model) and
/// qwen4-35b-a3b-q8 (UD-Q8_K_XL) is new.
/// </summary>
public class ModelUpdatesTests
{
    private const long Gpu = 118513L * 1024 * 1024;   // the Radeon 8060S's 115.7 GB, as Gufo reports it
    private const string OldRev = "85a51187d937d87d799be9a10fa30732ee31432c";

    private static ModelCatalog Catalog() =>
        ModelCatalog.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "gufo-0.41.0", "model-list.json")))!;

    /// <summary>installed.json as Gufo 0.40.0 left it: the Q4's weights, MTP file and mmproj at the old revision.</summary>
    private static InstalledManifest Manifest() => new()
    {
        Models =
        {
            new InstalledModel
            {
                Id = "qwen4-35b-a3b-q4",
                Components = new[] { "weights", "mtp", "mmproj" }
                    .Select(r => new InstalledComponent { Role = r, Repo = "unsloth/Qwen4-35B-A3B-GGUF", Revision = OldRev }).ToList(),
            },
        },
    };

    [Fact]
    public void FindsTheQ4sNewerFilesAndWhatTheyAdd()
    {
        var u = Assert.Single(ModelUpdates.Find(Catalog(), Manifest(), Gpu));
        Assert.Equal("qwen4-35b-a3b-q4", u.Id);
        Assert.Equal(new[] { "weights", "mtp", "mmproj" }, u.Changed);
        Assert.Equal(new[] { "dflash2" }, u.Added);
        Assert.Equal("newer weights, separate MTP file and image input (mmproj); adds DFlash2 draft model", u.What);
        // Every changed part plus the new drafter: 36.2 + 2.0 + 0.9 + 0.24 GB.
        Assert.Equal(36239364384L + 2006805984 + 902822144 + 240356608, u.DownloadBytes);
        Assert.Contains("up to", u.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void GufosOwnStatusIsEnoughWithoutInstalledJson()
    {
        var u = Assert.Single(ModelUpdates.Find(Catalog(), null, Gpu));
        Assert.Equal("qwen4-35b-a3b-q4", u.Id);
        Assert.Empty(u.Changed);
        Assert.Equal("adds DFlash2 draft model", u.What);
    }

    [Fact]
    public void AModelTooBigForTheGpuIsLeftOut()
    {
        Assert.Empty(ModelUpdates.Find(Catalog(), Manifest(), 16L * 1024 * 1024 * 1024));
        Assert.Single(ModelUpdates.Find(Catalog(), Manifest(), 0));   // GPU size unknown: counted
    }

    [Fact]
    public void TheKeyChangesOnlyWithWhatGufoPins()
    {
        var a = Assert.Single(ModelUpdates.Find(Catalog(), Manifest(), Gpu)).Key;
        Assert.Equal(a, Assert.Single(ModelUpdates.Find(Catalog(), null, Gpu)).Key);
        var cat = Catalog();
        cat.Find("qwen4-35b-a3b-q4")!.Components[0].Source = "unsloth/Qwen4-35B-A3B-GGUF@" + new string('e', 40);
        Assert.NotEqual(a, Assert.Single(ModelUpdates.Find(cat, Manifest(), Gpu)).Key);
    }

    [Fact]
    public void AServerCardSaysWhenItsModelHasNewerFiles()
    {
        var updates = ModelUpdates.Find(Catalog(), Manifest(), Gpu);
        var n = ModelUpdates.NoticeFor("qwen4-35b-a3b-q4", updates, Catalog())!;
        Assert.True(n.IsUpdate);
        Assert.Equal("Update...", n.Action);
        Assert.StartsWith("Newer files for this model, up to", n.Text, StringComparison.Ordinal);
        Assert.Contains("newer weights", n.Detail, StringComparison.Ordinal);
        Assert.StartsWith("Newer weights", updates[0].Summary, StringComparison.Ordinal);
        Assert.Null(ModelUpdates.NoticeFor("qwen3-asr", updates, Catalog()));
    }

    [Fact]
    public void TheExperimentalQ8IsNoLongerOfferedOnceGufoHasItsOwnBuild()
    {
        var q8 = Assert.Single(ExperimentalModels.All, m => m.Id == "qwen4-35b-a3b-q8_0");
        Assert.Equal("qwen4-35b-a3b-q8", q8.SupersededBy);
        Assert.Equal("qwen4-35b-a3b-q8", q8.OfficialIn(Catalog())!.Id);
        var old = ModelCatalog.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "gufo-0.40.0", "model-list.json")));
        Assert.Null(q8.OfficialIn(old));   // Gufo 0.40.0 had none: still offered there

        // A server already set up with it says so, and points at Gufo's build.
        var n = ModelUpdates.NoticeFor(@"D:\gguf\Qwen4-35B-A3B-Q8_0\Qwen4-35B-A3B-Q8_0-00001-of-00002.gguf", Array.Empty<ModelUpdate>(), Catalog())!;
        Assert.False(n.IsUpdate);
        Assert.Equal("qwen4-35b-a3b-q8", n.ModelId);
        Assert.Contains("still runs", n.Detail, StringComparison.Ordinal);
    }
}

public class ModelQuantTests
{
    [Theory]
    [InlineData("Qwen4 35B-A3B, UD-Q4_K_XL GGUF, with RadixArk's DFlash2 drafter", "UD-Q4_K_XL")]
    [InlineData("Qwen3.8 27B, UD-Q8_K_XL GGUF", "UD-Q8_K_XL")]
    [InlineData("DeepSeek V4.1 Flash 1017, Unsloth UD-IQ2_XXS GGUF with its Q5_K Engram", "UD-IQ2_XXS")]
    [InlineData("EmbeddingGemma 2, BF16 safetensors", "BF16")]
    [InlineData("Qwen-Image 2.1, diffusers", "")]
    [InlineData(null, "")]
    public void FindsTheQuantization(string? description, string quant) =>
        Assert.Equal(quant, GufoManager.Core.Util.Display.ModelQuant(description));
}
