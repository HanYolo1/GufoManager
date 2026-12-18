using System.Text;
using GufoManager.Core.Models;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using Xunit;

namespace GufoManager.Tests;

/// <summary>0.41.0: Bring your own model: the GGUF header reader, drafter matching and the command lines.</summary>
[Collection("Engines")]   // OwnModels.Source and Engines.Source are shared
public class OwnModelsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-own-" + Guid.NewGuid().ToString("N"));
    private readonly List<OwnModel> _own = new();

    public OwnModelsTests()
    {
        Directory.CreateDirectory(_dir);
        OwnModels.Source = () => _own;
    }

    public void Dispose()
    {
        OwnModels.Source = () => Array.Empty<OwnModel>();
        Engines.Source = () => Array.Empty<EngineDef>();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    // ---- a tiny GGUF writer (version 3): metadata and tensor names only
    private static void Str(BinaryWriter w, string s) { var b = Encoding.UTF8.GetBytes(s); w.Write((ulong)b.Length); w.Write(b); }

    private string WriteGguf(string name, IEnumerable<(string Key, object Value)> kv, IEnumerable<string> tensors)
    {
        var path = Path.Combine(_dir, name);
        var kvs = kv.ToList(); var ts = tensors.ToList();
        using var w = new BinaryWriter(File.Create(path));
        w.Write(0x46554747u); w.Write(3u); w.Write((ulong)ts.Count); w.Write((ulong)kvs.Count);
        foreach (var (k, v) in kvs)
        {
            Str(w, k);
            switch (v)
            {
                case string s: w.Write(8u); Str(w, s); break;
                case uint u: w.Write(4u); w.Write(u); break;
                case float f: w.Write(6u); w.Write(f); break;
                case bool b: w.Write(7u); w.Write((byte)(b ? 1 : 0)); break;
                case string[] arr: w.Write(9u); w.Write(8u); w.Write((ulong)arr.Length); foreach (var a in arr) Str(w, a); break;
                case int[] ints: w.Write(9u); w.Write(5u); w.Write((ulong)ints.Length); foreach (var i in ints) w.Write(i); break;
            }
        }
        foreach (var t in ts) { Str(w, t); w.Write(2u); w.Write(4096UL); w.Write(4096UL); w.Write(8u); w.Write(0UL); }
        return path;
    }

    private string Qwen4(string name = "Qwen4-35B-A3B-Q8_0.gguf", bool mtpKey = true) => WriteGguf(name, new (string, object)[]
    {
        ("general.architecture", "qwen4exp"), ("general.name", "Qwen4 35B A3B"), ("general.file_type", 7u),
        ("tokenizer.ggml.tokens", new[] { "a", "b", "c" }), ("tokenizer.ggml.token_type", new[] { 1, 1, 1 }),
        ("qwen4exp.block_count", 41u), ("qwen4exp.expert_count", 256u), ("qwen4exp.context_length", 1048576u),
        ("qwen4exp.embedding_length", 2048u),
        ("general.sampling.temp", 1.0f), ("general.sampling.top_k", 20u), ("general.sampling.top_p", 0.95f),
    }.Concat(mtpKey ? new (string, object)[] { ("qwen4exp.nextn_predict_layers", 1u) } : Array.Empty<(string, object)>()),
        new[] { "token_embd.weight", "blk.0.attn_q.weight", "blk.40.nextn.eh_proj.weight" });

    private string Drafter(string name, uint width) => WriteGguf(name, new (string, object)[]
    {
        ("general.architecture", "dflash"), ("general.name", name), ("dflash.block_count", 5u), ("dflash.embedding_length", width),
    }, new[] { "blk.0.attn_q.weight" });

    [Fact]
    public void Reads_a_models_shape_mtp_block_and_samplers_from_its_header()
    {
        var info = GgufHeader.Read(Qwen4());
        Assert.Equal("qwen4exp", info.Architecture);
        Assert.Equal(41, info.Layers);
        Assert.Equal(256, info.Experts);
        Assert.Equal(1048576, info.ContextLength);
        Assert.Equal(2048, info.EmbeddingLength);
        Assert.True(info.HasMtp);
        Assert.Equal("Q8_0", info.Quant);
        Assert.Equal("qwen4exp · 41 layers · 256 experts", info.Shape);
        Assert.Equal(0.95, info.Sampling["--top-p"]);   // a float32 0.95 is rounded, not 0.949999988
        Assert.Equal(20, info.Sampling["--top-k"]);
        Assert.Equal(1, info.Sampling["--temperature"]);
    }

    [Fact]
    public void Finds_an_mtp_block_by_its_tensors_when_the_key_is_missing()
    {
        Assert.True(GgufHeader.Read(Qwen4(mtpKey: false)).HasMtp);
        Assert.Equal(40, GgufHeader.MtpBlock("blk.40.nextn.eh_proj.weight"));
        Assert.Equal(-1, GgufHeader.MtpBlock("blk.40.attn_q.weight"));
    }

    [Fact]
    public void A_file_that_isnt_gguf_or_is_cut_short_says_so()
    {
        var notGguf = Path.Combine(_dir, "x.gguf");
        File.WriteAllText(notGguf, "hello world, not a model");
        Assert.Throws<InvalidDataException>(() => GgufHeader.Read(notGguf));
        var full = File.ReadAllBytes(Qwen4());
        var cut = Path.Combine(_dir, "cut.gguf");
        File.WriteAllBytes(cut, full[..(full.Length / 2)]);
        Assert.Contains("incomplete", Assert.Throws<InvalidDataException>(() => GgufHeader.Read(cut)).Message);
    }

    [Fact]
    public void Scan_sorts_models_drafters_and_vision_parts_and_skips_mtp_files_and_later_parts()
    {
        Qwen4("Qwen4-35B-A3B-Q8_0-00001-of-00002.gguf");
        File.WriteAllBytes(Path.Combine(_dir, "Qwen4-35B-A3B-Q8_0-00002-of-00002.gguf"), new byte[16]);
        Drafter("Qwen4-35B-A3B-DFlash2-Q4_K_M.gguf", 2048);
        Qwen4("mtp-Qwen4-35B-A3B-Q8_0.gguf");
        File.WriteAllBytes(Path.Combine(_dir, "mmproj-F16.gguf"), new byte[16]);
        WriteGguf("Qwen3.8-27B-Fusion.BF16-mmproj.gguf", new (string, object)[] { ("general.architecture", "clip") }, Array.Empty<string>());
        var sub = Directory.CreateDirectory(Path.Combine(_dir, "other")).FullName;
        File.WriteAllText(Path.Combine(sub, "broken.gguf"), "nope");

        var scan = OwnModels.Scan(new[] { _dir });
        Assert.Equal("Qwen4-35B-A3B-Q8_0-00001-of-00002.gguf", Assert.Single(scan.Models).FileName);
        Assert.Equal("Qwen4-35B-A3B-DFlash2-Q4_K_M.gguf", Assert.Single(scan.Drafters).FileName);
        Assert.Equal(2, scan.Mmprojs.Count);
        Assert.Single(scan.Unreadable);
    }

    [Fact]
    public void The_hugging_face_cache_is_searched_six_levels_down_and_its_models_show_their_repo()
    {
        // Unsloth Studio / huggingface-cli layout: hub\models--org--name\snapshots\<hash>\<quant>\file.gguf
        var snap = Path.Combine(_dir, "hf", "hub", "models--unsloth--DeepSeek-V4.1-Flash-1214-GGUF", "snapshots", "d84dcdef", "UD-Q8_K_XL");
        Directory.CreateDirectory(snap);
        File.Move(Qwen4("DeepSeek-UD-Q8_K_XL-00001-of-00009.gguf"), Path.Combine(snap, "DeepSeek-UD-Q8_K_XL-00001-of-00009.gguf"));

        var folders = OwnModels.SearchFolders("", Path.Combine(_dir, "nobody"), Path.Combine(_dir, "hf"));
        Assert.Equal(Path.Combine(_dir, "hf", "hub"), Assert.Single(folders));
        var found = Assert.Single(OwnModels.Scan(folders).Models);
        Assert.Equal("unsloth/DeepSeek-V4.1-Flash-1214-GGUF", OwnModels.HfRepo(found.Path));
        Assert.Null(OwnModels.HfRepo(Path.Combine(_dir, "model.gguf")));
    }

    [Fact]
    public void Added_folders_are_searched_once_and_a_folder_inside_another_isnt_searched_twice()
    {
        var gguf = Directory.CreateDirectory(Path.Combine(_dir, "gguf")).FullName;
        var inside = Directory.CreateDirectory(Path.Combine(gguf, "fine-tunes")).FullName;
        var other = Directory.CreateDirectory(Path.Combine(_dir, "D-models")).FullName;
        var folders = OwnModels.SearchFolders(gguf, Path.Combine(_dir, "nobody"), "", new[] { inside, other, other + "\\", Path.Combine(_dir, "gone") });
        Assert.Equal(new[] { gguf, other }, folders);
        Assert.True(OwnModels.Inside(inside, gguf));
        Assert.False(OwnModels.Inside(Path.Combine(_dir, "gguf2"), gguf));
        Assert.True(OwnModels.Inside(@"D:\models", @"D:\"));
    }

    [Fact]
    public void A_drafter_fits_only_a_model_of_its_width()
    {
        var model = GgufHeader.Read(Qwen4());
        Assert.True(OwnModels.DrafterFits(model, GgufHeader.Read(Drafter("a.gguf", 2048))));
        Assert.False(OwnModels.DrafterFits(model, GgufHeader.Read(Drafter("b.gguf", 5120))));   // the 27B's drafter
        Assert.False(OwnModels.DrafterFits(model, model));                                    // not a drafter
    }

    [Fact]
    public void A_new_entry_takes_the_files_name_samplers_vision_part_and_mtp()
    {
        var path = Qwen4();
        File.WriteAllBytes(Path.Combine(_dir, "mmproj-Qwen4-F16.gguf"), new byte[16]);
        var f = new FoundGguf(path, GgufHeader.Read(path), 100);
        var m = OwnModels.FromFile(f, _own);
        Assert.Equal("Qwen4-35B-A3B-Q8_0", m.Name);   // the file's name: a fine-tune's header names its base model
        Assert.Equal("qwen4-35b-a3b-q8-0", m.Id);
        Assert.Equal(OwnModels.Mtp, m.SpeedUp);
        Assert.EndsWith("mmproj-Qwen4-F16.gguf", m.Mmproj);
        Assert.Equal(3, m.Sampling.Count);
        _own.Add(m);
        var again = OwnModels.FromFile(f, _own);   // the same file twice: a different id and the file's own name
        Assert.Equal("qwen4-35b-a3b-q8-0-2", again.Id);
        Assert.StartsWith("Qwen4-35B-A3B-Q8_0 (gm-own-", again.Name);   // the same name: its folder tells them apart
    }

    private OwnModel Own(string speedUp, string drafter = "")
    {
        var m = new OwnModel
        {
            Id = "tbrill", Name = "TBrill", Path = Path.Combine(_dir, "m.gguf"), SpeedUp = speedUp, Drafter = drafter,
            Sampling = new() { ["--temperature"] = 0.7, ["--top-k"] = 20 },
        };
        _own.Add(m);
        return m;
    }

    private ServerProfile Server(OwnModel m) => new() { Id = "t", Kind = ServerKind.Llm, Port = 8080, Model = m.Path, OwnModel = m.Id };

    [Fact]
    public void Gufo_drafts_from_the_files_own_mtp_block_without_a_draft_file()
    {
        var m = Own(OwnModels.Mtp);
        var args = ServerArgs.Build(Server(m), OwnModels.Draft(m), null, m);
        var at = args.IndexOf("--speculative");
        Assert.Equal("mtp", args[at + 1]);
        Assert.DoesNotContain("--mtp-model", args);
        Assert.Equal("0.7", args[args.IndexOf("--temperature") + 1]);
        Assert.Equal("20", args[args.IndexOf("--top-k") + 1]);
    }

    [Fact]
    public void Dflash2_uses_the_drafter_and_a_missing_drafter_runs_without()
    {
        var file = Drafter("d.gguf", 2048);
        var args = ServerArgs.Build(Server(Own(OwnModels.DFlash2, file)), OwnModels.Draft(_own[^1]), null, _own[^1]);
        Assert.Equal(new[] { "--speculative", "dflash2", "--dflash-model", file }, args.Skip(args.IndexOf("--speculative")).Take(4));
        Assert.Null(OwnModels.Draft(new OwnModel { SpeedUp = OwnModels.DFlash2, Drafter = Path.Combine(_dir, "gone.gguf") }));
        Assert.Null(OwnModels.Draft(new OwnModel { SpeedUp = OwnModels.Off }));
    }

    [Fact]
    public void A_sampler_typed_under_extra_options_wins()
    {
        var m = Own(OwnModels.Off);
        var p = Server(m);
        p.ExtraArgs = "--temperature 0.2";
        var args = ServerArgs.Build(p, null, null, m);
        Assert.Single(args, a => a == "--temperature");
        Assert.Equal("0.2", args[args.IndexOf("--temperature") + 1]);
    }

    [Fact]
    public void Vision_part_kept_elsewhere_is_passed_to_gufo()
    {
        var m = Own(OwnModels.Off);
        m.Mmproj = Path.Combine(_dir, "mmproj-F16.gguf");
        Assert.DoesNotContain("--mmproj", ServerArgs.Build(Server(m), null, null, m));   // beside the model: Gufo finds it
        m.Mmproj = Path.Combine(_dir, "vision", "mmproj-F16.gguf");
        var args = ServerArgs.Build(Server(m), null, null, m);
        Assert.Equal(m.Mmproj, args[args.IndexOf("--mmproj") + 1]);
    }

    [Fact]
    public void Llama_cpp_gets_the_samplers_by_its_own_names_and_the_vision_part()
    {
        var llama = new EngineDef { Id = "llama", Name = "llama.cpp", Exe = "llama-server.exe", Args = Engines.Preset("llama.cpp")!.Args, Preset = "llama.cpp" };
        Engines.Source = () => new[] { llama };
        var m = Own(OwnModels.Mtp);
        m.Mmproj = Path.Combine(_dir, "mmproj-F16.gguf");
        var p = Server(m);
        p.Engine = "llama";
        var args = Engines.Arguments(llama, p);
        Assert.Equal("0.7", args[args.IndexOf("--temp") + 1]);
        Assert.DoesNotContain("--temperature", args);
        Assert.Equal(m.Mmproj, args[args.IndexOf("--mmproj") + 1]);
        Assert.DoesNotContain("--speculative", args);   // llama.cpp ignores the MTP block; nothing to pass
    }

    [Fact]
    public void Gufo_reports_leave_out_own_models_and_their_servers()
    {
        var s = new AppSettings();
        s.Servers.Add(new ServerProfile { Id = "text", Model = "qwen4-35b-a3b-q4" });
        s.Servers.Add(new ServerProfile { Id = "own", Model = @"C:\m.gguf", OwnModel = "tbrill" });
        s.OwnModels.Add(new OwnModel { Id = "tbrill", Name = "TBrill" });
        var json = SettingsTransfer.ExportGufoOnly(s);
        Assert.DoesNotContain("tbrill", json);
        Assert.Contains("qwen4-35b-a3b-q4", json);
    }

    [Fact]
    public void A_changed_chat_template_in_a_pinned_family_is_flagged_before_gufo_refuses_it()
    {
        static GgufInfo Info(string arch, string template) => GgufHeader.Build(
            new Dictionary<string, object> { ["general.architecture"] = arch, ["tokenizer.chat_template"] = template }, Array.Empty<string>());
        var official = Info("qwen35", "{{ official }}");
        var finetune = Info("qwen35", "{{ changed }}");
        var exe = Path.Combine(_dir, "gufo.exe");
        File.WriteAllBytes(exe, Encoding.ASCII.GetBytes("MZ\0junk" + official.ChatTemplateSha256 + "\0more" + new string('a', 70) + "\0"));
        var known = OwnModels.KnownTemplates(exe);
        Assert.Contains(official.ChatTemplateSha256, known);
        Assert.Null(OwnModels.GufoTemplateProblem(official, known));
        Assert.Contains("chat template", OwnModels.GufoTemplateProblem(finetune, known));
        Assert.Null(OwnModels.GufoTemplateProblem(Info("qwen4exp", "{{ changed }}"), known));   // Qwen4 isn't pinned
        Assert.Null(OwnModels.GufoTemplateProblem(finetune, new HashSet<string>()));            // gufo.exe unreadable: no guess
    }

    [Fact]
    public void Hashes_the_template_the_way_gufo_does()
    {
        var info = GgufHeader.Build(new Dictionary<string, object> { ["general.architecture"] = "qwen35", ["tokenizer.chat_template"] = "abc" }, Array.Empty<string>());
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", info.ChatTemplateSha256);
    }

    [Fact]
    public void Explains_gufo_refusing_a_changed_chat_template()
    {
        var why = StopReasons.Explain(new[]
        {
            "==== 2026-12-13 20:10:16  gufo serve --port 8091 llm --model x.gguf",
            "Error loading model 'x.gguf': Failed to create GPU model: Qwen3.8 GGUF chat template SHA-256 is not a recognized pinned version: 514d5304",
            "2026-12-13 20:10:16 [ERROR] [loader] event=load_failed kind=text",
        });
        Assert.Contains("chat template", why!.Cause);
        Assert.Contains("llama.cpp", why.Fix);
    }

    [Fact]
    public void Describes_sampler_settings()
    {
        Assert.Equal("Temperature 1 · Top K 20 · Top P 0.95", OwnModels.DescribeSampling(new Dictionary<string, double> { ["--top-p"] = 0.95, ["--temperature"] = 1, ["--top-k"] = 20 }));
        Assert.Equal("the engine's defaults", OwnModels.DescribeSampling(new Dictionary<string, double>()));
    }
}
