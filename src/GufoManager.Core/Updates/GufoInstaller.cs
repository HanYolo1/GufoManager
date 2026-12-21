using System.IO.Compression;
using System.Text.RegularExpressions;
using GufoManager.Core.Gufo;
using GufoManager.Core.Settings;

namespace GufoManager.Core.Updates;

public sealed record CheckResult(string Name, bool Passed, string Detail);

public sealed record ValidationReport(string? Version, IReadOnlyList<CheckResult> Checks)
{
    public bool Passed => Checks.All(c => c.Passed);
}

public sealed record BackupInfo(string Path, string Version, DateTime Created);

/// <summary>Checks a Gufo folder works, by running its gufo.exe. Replaceable in tests.</summary>
public interface IGufoValidator
{
    Task<ValidationReport> ValidateAsync(string gufoDir, string? expectedVersion, CancellationToken ct);
}

/// <summary>
/// 0.65.3: the update was cancelled after the versions were switched, so the previous one was put back. Servers were
/// stopped for the switch; <see cref="UpdateService"/> starts them again.
/// </summary>
public sealed class UpdateUndoneException() : OperationCanceledException("The update was cancelled; the previous Gufo is back.");

/// <summary>
/// Installs and updates Gufo from a release ZIP:
/// extract to a staging folder next to the Gufo folder, test it there, then swap folders
/// (the old one becomes a backup), and roll back if the new one doesn't come up.
/// Staging and backups sit beside the Gufo folder so the swaps are instant renames.
/// </summary>
public sealed partial class GufoInstaller
{
    private readonly Func<AppSettings> _settings;
    private readonly IGufoValidator _validator;

    /// <summary>Release folders and files never carried over from an old version.</summary>
    private static readonly HashSet<string> ReleaseDirs = new(StringComparer.OrdinalIgnoreCase)
        { "hipblaslt", "npu", "rocblas", "share", "third-party" };

    public GufoInstaller(Func<AppSettings> settings, IGufoValidator? validator = null)
    {
        _settings = settings;
        _validator = validator ?? new GufoValidator(settings);
    }

    public string GufoDir => _settings().GufoDir.TrimEnd('\\', '/');
    public string StagingDir => GufoDir + ".staging";
    public string BackupRoot => _settings().BackupRoot;

    /// <summary>
    /// Why an update can't work where Gufo is, or null. An update unpacks the new version beside Gufo's folder, renames
    /// the folders and keeps a backup there, so the folder above Gufo must be writable (not Program Files for a
    /// standard user), and Gufo can't be a drive's root. Checked before anything is downloaded or changed. 0.59.5: checks
    /// folders, not a file, since a drive's root (for C:\Gufo) allows new folders but not new files.
    /// </summary>
    public string? CanUpdateHere(Func<string, string?>? probe = null)
    {
        probe ??= Util.WriteCheck.ProbeFolders;
        var dir = GufoDir;
        if (dir.Length == 0) return "Gufo's folder isn't set (Settings, Gufo).";
        var parent = Path.GetDirectoryName(Path.GetFullPath(dir + Path.DirectorySeparatorChar).TrimEnd(Path.DirectorySeparatorChar));
        if (parent is null)
            return $"Gufo is at the root of a drive ({dir}). An update puts the new version and a backup beside Gufo's folder, " +
                   "which a drive's root doesn't have, so nothing was changed. Move Gufo into a folder (such as D:\\Gufo) and point Settings at it.";
        if (probe(parent) is { } err)
            return $"Gufo Manager can't make or rename folders in {parent}, the folder Gufo's folder is in:\n{err}\n\n" +
                   "An update puts the new version and a backup beside Gufo's folder, so nothing was downloaded or changed. " +
                   "If Gufo is in Program Files, move it to a folder you can write to, such as %LOCALAPPDATA%\\Programs\\Gufo, and point Settings at it.";
        return null;
    }

    /// <summary>Extracts a release ZIP into the staging folder.</summary>
    public async Task StageAsync(string zipPath, IProgress<double>? progress, CancellationToken ct)
    {
        if (Directory.Exists(StagingDir)) await DeleteDirectoryAsync(StagingDir).ConfigureAwait(false);
        Directory.CreateDirectory(StagingDir);
        var root = Path.GetFullPath(StagingDir) + Path.DirectorySeparatorChar;
        await Task.Run(() =>
        {
            using var zip = ZipFile.OpenRead(zipPath);
            long total = zip.Entries.Sum(e => e.Length), done = 0;
            // Releases may wrap everything in one top folder; unwrap it.
            var prefix = CommonTopFolder(zip.Entries.Select(e => e.FullName));
            foreach (var e in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                var rel = e.FullName;
                if (prefix is not null) rel = rel[prefix.Length..];
                if (rel.Length == 0) continue;
                var target = Path.GetFullPath(Path.Combine(StagingDir, rel));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"The ZIP contains an unsafe path: {e.FullName}");
                if (rel.EndsWith('/') || rel.EndsWith('\\')) { Directory.CreateDirectory(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                e.ExtractToFile(target, overwrite: true);
                done += e.Length;
                progress?.Report(total > 0 ? (double)done / total : 1);
            }
        }, ct).ConfigureAwait(false);
        if (!File.Exists(Path.Combine(StagingDir, "gufo.exe")))
            throw new InvalidDataException("The ZIP doesn't contain gufo.exe, so it isn't a Gufo Windows build.");
    }

    public static string? CommonTopFolder(IEnumerable<string> names)
    {
        string? top = null;
        foreach (var n in names)
        {
            var i = n.IndexOf('/');
            if (i < 0) return null; // a file at the top level
            var t = n[..(i + 1)];
            if (top is null) top = t;
            else if (!top.Equals(t, StringComparison.OrdinalIgnoreCase)) return null;
        }
        return top;
    }

    public Task<ValidationReport> ValidateStagedAsync(string? expectedVersion, CancellationToken ct) =>
        _validator.ValidateAsync(StagingDir, expectedVersion, ct);

    /// <summary>
    /// Swaps the staged version in. Every gufo process must be stopped first.
    /// Returns the backup of the old version (null on a fresh install).
    /// </summary>
    public async Task<BackupInfo?> ApplyStagedAsync(string? oldVersion, string? expectedVersion, IProgress<string>? log, CancellationToken ct)
    {
        if (!Directory.Exists(StagingDir)) throw new InvalidOperationException("Nothing is staged.");
        BackupInfo? backup = null;
        if (Directory.Exists(GufoDir))
        {
            Directory.CreateDirectory(BackupRoot);
            var now = DateTime.Now;
            var path = Path.Combine(BackupRoot, BackupName(oldVersion, now));
            log?.Report($"Moving the current version to {path}");
            await MoveAsync(GufoDir, path).ConfigureAwait(false);
            backup = new BackupInfo(path, oldVersion ?? "unknown", now);
        }
        try
        {
            log?.Report($"Moving the new version into {GufoDir}");
            await MoveAsync(StagingDir, GufoDir).ConfigureAwait(false);
            if (backup is not null) CarryOverUserFiles(backup.Path, GufoDir, log);
            log?.Report("Checking the new version in place");
            var report = await _validator.ValidateAsync(GufoDir, expectedVersion, ct).ConfigureAwait(false);
            // The checks catch a cancel as a failed check (0.65.3): say it was cancelled, not that the new version is bad.
            if (!report.Passed) ct.ThrowIfCancellationRequested();
            if (!report.Passed)
                throw new InvalidOperationException("The new version failed its checks in place: " +
                    string.Join("; ", report.Checks.Where(c => !c.Passed).Select(c => $"{c.Name}: {c.Detail}")));
        }
        catch (Exception e)
        {
            if (backup is not null)
            {
                log?.Report("Putting the previous version back");
                if (Directory.Exists(GufoDir)) await MoveAsync(GufoDir, StagingDir + ".failed-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)).ConfigureAwait(false);
                await MoveAsync(backup.Path, GufoDir).ConfigureAwait(false);
                if (e is OperationCanceledException) throw new UpdateUndoneException();
            }
            // A first install that failed or was cancelled leaves no unchecked Gufo behind (there was none before).
            else if (Directory.Exists(GufoDir) && !Directory.Exists(StagingDir)) await MoveAsync(GufoDir, StagingDir + ".failed-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)).ConfigureAwait(false);
            throw;
        }
        PruneBackups(_settings().KeepBackups, log);
        return backup;
    }

    /// <summary>Makes a backup the current version again; the current one becomes a backup.</summary>
    public async Task RollbackAsync(BackupInfo target, string? currentVersion, IProgress<string>? log, CancellationToken ct)
    {
        if (!File.Exists(Path.Combine(target.Path, "gufo.exe"))) throw new InvalidOperationException("That backup has no gufo.exe.");
        string? parked = null;
        if (Directory.Exists(GufoDir))
        {
            parked = Path.Combine(BackupRoot, BackupName(currentVersion, DateTime.Now));
            log?.Report($"Moving the current version to {parked}");
            await MoveAsync(GufoDir, parked).ConfigureAwait(false);
        }
        try
        {
            log?.Report($"Restoring {target.Version}");
            await MoveAsync(target.Path, GufoDir).ConfigureAwait(false);
            if (parked is not null) CarryOverUserFiles(parked, GufoDir, log);
        }
        catch
        {
            if (parked is not null && !Directory.Exists(GufoDir)) await MoveAsync(parked, GufoDir).ConfigureAwait(false);
            throw;
        }
    }

    public List<BackupInfo> ListBackups()
    {
        var list = new List<BackupInfo>();
        if (!Directory.Exists(BackupRoot)) return list;
        foreach (var d in new DirectoryInfo(BackupRoot).EnumerateDirectories())
        {
            if (!File.Exists(Path.Combine(d.FullName, "gufo.exe"))) continue;
            var (version, made) = ParseBackupName(d.Name);
            list.Add(new BackupInfo(d.FullName, version, made ?? d.CreationTime));
        }
        return list.OrderByDescending(b => b.Created).ThenByDescending(b => b.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// A backup folder's name: version and the time it was made. The time comes from the name,
    /// not the folder: a backup is a renamed Gufo folder, so its creation time is the old
    /// folder's, and NTFS file-system tunneling can give a folder renamed into a just-vacated
    /// name (Gufo, Gufo.staging) the creation time of the one that was there before.
    /// </summary>
    public static string BackupName(string? version, DateTime made) =>
        $"{SafeName(version ?? "unknown")}_{made:yyyyMMdd-HHmmss-fff}";

    /// <summary>Reads a backup folder name (with or without milliseconds); time is null if it has none.</summary>
    public static (string Version, DateTime? Made) ParseBackupName(string name)
    {
        var m = BackupNameRegex().Match(name);
        if (!m.Success) return (name, null);
        var stamp = m.Groups[2].Value;
        var fmt = stamp.Length > 15 ? "yyyyMMdd-HHmmss-fff" : "yyyyMMdd-HHmmss";
        return DateTime.TryParseExact(stamp, fmt, System.Globalization.CultureInfo.InvariantCulture,
                   System.Globalization.DateTimeStyles.AssumeLocal, out var t)
            ? (m.Groups[1].Value, t) : (m.Groups[1].Value, null);
    }

    public void PruneBackups(int keep, IProgress<string>? log = null)
    {
        foreach (var b in ListBackups().Skip(Math.Max(0, keep)))
        {
            try { log?.Report($"Deleting old backup {b.Path}"); Directory.Delete(b.Path, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log?.Report($"Couldn't delete {b.Path}: {e.Message}"); }
        }
    }

    /// <summary>
    /// Copies files the user added to the Gufo folder (scripts, notes) into the new version.
    /// Programs, libraries and the release's own folders are never carried over.
    /// </summary>
    public static List<string> CarryOverUserFiles(string fromDir, string toDir, IProgress<string>? log = null)
    {
        var copied = new List<string>();
        foreach (var entry in new DirectoryInfo(fromDir).EnumerateFileSystemInfos())
        {
            var dest = Path.Combine(toDir, entry.Name);
            if (File.Exists(dest) || Directory.Exists(dest)) continue;
            if (entry is FileInfo f)
            {
                var ext = f.Extension.ToLowerInvariant();
                if (ext is ".dll" or ".exe" or ".pdb" or ".sys") continue;
                f.CopyTo(dest);
            }
            else if (entry is DirectoryInfo d)
            {
                if (ReleaseDirs.Contains(d.Name)) continue;
                CopyDirectory(d.FullName, dest);
            }
            copied.Add(entry.Name);
            log?.Report($"Kept your file: {entry.Name}");
        }
        return copied;
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.EnumerateFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.EnumerateDirectories(from)) CopyDirectory(d, Path.Combine(to, Path.GetFileName(d)));
    }

    /// <summary>Renames a folder, retrying while something briefly holds a file in it.</summary>
    public static async Task MoveAsync(string from, string to)
    {
        Exception? last = null;
        for (int i = 0; i < 12; i++)
        {
            try { Directory.Move(from, to); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                last = e;
                await Task.Delay(500).ConfigureAwait(false);
            }
        }
        var hint = last is not null && Util.ErrorHints.IsAccessDenied(last)
            ? "\n\nIf nothing has it open: " + Util.ErrorHints.ControlledFolderAccess
            : "";
        throw new IOException(
            $"Couldn't move {from}. Something is still using it: an Explorer or terminal window open in that folder, " +
            $"the old PowerShell launcher, or a program started from it. Close it and try again. ({last?.Message}){hint}", last);
    }

    private static async Task DeleteDirectoryAsync(string dir)
    {
        for (int i = 0; i < 10; i++)
        {
            try { Directory.Delete(dir, recursive: true); return; }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && i < 9) { await Task.Delay(500).ConfigureAwait(false); }
        }
    }

    private static string SafeName(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '_' ? '-' : c));

    [GeneratedRegex(@"^(.+?)_(\d{8}-\d{6}(?:-\d{3})?)$")]
    private static partial Regex BackupNameRegex();
}

/// <summary>Runs a Gufo folder's own gufo.exe to check it works on this machine.</summary>
public sealed class GufoValidator : IGufoValidator
{
    private readonly Func<AppSettings> _settings;
    public GufoValidator(Func<AppSettings> settings) => _settings = settings;

    public async Task<ValidationReport> ValidateAsync(string gufoDir, string? expectedVersion, CancellationToken ct)
    {
        var exe = Path.Combine(gufoDir, "gufo.exe");
        var checks = new List<CheckResult>();
        if (!File.Exists(exe)) return new ValidationReport(null, new[] { new CheckResult("gufo.exe present", false, exe) });
        var cli = new GufoCli(_settings, exe);

        string? version = null;
        try
        {
            var v = await cli.GetVersionAsync(ct).ConfigureAwait(false);
            version = v?.Version;
            bool ok = v is not null && (expectedVersion is null || GufoCli.ParseVersionNumber(v.Version) == GufoCli.ParseVersionNumber(expectedVersion));
            checks.Add(new CheckResult("Runs and reports its version", ok,
                v is null ? "gufo --version failed" : $"{v.Version}{(expectedVersion is null || ok ? "" : $", expected {expectedVersion}")}"));
        }
        catch (Exception e) { checks.Add(new CheckResult("Runs and reports its version", false, e.Message)); }

        try
        {
            var cat = await cli.GetCatalogAsync(registry: false, ct).ConfigureAwait(false);
            var installed = cat?.Models.Count(m => m.IsInstalled) ?? 0;
            checks.Add(new CheckResult("Reads your models", cat is not null,
                cat is null ? "gufo model list --json didn't return a model list" : $"{cat.Models.Count} models known, {installed} installed"));
        }
        catch (Exception e) { checks.Add(new CheckResult("Reads your models", false, e.Message)); }

        try
        {
            var r = await cli.RunAsync(new[] { "serve", "llm", "--help" }, null, ct).ConfigureAwait(false);
            bool ok = r.Ok && r.Output.Contains("--model", StringComparison.Ordinal);
            checks.Add(new CheckResult("Text server options", ok, ok ? "gufo serve llm accepts --model" : "gufo serve llm --help failed"));
        }
        catch (Exception e) { checks.Add(new CheckResult("Text server options", false, e.Message)); }

        return new ValidationReport(version, checks);
    }
}
