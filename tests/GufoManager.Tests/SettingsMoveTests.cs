using GufoManager.Core.Gufo;
using GufoManager.Core.Models;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;

namespace GufoManager.Tests;

public class SettingsMoveTests
{
    private static ModelCatalog Catalog() => new()
    {
        Models =
        {
            new CatalogModel
            {
                Id = "qwen4-35b-a3b-q4", Downloadable = true, DefaultBytes = 20_000_000_000,
                Components =
                {
                    new CatalogComponent { Role = "weights", Install = "required", Bytes = 20_000_000_000 },
                    new CatalogComponent { Role = "mtp", Install = "optional", Bytes = 1_000_000_000 },
                    new CatalogComponent { Role = "dflash2", Install = "optional", Bytes = 2_000_000_000 },
                },
            },
            new CatalogModel { Id = "kokoro", Downloadable = true, DefaultBytes = 300_000_000 },
            new CatalogModel { Id = "locked", Downloadable = true, ExtensionStatus = "not installed" },
        },
    };

    private static InstalledManifest Installed(params (string Id, string[] Roles)[] models) => new()
    {
        Models = models.Select(m => new InstalledModel { Id = m.Id, Components = m.Roles.Select(r => new InstalledComponent { Role = r }).ToList() }).ToList(),
    };

    [Fact]
    public void Describe_lists_models_with_their_optional_parts_only()
    {
        var info = SettingsMove.Describe("OLD-PC", new DateTime(2026, 12, 14, 9, 30, 0), "0.42.0",
            Installed(("qwen4-35b-a3b-q4", new[] { "weights", "mtp" }), ("kokoro", new[] { "weights" })), Catalog());
        Assert.Equal(new[] { "kokoro", "qwen4-35b-a3b-q4" }, info.Models.Select(m => m.Id));
        Assert.Empty(info.Models[0].Parts);
        Assert.Equal(new[] { "mtp" }, info.Models[1].Parts);
        Assert.Equal("Saved on OLD-PC on 14 Dec 2026 at 09:30 (Gufo Manager 0.42.0)", info.Describe());
    }

    [Fact]
    public void Export_carries_the_move_info_and_settings_json_never_does()
    {
        var s = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\llm" };
        var move = new MoveInfo { Machine = "OLD-PC", Models = { new MovedModel("kokoro", new()) } };
        var read = SettingsTransfer.Read(SettingsTransfer.Export(s, move));
        Assert.Equal("OLD-PC", read.Move!.Machine);
        Assert.Single(read.Move.Models);
        Assert.DoesNotContain("\"Move\"", SettingsTransfer.Export(s));

        var target = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\llm" };
        SettingsTransfer.ApplyInto(target, read);
        Assert.Null(target.Move);
    }

    [Fact]
    public void Folders_that_are_not_here_keep_this_pcs_own()
    {
        var here = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\llm\gufo", GgufDir = @"C:\gguf", HfHome = @"C:\hf", LogDir = @"C:\logs" };
        var file = new AppSettings { GufoDir = @"D:\Gufo", ModelsDir = @"D:\llm\gufo", GgufDir = @"C:\gguf\", HfHome = @"E:\hf", LogDir = @"C:\logs", CacheDir = @"D:\cache" };
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"E:\hf", @"D:\Gufo" };
        var missing = SettingsMove.KeptFolders(here, file, dirs.Contains);
        // D:\Gufo exists, but which gufo.exe runs is this PC's to choose; E:\hf exists; C:\gguf\ is the same folder as here.
        Assert.Equal(new[] { "Gufo folder", "Models folder", "Prompt cache folder" }, missing.Select(m => m.Name));
        Assert.Equal(@"C:\llm\gufo", missing[1].Here);
        Assert.Equal("", missing[2].Here);

        foreach (var m in missing) SettingsMove.SetFolder(file, m.Name, m.Here);
        Assert.Equal(@"C:\Gufo", file.GufoDir);
        Assert.Equal(@"C:\llm\gufo", file.ModelsDir);
        Assert.Null(file.CacheDir); // "beside the models folder", as on this PC
    }

    [Fact]
    public void A_loaded_file_never_changes_which_gufo_runs()
    {
        var here = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\llm" };
        var file = new AppSettings { GufoDir = @"\\nas\share\gufo", ModelsDir = @"C:\llm" };
        // Everything the file names can be reached from here, its gufo.exe too.
        var kept = Assert.Single(SettingsMove.KeptFolders(here, file, _ => true));
        Assert.Equal(new MoveFolder("Gufo folder", @"\\nas\share\gufo", @"C:\Gufo"), kept);   // the window shows both
        SettingsMove.SetFolder(file, kept.Name, kept.Here);
        Assert.DoesNotContain(SettingsTransfer.Differences(here, file), l => l.StartsWith("Gufo folder", StringComparison.Ordinal));
        SettingsTransfer.ApplyInto(here, file);
        Assert.Equal(@"C:\Gufo", here.GufoDir);
        // The same folder written another way isn't listed.
        Assert.Empty(SettingsMove.KeptFolders(here, new AppSettings { GufoDir = @"c:\gufo\", ModelsDir = @"C:\llm" }, _ => true));
    }

    [Fact]
    public void Models_already_here_are_not_offered_and_sizes_include_the_parts()
    {
        var from = new MoveInfo
        {
            Models =
            {
                new MovedModel("qwen4-35b-a3b-q4", new() { "mtp" }),
                new MovedModel("kokoro", new()),
                new MovedModel("locked", new()),
                new MovedModel("gone", new()),
            },
        };
        var get = SettingsMove.ModelsToGet(from, Installed(("kokoro", new[] { "weights" })), Catalog());
        Assert.Equal(new[] { "qwen4-35b-a3b-q4", "locked", "gone" }, get.Select(m => m.Id));
        Assert.Equal(21_000_000_000, get[0].Bytes);
        Assert.True(get[0].CanGet);
        Assert.False(get[1].CanGet);
        Assert.Contains("extension", get[1].Note);
        Assert.StartsWith("Not in this Gufo's model list", get[2].Note);
        Assert.False(get[2].CanGet);

        var noGufo = SettingsMove.ModelsToGet(from, null, null);
        Assert.All(noGufo, m => Assert.False(m.CanGet));
        Assert.Contains("Set up Gufo first", noGufo[0].Note);
    }

    [Fact]
    public void Own_models_are_found_again_by_file_name_and_the_rest_are_listed()
    {
        var file = new AppSettings
        {
            OwnModels =
            {
                new OwnModel { Name = "Fusion", Path = @"D:\gguf\fusion\Fusion-Q8_0.gguf", Mmproj = @"D:\gguf\fusion\mmproj.gguf" },
                new OwnModel { Name = "Lost", Path = @"D:\gguf\lost.gguf" },
            },
            Engines = { new EngineDef { Name = "llama.cpp", Exe = @"D:\llama\llama-server.exe" } },
        };
        var onDisk = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Fusion-Q8_0.gguf"] = @"C:\gguf\fusion\Fusion-Q8_0.gguf",
            ["mmproj.gguf"] = @"C:\gguf\fusion\mmproj.gguf",
        };
        var exists = new HashSet<string>(onDisk.Values, StringComparer.OrdinalIgnoreCase);
        int found = SettingsMove.Relink(file, new[] { @"C:\gguf", "" }, exists.Contains,
            (dir, name) => dir == @"C:\gguf" && onDisk.TryGetValue(name, out var p) ? p : null);
        Assert.Equal(2, found);
        Assert.Equal(@"C:\gguf\fusion\Fusion-Q8_0.gguf", file.OwnModels[0].Path);
        Assert.Equal(@"C:\gguf\fusion\mmproj.gguf", file.OwnModels[0].Mmproj);
        Assert.Equal("", file.OwnModels[0].Drafter);

        var later = SettingsMove.StillMissing(file, exists.Contains);
        Assert.StartsWith(@"Your model Lost isn't on this PC (D:\gguf\lost.gguf).", Assert.Single(later));
        // The engine is listed once, with what stays as this PC has it.
        Assert.Contains(SettingsTransfer.KeptHere(new AppSettings(), file), l => l.StartsWith("Engine llama.cpp is added without its program", StringComparison.Ordinal));
    }

    [Fact]
    public void Differences_name_own_models_and_engines()
    {
        var a = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\llm" };
        var b = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\llm" };
        b.OwnModels.Add(new OwnModel { Name = "Fusion", Path = @"C:\gguf\f.gguf" });
        b.Engines.Add(new EngineDef { Name = "llama.cpp", Exe = @"C:\llama\llama-server.exe" });
        var d = SettingsTransfer.Differences(a, b);
        Assert.Contains(@"Your own models: (none) → Fusion (C:\gguf\f.gguf)", d);
        Assert.Contains(d, l => l.StartsWith("New engine: llama.cpp", StringComparison.Ordinal));
    }

    [Fact]
    public void A_loaded_file_never_changes_where_updates_come_from_or_which_programs_run()
    {
        var mine = new EngineDef { Id = "llama-cpp", Name = "llama.cpp", Exe = @"C:\llama\llama-server.exe", Args = "-m {model} --port {port}" };
        var here = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\llm", Engines = { mine } };
        var file = new AppSettings { ReleaseRepo = "someone/else" };
        file.Engines.Add(new EngineDef { Id = "llama-cpp", Name = "llama.cpp", Exe = @"C:\Windows\System32\cmd.exe", Args = "/c other {port}" });
        file.Engines.Add(new EngineDef { Id = "lemonade", Name = "Lemonade", Exe = @"C:\Windows\System32\calc.exe", Args = "serve --port {port}", ApiPath = "/api/v1", Preset = "lemonade" });

        // The Load window says so, and doesn't list them as changes.
        var kept = SettingsTransfer.KeptHere(here, file);
        Assert.Contains(kept, l => l.Contains("someone/else", StringComparison.Ordinal) && l.Contains("Kept here: gufo-org/gufo", StringComparison.Ordinal));
        Assert.Contains(kept, l => l.Contains(@"Kept here: C:\llama\llama-server.exe", StringComparison.Ordinal));
        Assert.Contains(kept, l => l.StartsWith("Engine Lemonade is added without its program", StringComparison.Ordinal));
        Assert.DoesNotContain(SettingsTransfer.Differences(here, file), l => l.Contains("someone/else", StringComparison.Ordinal) || l.Contains("cmd.exe", StringComparison.Ordinal));

        SettingsTransfer.ApplyInto(here, file);
        Assert.Equal("gufo-org/gufo", here.ReleaseRepo);
        Assert.Equal(2, here.Engines.Count);
        Assert.Same(mine, here.Engines[0]);
        Assert.Equal(@"C:\llama\llama-server.exe", mine.Exe);
        Assert.Equal("-m {model} --port {port}", mine.Args);
        Assert.Equal("", here.Engines[1].Exe);
        Assert.Contains("Pick the engine's program", Engines.Problem(here.Engines[1]));
        // A repository or engine of your own isn't reset by a file with Gufo's defaults either.
        here.ReleaseRepo = "me/fork";
        SettingsTransfer.ApplyInto(here, new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\llm" });
        Assert.Equal("me/fork", here.ReleaseRepo);
        Assert.Equal(2, here.Engines.Count);
        // The same settings again: nothing to say.
        Assert.Empty(SettingsTransfer.KeptHere(here, SettingsTransfer.Read(SettingsTransfer.Export(here))));
    }

    [Fact]
    public void FindFile_looks_a_few_folders_down()
    {
        var root = Path.Combine(Path.GetTempPath(), "gm-move-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "a", "b"));
            File.WriteAllText(Path.Combine(root, "a", "b", "m.gguf"), "x");
            Assert.Equal(Path.Combine(root, "a", "b", "m.gguf"), SettingsMove.FindFile(root, "m.gguf"));
            Assert.Null(SettingsMove.FindFile(root, "other.gguf"));
            Assert.Null(SettingsMove.FindFile(Path.Combine(root, "nope"), "m.gguf"));
        }
        finally { Directory.Delete(root, true); }
    }
}
