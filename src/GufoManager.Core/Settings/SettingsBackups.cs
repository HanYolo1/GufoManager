using System.Globalization;
using System.Text.Json;

namespace GufoManager.Core.Settings;

/// <summary>A saved copy of Gufo Manager's own files: which version wrote them, when, and which files it holds.</summary>
public sealed record SettingsBackup(string Folder, string Version, DateTime Time, IReadOnlyList<string> Files, bool BeforeRestore)
{
    /// <summary>"0.14.0 · 7 Dec 2026 23:40 · settings, usage" (for the Settings page's list).</summary>
    public string Label
    {
        get
        {
            var what = Files.Where(f => f != KnownGood.InfoFile).Select(f => f switch
            {
                "settings.json" => "settings",
                "usage.json" => "usage",
                "servers-seen.json" => "servers seen",
                "checks.json" => "model checks",
                "speed-history.jsonl" => "speed history",
                _ => f,
            });
            var version = Version == SettingsBackups.Earlier ? "before 0.15.0" : Version;
            var why = BeforeRestore ? " (before a restore)" : "";
            return $"{version} · {Time.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture)} · {string.Join(", ", what)}{why}";
        }
    }

    /// <summary>The label, so lists and screen readers show it rather than the record's fields.</summary>
    public override string ToString() => Label;
}

/// <summary>
/// Copies of settings.json (servers, task profiles, options) and the app's own records (usage, servers seen, model
/// checks, speed history), taken on the first start of a new version before anything rewrites them, so an upgrade
/// can be undone. They go to &lt;app data&gt;\backups\&lt;version that wrote them&gt;-&lt;yyyyMMdd-HHmmss&gt;; the last
/// <see cref="Keep"/> are kept.
/// </summary>
public sealed class SettingsBackups
{
    /// <summary>The app's records that are copied with settings.json (in the app data folder).</summary>
    public static readonly string[] DataFiles = { "usage.json", "servers-seen.json", "checks.json", "speed-history.jsonl" };

    /// <summary>The version name for settings written before 0.15.0, which didn't record their version.</summary>
    public const string Earlier = "earlier";

    private const string RestoreSuffix = "-before-restore";

    public int Keep { get; init; } = 5;

    private readonly string _settingsFile;
    private readonly string _dataDir;

    public SettingsBackups(string settingsFile, string dataDir)
    {
        _settingsFile = settingsFile;
        _dataDir = dataDir;
    }

    public string Folder => Path.Combine(_dataDir, "backups");

    /// <summary>The version that last wrote settings.json (its LastVersion), <see cref="Earlier"/> for one without, null when it can't be read.</summary>
    public static string? WrittenBy(string settingsJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(settingsJson, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Name.Equals(nameof(AppSettings.LastVersion), StringComparison.OrdinalIgnoreCase))
                    return p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() is { Length: > 0 } v ? v : Earlier;
            return Earlier;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// On a start: when settings.json was written by another version (or before versions were recorded), copies it
    /// and the app's records into a new backup and returns it. Null when there's nothing to keep (a first start, the
    /// same version, or an unreadable settings.json, which <see cref="SettingsStore"/> keeps on its own).
    /// </summary>
    public SettingsBackup? BeforeUpgrade(string currentVersion, DateTime now)
    {
        if (!File.Exists(_settingsFile)) return null;
        var by = WrittenBy(File.ReadAllText(_settingsFile));
        if (by is null || by == currentVersion) return null;
        return Take(by, now, beforeRestore: false, prune: true);
    }

    private SettingsBackup Take(string version, DateTime now, bool beforeRestore, bool prune)
    {
        var name = $"{Safe(version)}-{now:yyyyMMdd-HHmmss}{(beforeRestore ? RestoreSuffix : "")}";
        var dir = Path.Combine(Folder, name);
        for (int i = 2; Directory.Exists(dir); i++) dir = Path.Combine(Folder, $"{name}-{i}");
        Directory.CreateDirectory(dir);
        var files = new List<string>();
        foreach (var (from, file) in Sources())
            if (File.Exists(from)) { File.Copy(from, Path.Combine(dir, file), overwrite: true); files.Add(file); }
        if (prune) Prune();
        return new SettingsBackup(dir, version, now, files, beforeRestore);
    }

    private IEnumerable<(string Path, string File)> Sources() =>
        new[] { (_settingsFile, "settings.json") }.Concat(DataFiles.Select(f => (Path.Combine(_dataDir, f), f)));

    private static string Safe(string version) => string.Concat(version.Select(c => char.IsLetterOrDigit(c) || c is '.' or '_' ? c : '_'));

    /// <summary>The backups, newest first.</summary>
    public IReadOnlyList<SettingsBackup> List()
    {
        if (!Directory.Exists(Folder)) return Array.Empty<SettingsBackup>();
        var list = new List<SettingsBackup>();
        foreach (var dir in Directory.GetDirectories(Folder))
            if (Parse(dir) is { } b) list.Add(b);
        return list.OrderByDescending(b => b.Time).ThenByDescending(b => b.Folder, StringComparer.Ordinal).ToList();
    }

    /// <summary>A backup folder's version and time from its name ("0.14.0-20261207-234012", "-before-restore" optional).</summary>
    public static SettingsBackup? Parse(string dir)
    {
        var name = Path.GetFileName(dir);
        bool beforeRestore = name.Contains(RestoreSuffix, StringComparison.Ordinal);
        var core = beforeRestore ? name[..name.IndexOf(RestoreSuffix, StringComparison.Ordinal)] : name;
        // version-yyyyMMdd-HHmmss: the time is the last 15 characters ("-2"... after it when two were taken in the same second)
        if (!TimeAtEnd(core, out var time))
        {
            int dash = core.LastIndexOf('-');
            if (dash < 0 || !core[(dash + 1)..].All(char.IsAsciiDigit) || !TimeAtEnd(core = core[..dash], out time)) return null;
        }
        var files = Directory.Exists(dir)
            ? Directory.GetFiles(dir).Select(Path.GetFileName).Where(f => f is not null).Select(f => f!).OrderBy(f => f == "settings.json" ? 0 : 1).ThenBy(f => f).ToList()
            : new List<string>();
        return new SettingsBackup(dir, core[..^16], time, files, beforeRestore);
    }

    private static bool TimeAtEnd(string core, out DateTime time)
    {
        time = default;
        return core.Length >= 17 && core[^16] == '-' &&
               DateTime.TryParseExact(core[^15..], "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }

    /// <summary>Removes all but the newest <see cref="Keep"/> backups.</summary>
    public void Prune()
    {
        foreach (var old in List().Skip(Keep))
            try { Directory.Delete(old.Folder, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Puts a backup's files back. The current files are copied into a new backup first ("before a restore"), and a
    /// record the backup doesn't hold is left as it is. Returns that copy of the current files.
    /// </summary>
    public SettingsBackup Restore(SettingsBackup backup, string currentVersion, DateTime now)
    {
        if (!File.Exists(Path.Combine(backup.Folder, "settings.json")))
            throw new InvalidDataException("The backup has no settings.json.");
        var before = Take(currentVersion, now, beforeRestore: true, prune: false);
        foreach (var (to, file) in Sources())
        {
            var from = Path.Combine(backup.Folder, file);
            if (!File.Exists(from)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to + ".tmp", overwrite: true);
            File.Move(to + ".tmp", to, overwrite: true);
        }
        Prune(); // after copying, so the backup being restored is never the one removed
        return before;
    }
}
