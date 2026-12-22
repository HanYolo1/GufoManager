using System.IO.Compression;
using GufoManager.Core.Settings;
using GufoManager.Core.Updates;

namespace GufoManager.Tests;

/// <summary>Validator that reads the version from a version.txt beside the fake gufo.exe.</summary>
internal sealed class FakeValidator : IGufoValidator
{
    public bool FailInPlace { get; set; }
    /// <summary>Cancels during the check in place; like the real validator, it then reports a failed check.</summary>
    public CancellationTokenSource? CancelInPlace { get; set; }
    public List<string> Validated { get; } = new();

    public Task<ValidationReport> ValidateAsync(string gufoDir, string? expectedVersion, CancellationToken ct)
    {
        Validated.Add(gufoDir);
        var vf = Path.Combine(gufoDir, "version.txt");
        var v = File.Exists(vf) ? File.ReadAllText(vf).Trim() : null;
        bool inPlace = !gufoDir.EndsWith(".staging", StringComparison.OrdinalIgnoreCase);
        bool ok = v is not null && (expectedVersion is null || v == expectedVersion) && !(FailInPlace && inPlace);
        if (inPlace && CancelInPlace is { } c) { c.Cancel(); ok = false; }
        return Task.FromResult(new ValidationReport(v, new[] { new CheckResult("version", ok, v ?? "missing") }));
    }
}

public class InstallerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gm-inst-" + Guid.NewGuid().ToString("N"));
    private readonly AppSettings _s;
    private readonly FakeValidator _v = new();
    private readonly GufoInstaller _inst;

    public InstallerTests()
    {
        Directory.CreateDirectory(_root);
        _s = new AppSettings { GufoDir = Path.Combine(_root, "Gufo"), KeepBackups = 2 };
        _inst = new GufoInstaller(() => _s, _v);
    }

    [Fact]
    public void The_update_check_makes_renames_and_deletes_a_folder_and_leaves_nothing_behind()
    {
        var dir = Directory.CreateTempSubdirectory("gm-probe").FullName;
        try
        {
            Assert.Null(GufoManager.Core.Util.WriteCheck.ProbeFolders(dir));
            Assert.Empty(Directory.EnumerateFileSystemEntries(dir));
            // A folder that can't be made in (a file is in the way) is a problem with a reason.
            var blocked = Path.Combine(dir, "file");
            File.WriteAllText(blocked, "x");
            Assert.NotNull(GufoManager.Core.Util.WriteCheck.ProbeFolders(blocked));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void An_update_is_refused_up_front_when_the_folder_above_Gufo_is_read_only_or_Gufo_is_a_drive_root()
    {
        Assert.Null(_inst.CanUpdateHere(_ => null));
        var why = _inst.CanUpdateHere(_ => "Access is denied.");
        Assert.Contains(_root, why);
        Assert.Contains("nothing was downloaded or changed", why);

        var atRoot = new GufoInstaller(() => new AppSettings { GufoDir = @"D:\" }, _v);
        Assert.Contains("root of a drive", atRoot.CanUpdateHere(_ => null));
        Assert.Equal(@"D:\Gufo.backups", new AppSettings { GufoDir = @"D:\" }.BackupRoot);
        Assert.Equal(@"C:\Gufo.backups", new AppSettings { GufoDir = @"C:\Gufo\" }.BackupRoot);
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private string MakeZip(string version, bool wrapInFolder = false)
    {
        var zip = Path.Combine(_root, $"gufo-v{version}-windows-x86_64.zip");
        if (File.Exists(zip)) File.Delete(zip);
        using var z = ZipFile.Open(zip, ZipArchiveMode.Create);
        var pre = wrapInFolder ? $"gufo-{version}/" : "";
        void Add(string name, string text) { using var w = new StreamWriter(z.CreateEntry(pre + name).Open()); w.Write(text); }
        Add("gufo.exe", "fake exe " + version);
        Add("version.txt", version);
        Add("amdhip64_7.dll", "lib");
        Add("rocblas/library/k.dat", "kernel");
        return zip;
    }

    private void InstallOld(string version)
    {
        Directory.CreateDirectory(Path.Combine(_s.GufoDir, "rocblas"));
        File.WriteAllText(Path.Combine(_s.GufoDir, "gufo.exe"), "old exe");
        File.WriteAllText(Path.Combine(_s.GufoDir, "version.txt"), version);
        File.WriteAllText(Path.Combine(_s.GufoDir, "old-only.dll"), "removed upstream");
        File.WriteAllText(Path.Combine(_s.GufoDir, "Gufo-Launcher.ps1"), "my script");
        Directory.CreateDirectory(Path.Combine(_s.GufoDir, "my-notes"));
        File.WriteAllText(Path.Combine(_s.GufoDir, "my-notes", "a.txt"), "note");
    }

    [Fact]
    public async Task Updates_keeps_a_backup_and_carries_user_files_over()
    {
        InstallOld("0.39.0");
        await _inst.StageAsync(MakeZip("0.40.0"), null, default);
        Assert.True((await _inst.ValidateStagedAsync("0.40.0", default)).Passed);

        var backup = await _inst.ApplyStagedAsync("0.39.0", "0.40.0", null, default);

        Assert.Equal("0.40.0", File.ReadAllText(Path.Combine(_s.GufoDir, "version.txt")));
        Assert.True(File.Exists(Path.Combine(_s.GufoDir, "Gufo-Launcher.ps1")));
        Assert.True(File.Exists(Path.Combine(_s.GufoDir, "my-notes", "a.txt")));
        Assert.False(File.Exists(Path.Combine(_s.GufoDir, "old-only.dll")));
        Assert.False(Directory.Exists(_inst.StagingDir));
        Assert.NotNull(backup);
        Assert.Equal("0.39.0", File.ReadAllText(Path.Combine(backup!.Path, "version.txt")));
        Assert.Equal("0.39.0", Assert.Single(_inst.ListBackups()).Version);
    }

    [Fact]
    public async Task Puts_the_old_version_back_when_the_new_one_fails_in_place()
    {
        InstallOld("0.39.0");
        await _inst.StageAsync(MakeZip("0.40.0"), null, default);
        _v.FailInPlace = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => _inst.ApplyStagedAsync("0.39.0", "0.40.0", null, default));

        Assert.Equal("0.39.0", File.ReadAllText(Path.Combine(_s.GufoDir, "version.txt")));
        Assert.Empty(_inst.ListBackups());
    }

    [Fact]
    public async Task A_cancel_after_the_switch_puts_the_old_version_back_and_says_so()
    {
        InstallOld("0.39.0");
        await _inst.StageAsync(MakeZip("0.40.0"), null, default);
        using var cts = new CancellationTokenSource();
        _v.CancelInPlace = cts;

        // Its own exception, so the page doesn't say "Nothing was changed" (servers were stopped for the switch).
        await Assert.ThrowsAsync<UpdateUndoneException>(() => _inst.ApplyStagedAsync("0.39.0", "0.40.0", null, cts.Token));

        Assert.Equal("0.39.0", File.ReadAllText(Path.Combine(_s.GufoDir, "version.txt")));
        Assert.True(File.Exists(Path.Combine(_s.GufoDir, "Gufo-Launcher.ps1")));
        Assert.Empty(_inst.ListBackups());
    }

    [Fact]
    public async Task A_first_install_cancelled_during_its_check_leaves_no_gufo_behind()
    {
        await _inst.StageAsync(MakeZip("0.40.0"), null, default);
        using var cts = new CancellationTokenSource();
        _v.CancelInPlace = cts;
        await Assert.ThrowsAsync<OperationCanceledException>(() => _inst.ApplyStagedAsync(null, "0.40.0", null, cts.Token));
        Assert.False(Directory.Exists(_s.GufoDir));
    }

    [Fact]
    public async Task Rejects_a_staged_build_with_the_wrong_version()
    {
        await _inst.StageAsync(MakeZip("0.40.0"), null, default);
        Assert.False((await _inst.ValidateStagedAsync("0.41.0", default)).Passed);
    }

    [Fact]
    public async Task Rolls_back_to_a_backup_and_keeps_the_newer_one()
    {
        InstallOld("0.39.0");
        await _inst.StageAsync(MakeZip("0.40.0"), null, default);
        var backup = await _inst.ApplyStagedAsync("0.39.0", "0.40.0", null, default);

        await _inst.RollbackAsync(backup!, "0.40.0", null, default);

        Assert.Equal("0.39.0", File.ReadAllText(Path.Combine(_s.GufoDir, "version.txt")));
        Assert.Equal("0.40.0", Assert.Single(_inst.ListBackups()).Version);
        Assert.True(File.Exists(Path.Combine(_s.GufoDir, "Gufo-Launcher.ps1")));
    }

    [Fact]
    public async Task Fresh_install_needs_no_backup_and_unwraps_a_top_folder()
    {
        await _inst.StageAsync(MakeZip("0.40.0", wrapInFolder: true), null, default);
        var backup = await _inst.ApplyStagedAsync(null, "0.40.0", null, default);
        Assert.Null(backup);
        Assert.True(File.Exists(Path.Combine(_s.GufoDir, "gufo.exe")));
        Assert.True(File.Exists(Path.Combine(_s.GufoDir, "rocblas", "library", "k.dat")));
    }

    [Fact]
    public async Task Keeps_only_the_configured_number_of_backups()
    {
        InstallOld("0.38.0");
        foreach (var v in new[] { "0.39.0", "0.40.0", "0.41.0" })
        {
            var prev = File.ReadAllText(Path.Combine(_s.GufoDir, "version.txt"));
            await _inst.StageAsync(MakeZip(v), null, default);
            await _inst.ApplyStagedAsync(prev, v, null, default);
            // No pause between updates: order comes from the backup names, not folder times,
            // which NTFS tunneling makes unreliable when folders are renamed in quick succession.
        }
        var kept = _inst.ListBackups().Select(b => b.Version).ToList();
        Assert.Equal(new[] { "0.40.0", "0.39.0" }, kept);
    }

    [Fact]
    public void Reads_backup_names_old_and_new()
    {
        var t = new DateTime(2026, 12, 5, 3, 19, 35, 123);
        Assert.Equal("0.40.0_20261205-031935-123", GufoInstaller.BackupName("0.40.0", t));
        Assert.Equal(("0.40.0", (DateTime?)t), GufoInstaller.ParseBackupName("0.40.0_20261205-031935-123"));
        Assert.Equal(("0.39.0", (DateTime?)new DateTime(2026, 12, 5, 3, 19, 36)), GufoInstaller.ParseBackupName("0.39.0_20261205-031936"));
        Assert.Equal(("something-else", (DateTime?)null), GufoInstaller.ParseBackupName("something-else"));
    }

    [Fact]
    public async Task Refuses_a_zip_without_gufo_exe()
    {
        var zip = Path.Combine(_root, "other.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) z.CreateEntry("readme.txt");
        await Assert.ThrowsAsync<InvalidDataException>(() => _inst.StageAsync(zip, null, default));
    }

    [Theory]
    [InlineData(new[] { "a/", "a/b.txt", "a/c/d" }, "a/")]
    [InlineData(new[] { "gufo.exe", "rocblas/x" }, null)]
    [InlineData(new[] { "a/x", "b/y" }, null)]
    public void Finds_a_single_top_folder(string[] names, string? expected) => Assert.Equal(expected, GufoInstaller.CommonTopFolder(names));
}
