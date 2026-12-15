using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using Xunit;

namespace GufoManager.Tests;

/// <summary>A PC that isn't this one: its own folders, variables and files, nothing read from the real machine.</summary>
internal static class FakePc
{
    public const string Local = @"D:\Users\pat\AppData\Local";
    public const string Profile = @"D:\Users\pat";

    public static Machine Make(Dictionary<string, string>? env = null, params string[] files)
    {
        var set = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
        return new Machine(Local, Profile, n => env is not null && env.TryGetValue(n, out var v) ? v : null, set.Contains);
    }
}

public class FreshInstallTests
{
    [Fact]
    public void No_variables_and_no_gufo_uses_gufos_own_defaults_and_the_app_folder()
    {
        var s = SettingsStore.CreateDefaults(FakePc.Make(), pathVariable: "");
        Assert.Equal(@"D:\Users\pat\AppData\Local\Programs\Gufo", s.GufoDir);           // where it would be installed
        Assert.Equal(@"D:\Users\pat\AppData\Local\gufo\models", s.ModelsDir);           // Gufo's own default
        Assert.Equal(@"D:\Users\pat\.cache\huggingface", s.HfHome);
        Assert.Equal(@"D:\Users\pat\AppData\Local\GufoManager\gguf", s.GgufDir);
        Assert.Equal(@"D:\Users\pat\AppData\Local\GufoManager\logs", s.LogDir);
        Assert.Equal(@"D:\Users\pat\AppData\Local\GufoManager\cache", s.CacheDir);
        Assert.DoesNotContain(@"C:\llm", Core.Settings.SettingsTransfer.Export(s).Replace(@"\\", @"\"));
    }

    [Fact]
    public void Variables_that_are_set_are_followed()
    {
        var env = new Dictionary<string, string> { ["GUFO_MODELS_DIR"] = @"E:\models", ["HF_HOME"] = @"E:\hf" };
        var s = SettingsStore.CreateDefaults(FakePc.Make(env), pathVariable: "");
        Assert.Equal(@"E:\models", s.ModelsDir);
        Assert.Equal(@"E:\hf", s.HfHome);
    }

    [Fact]
    public void Gufo_on_the_path_is_found_first()
    {
        var m = FakePc.Make(null, @"E:\tools\gufo-0.40\gufo.exe", @"C:\Gufo\gufo.exe");
        var s = SettingsStore.CreateDefaults(m, pathVariable: @"C:\Windows;""E:\tools\gufo-0.40\"";");
        Assert.Equal(@"E:\tools\gufo-0.40", s.GufoDir);
    }

    [Fact]
    public void Gufo_in_the_usual_folders_is_found()
    {
        Assert.Equal(@"D:\Users\pat\AppData\Local\Programs\Gufo",
            GufoLocator.Find(FakePc.Make(null, @"D:\Users\pat\AppData\Local\Programs\Gufo\gufo.exe"), ""));
        Assert.Equal(@"C:\Gufo", GufoLocator.Find(FakePc.Make(null, @"C:\Gufo\gufo.exe"), null));
    }

    [Fact]
    public void Gufo_not_found_anywhere()
    {
        var m = FakePc.Make();
        Assert.Null(GufoLocator.Find(m, @"C:\Windows;C:\Tools"));
        var searched = GufoLocator.Candidates(m, @"C:\Windows;C:\Tools").ToList();
        Assert.Equal(new[] { @"C:\Windows", @"C:\Tools", @"D:\Users\pat\AppData\Local\Programs\Gufo", @"C:\Gufo" }, searched);
    }

    [Fact]
    public void Install_folder_is_never_a_folder_of_other_files()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gm-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            Assert.Equal(dir, GufoLocator.InstallFolderFor(dir));                      // empty: as it is
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "x");
            Assert.Equal(Path.Combine(dir, "Gufo"), GufoLocator.InstallFolderFor(dir)); // has files: a Gufo folder inside
            Assert.Equal(@"Z:\nothing\here", GufoLocator.InstallFolderFor(@"Z:\nothing\here\"));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class ExistingSettingsTests
{
    private const string ThisPcSettings = """
        {
          "GufoDir": "C:\\Gufo",
          "ModelsDir": "C:\\llm\\gufo",
          "GgufDir": "C:\\llm\\gguf",
          "HfHome": "C:\\llm\\hf-cache",
          "LogDir": "C:\\llm\\logs",
          "Servers": [ { "Id": "text", "Name": "Text model", "Kind": "Llm", "Model": "qwen4-35b-a3b-q4", "Port": 8080,
                         "Context": 131072, "Sessions": 2, "Mtp": true, "DiskCache": true } ]
        }
        """;

    [Fact]
    public void Settings_move_once_from_roaming_to_local_AppData()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gm-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var roaming = Path.Combine(dir, "Roaming", "settings.json");
            var local = Path.Combine(dir, "Local", "settings.json");
            Directory.CreateDirectory(Path.GetDirectoryName(roaming)!);
            File.WriteAllText(roaming, ThisPcSettings);

            var store = new SettingsStore(local, roaming) { Machine = FakePc.Make(), PathVariable = "", LegacyLauncherConfig = null };
            Assert.Equal(roaming, store.FilePath);   // read where it is until the move
            var s = store.Load();
            Assert.Equal(roaming, store.MovedFrom);
            Assert.Equal(local, store.FilePath);
            Assert.Equal(ThisPcSettings, File.ReadAllText(local));
            Assert.False(File.Exists(roaming));
            Assert.True(File.Exists(roaming + SettingsStore.MovedSuffix));   // kept, under a name that isn't read as settings
            Assert.Equal(@"C:\llm\gufo", s.ModelsDir);

            // Next start: local is there, nothing moves.
            var again = new SettingsStore(local, roaming) { Machine = FakePc.Make(), PathVariable = "", LegacyLauncherConfig = null };
            again.Load();
            Assert.Null(again.MovedFrom);
            Assert.Equal(local, again.FilePath);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_failed_move_reads_the_roaming_file_and_tries_again_later()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gm-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var roaming = Path.Combine(dir, "Roaming", "settings.json");
            Directory.CreateDirectory(Path.GetDirectoryName(roaming)!);
            File.WriteAllText(roaming, ThisPcSettings);
            // A file where the Local folder should be: the copy can't be made.
            File.WriteAllText(Path.Combine(dir, "Local"), "not a folder");
            var store = new SettingsStore(Path.Combine(dir, "Local", "settings.json"), roaming) { Machine = FakePc.Make(), PathVariable = "", LegacyLauncherConfig = null };
            var s = store.Load();
            Assert.Null(store.MovedFrom);
            Assert.Equal(roaming, store.FilePath);
            Assert.Equal(@"C:\llm\gufo", s.ModelsDir);
            Assert.True(File.Exists(roaming));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_locked_settings_file_gives_defaults_and_is_never_overwritten()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gm-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "settings.json");
            File.WriteAllText(file, ThisPcSettings);
            var store = new SettingsStore(file) { Machine = FakePc.Make(), PathVariable = "", LegacyLauncherConfig = null };
            AppSettings s;
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) s = store.Load();
            Assert.NotNull(store.ReadError);
            Assert.Null(store.CorruptCopy);
            Assert.NotEqual(@"C:\llm\gufo", s.ModelsDir);   // defaults, not the file's
            store.Save(s);
            Assert.Equal(ThisPcSettings, File.ReadAllText(file));
            Assert.Single(Directory.GetFiles(dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void An_existing_settings_file_keeps_its_folders_and_servers()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gm-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "settings.json");
            File.WriteAllText(file, ThisPcSettings);
            var store = new SettingsStore(file) { Machine = FakePc.Make(), PathVariable = "", LegacyLauncherConfig = null };
            var s = store.Load();

            Assert.Equal(@"C:\Gufo", s.GufoDir);
            Assert.Equal(@"C:\llm\gufo", s.ModelsDir);
            Assert.Equal(@"C:\llm\gguf", s.GgufDir);
            Assert.Equal(@"C:\llm\hf-cache", s.HfHome);
            Assert.Equal(@"C:\llm\logs", s.LogDir);
            Assert.Null(s.CacheDir);
            var p = Assert.Single(s.Servers);
            Assert.Equal((131072, 2, true), (p.Context, p.Sessions, p.Mtp));
            // The prompt cache stays where it was: "cache" beside the models folder.
            Assert.Equal(@"C:\llm\cache", ServerManager.DiskCacheDirFor(p, s));
            // Loading doesn't write anything.
            Assert.Equal(ThisPcSettings, File.ReadAllText(file));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_broken_settings_file_is_kept_before_defaults_are_used()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gm-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "settings.json");
            File.WriteAllText(file, "{ \"GufoDir\": \"C:\\\\Gufo\", oops");
            var store = new SettingsStore(file) { Machine = FakePc.Make(), PathVariable = "", LegacyLauncherConfig = null };
            var s = store.Load();
            Assert.Equal(@"D:\Users\pat\AppData\Local\gufo\models", s.ModelsDir); // defaults
            Assert.NotNull(store.CorruptCopy);
            Assert.StartsWith("settings.corrupt-", Path.GetFileName(store.CorruptCopy));
            Assert.Equal("{ \"GufoDir\": \"C:\\\\Gufo\", oops", File.ReadAllText(store.CorruptCopy!));
            store.Save(s);                                         // the next save keeps the copy
            Assert.True(File.Exists(store.CorruptCopy));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_readable_settings_file_makes_no_copy()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gm-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "settings.json");
            File.WriteAllText(file, "{ \"GufoDir\": \"C:\\\\Gufo\" }");
            var store = new SettingsStore(file) { Machine = FakePc.Make(), PathVariable = "", LegacyLauncherConfig = null };
            store.Load();
            Assert.Null(store.CorruptCopy);
            Assert.Single(Directory.GetFiles(dir));
        }
        finally { Directory.Delete(dir, true); }
    }
    [Fact]
    public void Blank_folders_in_a_settings_file_are_filled_in()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gm-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "settings.json");
            File.WriteAllText(file, """{ "GufoDir": "E:\\Gufo", "LogDir": "" }""");
            var s = new SettingsStore(file) { Machine = FakePc.Make(), PathVariable = "", LegacyLauncherConfig = null }.Load();
            Assert.Equal(@"E:\Gufo", s.GufoDir);
            Assert.Equal(@"D:\Users\pat\AppData\Local\GufoManager\logs", s.LogDir);
            Assert.Equal(@"D:\Users\pat\AppData\Local\gufo\models", s.ModelsDir);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_server_folder_and_the_settings_folder_come_before_the_old_place()
    {
        var s = new AppSettings { ModelsDir = @"C:\llm\gufo", CacheDir = @"E:\cache" };
        Assert.Equal(@"E:\cache", ServerManager.DiskCacheDirFor(new ServerProfile(), s));
        Assert.Equal(@"F:\own", ServerManager.DiskCacheDirFor(new ServerProfile { DiskCacheDir = @"F:\own" }, s));
    }

    [Fact]
    public void Export_leaves_out_the_hardware_check_and_import_keeps_this_pcs()
    {
        var here = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\m", HardwareCheckedFor = "here", HardwareProblem = null };
        var other = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\m", HardwareCheckedFor = "there", HardwareProblem = "unsupported" };
        Assert.DoesNotContain("there", SettingsTransfer.Export(other));
        SettingsTransfer.ApplyInto(here, other);
        Assert.Equal("here", here.HardwareCheckedFor);
        Assert.Null(here.HardwareProblem);
    }
}

public class EnvironmentOfferTests
{
    private static AppSettings Following(Machine m) => SettingsStore.CreateDefaults(m, "");

    [Fact]
    public void A_fresh_install_offers_no_model_or_cache_variable()
    {
        var m = FakePc.Make();
        var plan = EnvironmentSetup.Plan(Following(m), m, userPath: "");
        Assert.DoesNotContain(plan, c => c.Name is "GUFO_MODELS_DIR" or "HF_HOME");
    }

    [Fact]
    public void Variables_already_matching_are_not_offered()
    {
        var m = FakePc.Make(new() { ["GUFO_MODELS_DIR"] = @"C:\llm\gufo", ["HF_HOME"] = @"C:\llm\hf-cache" });
        var s = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\llm\gufo\", HfHome = @"c:\LLM\hf-cache" };
        Assert.DoesNotContain(EnvironmentSetup.Plan(s, m, @"C:\Gufo"), c => c.Name is "GUFO_MODELS_DIR" or "HF_HOME" or "PATH");
    }

    [Fact]
    public void A_different_folder_is_offered_and_says_what_it_affects()
    {
        var m = FakePc.Make();
        var s = Following(m);
        s.ModelsDir = @"E:\models";
        var c = Assert.Single(EnvironmentSetup.Plan(s, m, s.GufoDir), c => c.Name == "GUFO_MODELS_DIR");
        Assert.Null(c.Current);
        Assert.Equal(@"E:\models", c.Wanted);
        Assert.Contains(@"D:\Users\pat\AppData\Local\gufo\models", c.Description); // what gufo uses now
    }
}

public class HardwareCheckTests
{
    private const string Supported = """
        === Compatibility Verdict: [supported] ===

          - platform [supported]
              Detected   : x86_64-windows
              Required   : x86_64-linux or x86_64-windows
          - gpu [supported]
              Detected   : gfx1151
              Required   : gfx1151

        --- Checks ---
        """;

    private const string Unsupported = """
        === Compatibility Verdict: [unsupported] ===

          - platform [supported]
              Detected   : x86_64-windows
              Required   : x86_64-linux or x86_64-windows
          - gpu [unsupported]
              Detected   : gfx1100
              Required   : gfx1151
          - kernel_driver [supported]
              Detected   : AMD display driver: loaded
              Required   : AMD display driver: loaded

        --- Checks ---
          [FAIL] gpu: No Strix Halo GPU
        """;

    [Fact] public void Supported_pc_has_no_problem() => Assert.Null(HardwareCheck.ProblemFrom(Supported));

    [Fact]
    public void Unsupported_pc_says_what_was_found()
    {
        var msg = HardwareCheck.ProblemFrom(Unsupported);
        Assert.NotNull(msg);
        Assert.Contains("gpu: found gfx1100, needs gfx1151", msg);
        Assert.DoesNotContain("platform", msg);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("error: something else went wrong")]
    [InlineData("=== Compatibility Verdict: [partial] ===")]
    public void Anything_unclear_never_blocks(string? output) => Assert.Null(HardwareCheck.ProblemFrom(output));

    [Fact]
    public void Start_refuses_on_an_unsupported_pc_with_the_reason()
    {
        var exe = Path.Combine(Path.GetTempPath(), "gm-test-" + Guid.NewGuid().ToString("N"), "gufo.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllText(exe, "");
        try
        {
            var s = new AppSettings { GufoDir = Path.GetDirectoryName(exe)!, ModelsDir = @"C:\m", LogDir = Path.GetTempPath(), HardwareProblem = "Gufo says this PC isn't supported" };
            var mgr = new ServerManager(() => s, new GufoCli(() => s));
            Assert.Equal("Gufo says this PC isn't supported", mgr.Start(new ServerProfile { Model = "m", Port = 1 }));
        }
        finally { Directory.Delete(Path.GetDirectoryName(exe)!, true); }
    }
}
