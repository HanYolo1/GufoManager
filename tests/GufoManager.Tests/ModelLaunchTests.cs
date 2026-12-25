using System.Text;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;

namespace GufoManager.Tests;

/// <summary>
/// 0.66.0: the start command of every text model in each recorded Gufo catalog, with all its default parts installed:
/// the draft part must be one Gufo downloads with the model, given with that part's own option. A model a later Gufo
/// adds is covered by recording that Gufo's catalog. Shares the help's lists, so it runs in FutureGufo's collection.
/// </summary>
[Collection("FutureGufo")]
public sealed class ModelLaunchTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-launch-" + Guid.NewGuid().ToString("N"));
    private readonly IReadOnlyList<string>? _providers = ServerArgs.StreamingProviders;
    public void Dispose()
    {
        ServerArgs.StreamingProviders = _providers;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string Read(string version, string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "gufo-" + version, file));

    /// <summary>Puts a model's parts on disk ("ROLE.gguf"); the weights are a GGUF header with or without an MTP part.</summary>
    private ServerManager Install(ModelCatalog catalog, CatalogModel m, Func<CatalogComponent, bool> parts, bool mtpInWeights = false)
    {
        var folder = Path.Combine(_dir, m.Id);
        Directory.CreateDirectory(folder);
        var have = m.Components.Where(parts).ToList();
        foreach (var c in have) File.WriteAllBytes(Path.Combine(folder, c.Role + ".gguf"), Header(c.Role == "weights" && mtpInWeights));
        File.WriteAllText(Path.Combine(_dir, "installed.json"), System.Text.Json.JsonSerializer.Serialize(new
        {
            schema = 1,
            models = new[] { new { id = m.Id, extension = m.Extension, components = have.Select(c => new { role = c.Role, option = c.Option, entry = c.Role + ".gguf" }) } },
        }));
        var s = new AppSettings { ModelsDir = _dir };
        return new ServerManager(() => s, new GufoCli(() => s)) { Catalog = catalog };
    }

    /// <summary>A GGUF file with no tensors: an architecture and, when asked, one MTP layer.</summary>
    private static byte[] Header(bool mtp)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        void Str(string v) { var b = Encoding.UTF8.GetBytes(v); w.Write((ulong)b.Length); w.Write(b); }
        w.Write(0x46554747u); w.Write(3u); w.Write(0ul); w.Write(mtp ? 2ul : 1ul);
        Str("general.architecture"); w.Write(8u); Str("test");
        if (mtp) { Str("test.nextn_predict_layers"); w.Write(4u); w.Write(1u); }
        w.Flush();
        return ms.ToArray();
    }

    private static bool Default(CatalogComponent c) => c.Install is "required" or "default";
    private string PartFile(CatalogModel m, string role) => Path.Combine(_dir, m.Id, role + ".gguf");

    public static IEnumerable<object[]> TextModels() =>
        from v in new[] { "0.40.0", "0.41.0", "0.42.0", "0.43.0", "0.44.0" }
        from m in ModelCatalog.Parse(Read(v, "model-list.json"))!.Models
        where m.ServerKind == ServerKind.Llm
        select new object[] { v, m.Id };

    [Theory, MemberData(nameof(TextModels))]
    public void Every_text_model_starts_with_the_draft_part_gufo_downloads_for_it(string version, string id)
    {
        var catalog = ModelCatalog.Parse(Read(version, "model-list.json"))!;
        var m = catalog.Find(id)!;
        var mgr = Install(catalog, m, Default);
        var args = mgr.ArgumentsFor(new ServerProfile { Model = id });

        var want = m.Components.FirstOrDefault(c => Default(c) && ServerArgs.SpeculativeMode(c.Role, c.Option) is not null);
        if (want is null) { Assert.DoesNotContain("--speculative", args); return; }
        Assert.Equal(ServerArgs.SpeculativeMode(want.Role, want.Option), args[args.IndexOf("--speculative") + 1]);
        Assert.Equal(PartFile(m, want.Role), args[args.IndexOf(want.Option) + 1]);
        Assert.DoesNotContain(PartFile(m, "weights"), args);
    }

    [Fact]
    public void Nemochonk_uses_its_mtp_file_not_its_weights()
    {
        // Gufo 0.45.0 with the weights there: "nemochonk MTP: block_count must be the trunk's + 1".
        var catalog = ModelCatalog.Parse(Read("0.44.0", "model-list.json"))!;
        var m = catalog.Find("nemochonk-nano-95b-a7b-q4")!;
        var mgr = Install(catalog, m, Default);
        var p = new ServerProfile { Model = m.Id };
        Assert.Equal(new ServerArgs.Draft("mtp", "--mtp-model", PartFile(m, "mtp")), mgr.DraftFor(p));
        var src = mgr.DescribeMtp(p);
        Assert.Equal(MtpSourceKind.SeparateFile, src.Kind);
        Assert.False(src.SeparateInstalled);   // nothing to choose: it's the only one

        // Its MTP file missing: it starts without a speed-up, and the file is offered.
        File.Delete(PartFile(m, "mtp"));
        Assert.Null(mgr.DraftFor(p));
        Assert.Equal("mtp", mgr.DescribeMtp(p).Offered?.Role);
    }

    [Theory]
    [InlineData("flash-next-q4", false, null)]
    [InlineData("qwen4-35b-a3b-q4", true, "weights")]
    public void Without_its_default_part_only_weights_with_an_mtp_part_draft_from_themselves(string id, bool mtpInWeights, string? role)
    {
        var catalog = ModelCatalog.Parse(Read("0.44.0", "model-list.json"))!;
        var m = catalog.Find(id)!;
        var mgr = Install(catalog, m, c => c.IsRequired, mtpInWeights);
        Assert.Equal(role is null ? null : PartFile(m, role), mgr.DraftFor(new ServerProfile { Model = id })?.File);
    }

    [Fact]
    public void The_optional_mtp_file_is_used_only_when_chosen()
    {
        var catalog = ModelCatalog.Parse(Read("0.44.0", "model-list.json"))!;
        var m = catalog.Find("flash-next-q4")!;
        var mgr = Install(catalog, m, _ => true);
        var p = new ServerProfile { Model = m.Id };
        Assert.Equal("dflash2", mgr.DraftFor(p)?.Mode);
        Assert.True(mgr.DescribeMtp(p).SeparateInstalled);
        p.UseSeparateMtpFile = true;
        Assert.Equal(PartFile(m, "mtp"), mgr.DraftFor(p)?.File);
    }

    [Fact]
    public void Speed_up_off_is_said_to_gufo()
    {
        var catalog = ModelCatalog.Parse(Read("0.44.0", "model-list.json"))!;
        var m = catalog.Find("nemochonk-nano-95b-a7b-q4")!;
        var args = Install(catalog, m, Default).ArgumentsFor(new ServerProfile { Model = m.Id, Mtp = false });
        Assert.Equal("off", args[args.IndexOf("--speculative") + 1]);
        Assert.DoesNotContain("--mtp-model", args);
    }

    [Fact]
    public void Which_models_stream_comes_from_gufos_help()
    {
        Assert.Equal(new[] { "deepseek41" }, ServerArgs.ParseStreamingProviders(Read("0.44.0", "serve-llm-help.txt")));
        Assert.Empty(ServerArgs.ParseStreamingProviders(Read("0.40.0", "serve-llm-help.txt")));

        var later = new CatalogModel { Extension = "some_new_moe", Provider = "some-new-moe" };
        Assert.False(later.StreamsExperts);
        ServerArgs.StreamingProviders = ServerArgs.ParseStreamingProviders(
            "      --stream-experts[=<BOOL>]  Keep dense weights resident; automatic when the model does not fit memory (deepseek41, some-new-moe)\r\n");
        Assert.True(later.StreamsExperts);
    }

    [Fact]
    public void A_model_that_isnt_here_is_said_before_the_start()
    {
        var catalog = ModelCatalog.Parse(Read("0.44.0", "model-list.json"))!;
        var here = catalog.Find("nemochonk-nano-95b-a7b-q4")!;
        var mgr = Install(catalog, here, Default);
        Assert.Null(mgr.MissingModel(new ServerProfile { Model = here.Id }));   // installed since the catalog was read
        Assert.Contains("isn't installed", mgr.MissingModel(new ServerProfile { Model = "deepseek41-q2" }));
        Assert.Null(mgr.MissingModel(new ServerProfile { Model = "someone/some-repository" }));
        Assert.Contains("isn't there", mgr.MissingModel(new ServerProfile { Model = Path.Combine(_dir, "gone.gguf") }));
        Assert.Null(mgr.MissingModel(new ServerProfile { Model = PartFile(here, "weights") }));
    }
}
