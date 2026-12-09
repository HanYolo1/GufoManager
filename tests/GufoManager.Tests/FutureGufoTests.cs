using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;

namespace GufoManager.Tests;

/// <summary>
/// 0.30.0: a later Gufo's catalog and help (Fixtures/gufo-future, made up) with a status, model type, draft method
/// and part role Gufo Manager doesn't know. Nothing may break: the model counts as installed, the type is labelled
/// as new and offered to text servers until a server type is picked, and the draft method is read from --help.
/// These tests set shared lists (the picked types, the help's modes), so they don't run beside each other.
/// </summary>
[Collection("FutureGufo")]
public class FutureGufoTests
{
    private static string Read(string version, string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "gufo-" + version, file));
    private static ModelCatalog Catalog() => ModelCatalog.Parse(Read("future", "model-list.json"))!;

    [Fact]
    public void AnUnknownStatusCountsAsInstalledWhenEveryRequiredPartIsOnDisk()
    {
        var cat = Catalog();
        var ready = cat.Find("qwen5-moe-q4")!;
        Assert.True(ready.IsUnknownStatus);
        Assert.True(ready.IsInstalled);
        var staged = cat.Find("qwen5-moe-q8")!;
        Assert.True(staged.IsUnknownStatus);
        Assert.False(staged.IsInstalled);
        Assert.False(cat.Find("qwen3-asr")!.IsUnknownStatus);
    }

    [Theory]
    [InlineData("0.40.0")]
    [InlineData("0.41.0")]
    public void RecordedStatusesAreAllKnown(string version) =>
        Assert.DoesNotContain(ModelCatalog.Parse(Read(version, "model-list.json"))!.Models, m => m.IsUnknownStatus);

    [Fact]
    public void ANewModelTypeIsLabelledAndOfferedToTextServersUntilPicked()
    {
        var m = Catalog().Find("qwen5-moe-q4")!;
        var before = ModelKinds.Chosen;
        try
        {
            ModelKinds.Chosen = new Dictionary<string, ServerKind>(StringComparer.OrdinalIgnoreCase);
            Assert.True(m.IsNewKind);
            Assert.Equal("New type: qwen5_moe", m.Kind);
            Assert.Null(m.ServerKind);
            var man = new InstalledManifest { Models = { new InstalledModel { Id = m.Id, Extension = m.Extension } } };
            Assert.Single(man.ServableBy(ServerKind.Llm));
            Assert.Empty(man.ServableBy(ServerKind.Image));

            ModelKinds.Chosen = new Dictionary<string, ServerKind>(StringComparer.OrdinalIgnoreCase) { ["qwen5_moe"] = ServerKind.Image };
            Assert.False(m.IsNewKind);
            Assert.Equal("Image", m.Kind);
            Assert.Equal(ServerKind.Image, m.ServerKind);
            Assert.Empty(man.ServableBy(ServerKind.Llm));
            Assert.Single(man.ServableBy(ServerKind.Image));
        }
        finally { ModelKinds.Chosen = before; }
    }

    [Fact]
    public void KnownTypesIgnoreAPick()
    {
        var before = ModelKinds.Chosen;
        try
        {
            ModelKinds.Chosen = new Dictionary<string, ServerKind>(StringComparer.OrdinalIgnoreCase) { ["qwen3_asr"] = ServerKind.Image };
            Assert.Equal(ServerKind.Asr, ModelKinds.ServerKindOf("qwen3_asr"));
        }
        finally { ModelKinds.Chosen = before; }
    }

    [Fact]
    public void TheSpeculativeModesComeFromGufosHelp()
    {
        Assert.Equal(new[] { "dspark", "dflash2", "mtp" }, ServerArgs.ParseSpeculativeModes(Read("0.41.0", "serve-llm-help.txt")));
        Assert.Equal(new[] { "dspark", "dflash2", "mtp" }, ServerArgs.ParseSpeculativeModes(Read("0.40.0", "serve-llm-help.txt")));
        Assert.Equal(new[] { "eagle3", "dspark", "dflash2", "mtp" }, ServerArgs.ParseSpeculativeModes(Read("future", "serve-llm-help.txt")));
        Assert.Empty(ServerArgs.ParseSpeculativeModes("Usage: gufo serve llm --model <MODEL>"));
    }

    [Fact]
    public void ANewDraftMethodIsUsedOnceGufosHelpListsIt()
    {
        var before = ServerArgs.HelpModes;
        try
        {
            ServerArgs.HelpModes = Array.Empty<string>();
            Assert.Null(ServerArgs.SpeculativeMode("eagle", "--eagle-model"));
            Assert.False(ServerArgs.SupportsDraft("qwen5-moe-q4", Catalog(), null));

            ServerArgs.HelpModes = ServerArgs.ParseSpeculativeModes(Read("future", "serve-llm-help.txt"));
            Assert.Equal("eagle3", ServerArgs.SpeculativeMode("eagle", "--eagle-model"));
            Assert.Equal("eagle3", ServerArgs.SpeculativeMode("eagle3", null));
            Assert.Null(ServerArgs.SpeculativeMode("weights", "--model"));
            Assert.Null(ServerArgs.SpeculativeMode("mmproj", "--mmproj"));
            Assert.True(ServerArgs.SupportsDraft("qwen5-moe-q4", Catalog(), null));
            Assert.True(ServerArgs.RecommendsDraft("qwen5-moe-q4", Catalog()));
            Assert.Equal("eagle draft model", ModelParts.Describe("eagle", "--eagle-model"));
            // The draft methods Gufo Manager knows by name don't depend on the help.
            Assert.Equal("dflash2", ServerArgs.SpeculativeMode("dflash", "--dflash-model"));
        }
        finally { ServerArgs.HelpModes = before; }
    }
}
