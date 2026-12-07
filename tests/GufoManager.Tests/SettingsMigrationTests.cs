using GufoManager.Core.Servers;
using GufoManager.Core.Settings;

namespace GufoManager.Tests;

/// <summary>
/// 0.15.0: settings.json as v0.2, v0.6, v0.9 and v0.13 wrote it (Fixtures/settings) loads with today's code with nothing
/// lost: folders, servers (the Qwen4 overrides: MTP on, 128k context, 2 sessions), task profiles, the window, options.
/// </summary>
public class SettingsMigrationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-migrate-" + Guid.NewGuid().ToString("N"));

    public SettingsMigrationTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "settings", name);

    private (SettingsStore Store, AppSettings Settings) Load(string version)
    {
        var file = Path.Combine(_dir, "settings.json");
        File.Copy(Fixture($"v{version}.json"), file, overwrite: true);
        var store = new SettingsStore(file);
        return (store, store.Load());
    }

    public static TheoryData<string> Versions => new() { "0.2.0", "0.6.0", "0.9.0", "0.13.0" };

    [Theory, MemberData(nameof(Versions))]
    public void OldSettings_LoadWithNothingLost(string version)
    {
        var (store, s) = Load(version);
        Assert.Null(store.CorruptCopy);
        Assert.False(store.IsNew);

        Assert.Equal(@"C:\Gufo", s.GufoDir);
        Assert.Equal(@"D:\models", s.ModelsDir);
        Assert.Equal(@"D:\gguf", s.GgufDir);
        Assert.Equal(@"D:\hf", s.HfHome);
        Assert.EndsWith(@"GufoManager\logs", s.LogDir);

        var qwen = Assert.Single(s.Servers, p => p.Id == "text");
        Assert.Equal("Qwen4", qwen.Name);
        Assert.Equal(ServerKind.Llm, qwen.Kind);
        Assert.Equal("unsloth/Qwen4-30B-GGUF:Q4_K_M", qwen.Model);
        Assert.Equal(8080, qwen.Port);
        Assert.True(qwen.Mtp);
        Assert.Equal(131072, qwen.Context);
        Assert.Equal(2, qwen.Sessions);
        Assert.True(qwen.StallTimeout);
        Assert.Equal(180, qwen.StallTimeoutSeconds);
        Assert.True(qwen.DiskCache);
        Assert.Equal(16, qwen.DiskCacheGb);
        Assert.Equal("--flash-attn on", qwen.ExtraArgs);
        Assert.True(qwen.StartAutomatically);
        Assert.True(qwen.RestartOnCrash);

        Assert.Equal(new GufoManager.Core.Util.WindowBounds(120, 80, 1400, 900), s.Window);
        Assert.True(s.StartWithWindows);
        Assert.True(s.CloseToTray);
        Assert.Equal(3, s.KeepBackups);
        Assert.Equal("gufo-org/gufo", s.ReleaseRepo);
        Assert.Null(s.LastVersion); // written before versions were recorded: backed up as "earlier"

        if (version == "0.2.0")
        {
            Assert.Single(s.Servers);
            Assert.Empty(s.Profiles);
            return;
        }

        var embed = Assert.Single(s.Servers, p => p.Id == "embed");
        Assert.Equal(ServerKind.Embedding, embed.Kind);
        Assert.Equal(8083, embed.Port);
        Assert.Null(embed.Mtp);
        Assert.Equal(30, embed.StopWhenIdleMinutes);

        Assert.Equal(new[] { "coding", "search" }, s.Profiles.Select(p => p.Id));
        Assert.Equal(new[] { "text", "embed" }, s.Profiles[1].Servers);
        Assert.Equal(85, s.GpuWarnPercent);
        Assert.Equal(KeepAwakeMode.WhileWorking, s.KeepAwake);
        Assert.Equal(25769803776, s.GpuTotalBytes);
        Assert.Equal(21474836480, s.MeasuredGpuBytes["unsloth/Qwen4-30B-GGUF:Q4_K_M"]);

        if (version == "0.6.0") return;
        Assert.False(s.ShowNotifications);
        Assert.Equal("0.40.0", s.PinnedGufoVersion);

        if (version == "0.9.0") return;
        Assert.Equal("v0.41.0", s.ScheduledUpdate?.Tag);
        Assert.Equal(8099, s.McpPort);
        Assert.True(s.McpControl);
    }

    [Theory, MemberData(nameof(Versions))]
    public void OldSettings_SurviveASave(string version)
    {
        var (store, s) = Load(version);
        s.LastVersion = "0.15.0";
        store.Save(s);
        var again = new SettingsStore(store.FilePath).Load();
        Assert.Equal("0.15.0", again.LastVersion);
        var qwen = again.FindServer("text")!;
        Assert.Equal((true, 131072, 2), (qwen.Mtp, qwen.Context, qwen.Sessions));
        Assert.Equal(s.Servers.Count, again.Servers.Count);
        Assert.Equal(s.Profiles.Count, again.Profiles.Count);
        Assert.Equal(s.Window, again.Window);
    }

    [Theory, MemberData(nameof(Versions))]
    public void OldSettings_AreBackedUpAsEarlier(string version)
    {
        var (store, _) = Load(version);
        var backup = new SettingsBackups(store.FilePath, _dir).BeforeUpgrade("0.15.0", new DateTime(2026, 12, 7, 23, 40, 12));
        Assert.NotNull(backup);
        Assert.Equal(SettingsBackups.Earlier, backup!.Version);
        Assert.Equal(File.ReadAllText(store.FilePath), File.ReadAllText(Path.Combine(backup.Folder, "settings.json")));
    }

    [Fact]
    public void OldUsage_Loads()
    {
        var file = Path.Combine(_dir, "usage.json");
        File.Copy(Fixture("usage-v0.13.0.json"), file);
        var book = new UsageBook(file);
        Assert.Equal(2, book.Rows.Count);
        var hermes = book.Rows[0];
        Assert.Equal(("2026-12-01", "Qwen4", "Hermes", 42, 120000L, 30000L),
            (hermes.Day, hermes.Server, hermes.Client, hermes.Requests, hermes.PromptTokens, hermes.GeneratedTokens));
    }
}

public class SettingsBackupsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-backups-" + Guid.NewGuid().ToString("N"));
    private string SettingsFile => Path.Combine(_dir, "settings.json");
    private static readonly DateTime T0 = new(2026, 12, 7, 23, 40, 12);

    public SettingsBackupsTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private SettingsBackups Backups() => new(SettingsFile, _dir);

    private void Write(string version, string usage = "[]")
    {
        File.WriteAllText(SettingsFile, $$"""{ "LastVersion": "{{version}}", "GufoDir": "C:\\Gufo-{{version}}" }""");
        File.WriteAllText(Path.Combine(_dir, "usage.json"), usage);
    }

    [Fact]
    public void WrittenBy_ReadsTheVersion()
    {
        Assert.Equal("0.14.0", SettingsBackups.WrittenBy("""{ "lastVersion": "0.14.0" }"""));
        Assert.Equal(SettingsBackups.Earlier, SettingsBackups.WrittenBy("""{ "GufoDir": "C:\\Gufo" }"""));
        Assert.Equal(SettingsBackups.Earlier, SettingsBackups.WrittenBy("""{ "LastVersion": null }"""));
        Assert.Null(SettingsBackups.WrittenBy("{ not json"));
        Assert.Null(SettingsBackups.WrittenBy("[]"));
    }

    [Fact]
    public void FirstStart_SameVersion_AndUnreadable_TakeNoBackup()
    {
        Assert.Null(Backups().BeforeUpgrade("0.15.0", T0)); // no settings.json yet
        Write("0.15.0");
        Assert.Null(Backups().BeforeUpgrade("0.15.0", T0));
        File.WriteAllText(SettingsFile, "{ broken");
        Assert.Null(Backups().BeforeUpgrade("0.15.0", T0));
        Assert.False(Directory.Exists(Backups().Folder));
    }

    [Fact]
    public void NewVersion_CopiesSettingsAndRecords()
    {
        Write("0.14.0", """[{"Day":"2026-12-07"}]""");
        File.WriteAllText(Path.Combine(_dir, "speed-history.jsonl"), "{}\n");
        var b = Backups().BeforeUpgrade("0.15.0", T0)!;
        Assert.Equal("0.14.0-20261207-234012", Path.GetFileName(b.Folder));
        Assert.Equal(new[] { "settings.json", "usage.json", "speed-history.jsonl" }, b.Files);
        Assert.Equal("""[{"Day":"2026-12-07"}]""", File.ReadAllText(Path.Combine(b.Folder, "usage.json")));
        Assert.Equal("0.14.0 · 7 Dec 2026 23:40 · settings, usage, speed history", b.Label);

        var listed = Assert.Single(Backups().List());
        Assert.Equal(b.Folder, listed.Folder);
        Assert.Equal(("0.14.0", T0, false), (listed.Version, listed.Time, listed.BeforeRestore));
        Assert.Equal(new[] { "settings.json", "speed-history.jsonl", "usage.json" }, listed.Files);
    }

    [Fact]
    public void Label_NamesEarlierAndRestoreCopies()
    {
        var earlier = new SettingsBackup("x", SettingsBackups.Earlier, T0, new[] { "settings.json" }, false);
        Assert.Equal("before 0.15.0 · 7 Dec 2026 23:40 · settings", earlier.Label);
        var restore = new SettingsBackup("x", "0.15.0", T0, new[] { "settings.json", "checks.json" }, true);
        Assert.Equal("0.15.0 · 7 Dec 2026 23:40 · settings, model checks (before a restore)", restore.Label);
    }

    [Fact]
    public void Parse_ReadsFolderNames()
    {
        var b = SettingsBackups.Parse(Path.Combine(_dir, "1.0.0-beta.2-20261207-010203-before-restore"))!;
        Assert.Equal(("1.0.0-beta.2", new DateTime(2026, 12, 7, 1, 2, 3), true), (b.Version, b.Time, b.BeforeRestore));
        var second = SettingsBackups.Parse(Path.Combine(_dir, "earlier-20261207-010203-2"))!;
        Assert.Equal(("earlier", new DateTime(2026, 12, 7, 1, 2, 3)), (second.Version, second.Time));
        Assert.Equal("0.14.0", SettingsBackups.Parse(Path.Combine(_dir, "0.14.0-20261207-010203-before-restore-3"))?.Version);
        Assert.Null(SettingsBackups.Parse(Path.Combine(_dir, "something-else")));
        Assert.Null(SettingsBackups.Parse(Path.Combine(_dir, "0.14.0-2026120x-010203")));
    }

    [Fact]
    public void KeepsTheLastFive()
    {
        for (int i = 0; i < 7; i++)
        {
            Write($"0.{i}.0");
            Assert.NotNull(Backups().BeforeUpgrade("0.15.0", T0.AddMinutes(i)));
        }
        var list = Backups().List();
        Assert.Equal(5, list.Count);
        Assert.Equal(new[] { "0.6.0", "0.5.0", "0.4.0", "0.3.0", "0.2.0" }, list.Select(b => b.Version));
    }

    [Fact]
    public void SameSecond_GetsItsOwnFolder()
    {
        Write("0.13.0");
        var a = Backups().BeforeUpgrade("0.15.0", T0)!;
        Write("0.13.0");
        var b = Backups().BeforeUpgrade("0.15.0", T0)!;
        Assert.NotEqual(a.Folder, b.Folder);
        Assert.Equal(2, Backups().List().Count);
    }

    [Fact]
    public void Restore_PutsTheFilesBack_AndKeepsTheCurrentOnes()
    {
        Write("0.14.0", "[1]");
        var old = Backups().BeforeUpgrade("0.15.0", T0)!;
        Write("0.15.0", "[2]");
        File.WriteAllText(Path.Combine(_dir, "checks.json"), "{}"); // a record the backup doesn't hold stays

        var before = Backups().Restore(old, "0.15.0", T0.AddHours(1));

        Assert.Contains("0.14.0", File.ReadAllText(SettingsFile));
        Assert.Equal("[1]", File.ReadAllText(Path.Combine(_dir, "usage.json")));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(_dir, "checks.json")));
        Assert.True(before.BeforeRestore);
        Assert.Equal("0.15.0", before.Version);
        Assert.Contains("0.15.0", File.ReadAllText(Path.Combine(before.Folder, "settings.json")));
        Assert.Equal("[2]", File.ReadAllText(Path.Combine(before.Folder, "usage.json")));
        Assert.EndsWith("-before-restore", before.Folder);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));

        // and the restore can be undone the same way
        Backups().Restore(SettingsBackups.Parse(before.Folder)!, "0.15.0", T0.AddHours(2));
        Assert.Contains("0.15.0", File.ReadAllText(SettingsFile));
        Assert.Equal("[2]", File.ReadAllText(Path.Combine(_dir, "usage.json")));
    }

    [Fact]
    public void Restore_NeverRemovesTheBackupBeingRestored()
    {
        Write("0.1.0");
        var oldest = Backups().BeforeUpgrade("0.15.0", T0)!;
        for (int i = 2; i <= 5; i++) { Write($"0.{i}.0"); Backups().BeforeUpgrade("0.15.0", T0.AddMinutes(i)); }
        Assert.Equal(5, Backups().List().Count);

        Backups().Restore(oldest, "0.15.0", T0.AddHours(1));
        Assert.Contains("0.1.0", File.ReadAllText(SettingsFile));
        Assert.Equal(5, Backups().List().Count); // the oldest is dropped only after it was copied back
    }

    [Fact]
    public void Restore_WithoutSettings_Refuses()
    {
        var dir = Path.Combine(Backups().Folder, "0.14.0-20261207-234012");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "usage.json"), "[]");
        Assert.Throws<InvalidDataException>(() => Backups().Restore(SettingsBackups.Parse(dir)!, "0.15.0", T0));
        Assert.False(File.Exists(SettingsFile));
    }
}
