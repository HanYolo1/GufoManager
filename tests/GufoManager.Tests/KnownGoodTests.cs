using GufoManager.Core.Servers;
using GufoManager.Core.Settings;

namespace GufoManager.Tests;

public class SettingsHistoryTests
{
    private static AppSettings Make()
    {
        var s = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\llm\gufo", GpuWarnPercent = 90 };
        s.Servers.Add(new ServerProfile { Id = "text", Name = "Text model", Model = "qwen4", Port = 39281, Context = 65536 });
        s.Servers.Add(new ServerProfile { Id = "embed", Name = "Embeddings", Model = "gemma", Port = 39283, Kind = ServerKind.Embedding });
        return s;
    }

    private static AppSettings Copy(AppSettings s) => SettingsHistory.Read(System.Text.Json.JsonSerializer.Serialize(s, SettingsStore.Json))!;

    [Fact]
    public void Nothing_changed_gives_no_line()
    {
        var a = Make();
        Assert.Empty(SettingsHistory.Changes(a, Copy(a)));
        Assert.Null(SettingsHistory.Summary(SettingsHistory.Changes(a, Copy(a))));
    }

    [Fact]
    public void Server_options_are_described_in_words()
    {
        var a = Make(); var b = Copy(a);
        b.Servers[0].Context = 131072; b.Servers[0].Sessions = 2; b.Servers[0].Mtp = true; b.Servers[0].Port = 39290;
        var c = Assert.Single(SettingsHistory.Changes(a, b));
        Assert.Equal("Text model: port 39281 → 39290, context 64k → 128k, sessions Gufo's default → 2, MTP Gufo's default → on", c);
    }

    [Fact]
    public void App_options_servers_and_groups_are_listed()
    {
        var a = Make(); var b = Copy(a);
        b.GpuWarnPercent = 80; b.McpControl = true; b.PinnedGufoVersion = "0.41.0";
        b.Servers.RemoveAt(1);
        b.Servers.Add(new ServerProfile { Id = "asr", Name = "Speech to text", Model = "qwen3-asr", Port = 39284 });
        b.Groups.Add(new ModelGroup { Id = "code", Name = "Coding", Models = { "text" } });
        var c = SettingsHistory.Changes(a, b);
        Assert.Contains("GPU memory warning (%) 90 → 80", c);
        Assert.Contains("programs without a connection can start and stop servers off → on", c);
        Assert.Contains("stay on Gufo version not set → 0.41.0", c);
        Assert.Contains("added model settings Speech to text", c);
        Assert.Contains("removed model settings Embeddings", c);
        Assert.Contains("added group Coding", c);
    }

    [Fact]
    public void What_the_app_records_for_itself_is_not_a_settings_change()
    {
        var a = Make(); var b = Copy(a);
        b.LastVersion = "9.9.9"; b.GpuTotalBytes = 1; b.MeasuredGpuBytes["x"] = 5; b.OpenSections["Folders"] = true; b.AnnouncedModelNotes.Add("n");
        Assert.Empty(SettingsHistory.Changes(a, b));
    }

    [Fact]
    public void The_remembered_served_name_is_neither_saved_nor_a_settings_change()
    {
        var a = Make(); var b = Copy(a);
        b.Servers[0].LastServedModel = "qwen27-q8"; b.Servers[0].LastServedFor = "qwen4";
        Assert.Equal("qwen27-q8", b.Servers[0].KnownServedName);
        Assert.DoesNotContain("KnownServedName", System.Text.Json.JsonSerializer.Serialize(b, SettingsStore.Json));
        Assert.Empty(SettingsHistory.Changes(a, b));
    }

    [Fact]
    public void Summary_shows_the_first_few_and_counts_the_rest()
    {
        var line = SettingsHistory.Summary(new[] { "a", "b", "c", "d", "e", "f" });
        Assert.Equal("Settings changed: a; b; c; d; and 2 more", line);
    }
}

public class KnownGoodTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-kg-" + Guid.NewGuid().ToString("N")[..8]);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void Marking_saves_settings_and_versions_and_replaces_the_previous_one()
    {
        var kg = new KnownGood(_dir);
        Assert.Null(kg.Load());
        var s = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\m" };
        s.Servers.Add(new ServerProfile { Id = "text", Name = "Text model", Model = "qwen4", Port = 1 });
        kg.Mark(s, "0.35.0", "0.41.0", new[] { new KnownGoodModel("qwen4", "weights=abc") }, new DateTime(2026, 12, 13, 14, 2, 0));
        s.Servers[0].Port = 2;
        var dir = kg.Mark(s, "0.35.0", "0.41.0", new[] { new KnownGoodModel("qwen4", "weights=abc") }, new DateTime(2026, 12, 13, 15, 0, 0));
        Assert.Single(Directory.GetDirectories(kg.Folder));
        var loaded = kg.Load()!.Value;
        Assert.Equal(dir, loaded.Folder);
        Assert.Equal(2, loaded.Settings.Servers[0].Port);
        Assert.Equal("13 Dec 2026 15:00 · Gufo 0.41.0 · 1 server · 1 model", loaded.Info.Describe(1));
        // The folder goes back through the settings-backup restore, which reads its name.
        var parsed = SettingsBackups.Parse(dir)!;
        Assert.Equal("0.35.0", parsed.Version);
        Assert.Contains("settings.json", parsed.Files);
    }

    [Fact]
    public void Restoring_the_known_good_folder_puts_its_settings_back()
    {
        var settingsFile = Path.Combine(_dir, "settings.json");
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "usage.json"), "usage-now");
        var kg = new KnownGood(_dir);
        var good = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\m", GpuWarnPercent = 70 };
        var dir = kg.Mark(good, "0.35.0", null, Array.Empty<KnownGoodModel>(), new DateTime(2026, 12, 13, 14, 2, 0));
        File.WriteAllText(settingsFile, "{\"GufoDir\":\"C:\\\\Gufo\",\"ModelsDir\":\"C:\\\\m\",\"GpuWarnPercent\":95}");
        new SettingsBackups(settingsFile, _dir).Restore(SettingsBackups.Parse(dir)!, "0.35.0", new DateTime(2026, 12, 13, 16, 0, 0));
        Assert.Equal(70, SettingsHistory.Read(File.ReadAllText(settingsFile))!.GpuWarnPercent);
        Assert.Equal("usage-now", File.ReadAllText(Path.Combine(_dir, "usage.json"))); // records it doesn't hold stay
    }

    [Fact]
    public void Model_differences_name_removed_changed_and_added_models()
    {
        var then = new[] { new KnownGoodModel("a", "weights=1"), new KnownGoodModel("b", "weights=1"), new KnownGoodModel("c", "weights=1") };
        var now = new[] { new KnownGoodModel("a", "weights=1"), new KnownGoodModel("b", "weights=2"), new KnownGoodModel("d", "weights=1") };
        Assert.Equal(new[] { "b has other files now (updated or downloaded again)", "c was removed since", "d was added since" },
            KnownGood.ModelDifferences(then, now));
    }
}
