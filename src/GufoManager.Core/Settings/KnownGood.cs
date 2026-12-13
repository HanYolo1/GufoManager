using System.Globalization;
using System.Text.Json;
using GufoManager.Core.Gufo;

namespace GufoManager.Core.Settings;

/// <summary>One installed model as it was when the setup was marked known good: its id and its files' revisions.</summary>
public sealed record KnownGoodModel(string Id, string Files);

/// <summary>What a known-good setup holds besides settings.json: when, which versions, which model files.</summary>
public sealed class KnownGoodInfo
{
    public DateTime Time { get; set; }
    public string AppVersion { get; set; } = "";
    public string? GufoVersion { get; set; }
    public List<KnownGoodModel> Models { get; set; } = new();

    /// <summary>"13 Dec 2026 14:02 · Gufo 0.41.0 · 3 servers · 8 models".</summary>
    public string Describe(int servers) =>
        $"{Time.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture)} · Gufo {GufoVersion ?? "not found"} · " +
        $"{servers} {(servers == 1 ? "server" : "servers")} · {Models.Count} {(Models.Count == 1 ? "model" : "models")}";
}

/// <summary>
/// 0.35.0: the known-good setup, one saved state to come back to after a change goes wrong: the settings (servers,
/// options, profiles), the Gufo version and the installed models' files. It's kept in &lt;app data&gt;\known-good\
/// &lt;version&gt;-&lt;yyyyMMdd-HHmmss&gt; (the same folder naming as <see cref="SettingsBackups"/>, so its
/// settings.json goes back through the same restore); marking a new one replaces it.
/// </summary>
public sealed class KnownGood
{
    public const string InfoFile = "known-good.json";

    public string Folder { get; }

    public KnownGood(string dataDir) => Folder = Path.Combine(dataDir, "known-good");

    /// <summary>The saved setup's folder, or null when none was marked.</summary>
    public string? Current =>
        Directory.Exists(Folder)
            ? Directory.GetDirectories(Folder)
                .Where(d => File.Exists(Path.Combine(d, "settings.json")) && File.Exists(Path.Combine(d, InfoFile)))
                .OrderByDescending(d => d, StringComparer.Ordinal).FirstOrDefault()
            : null;

    /// <summary>The saved setup: its details and its settings, or null when there's none or it can't be read.</summary>
    public (KnownGoodInfo Info, AppSettings Settings, string Folder)? Load()
    {
        if (Current is not { } dir) return null;
        try
        {
            var info = JsonSerializer.Deserialize<KnownGoodInfo>(File.ReadAllText(Path.Combine(dir, InfoFile)), SettingsStore.Json);
            var settings = SettingsHistory.Read(File.ReadAllText(Path.Combine(dir, "settings.json")));
            return info is null || settings is null ? null : (info, settings, dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Saves the setup as it is now, replacing the one marked before.</summary>
    public string Mark(AppSettings settings, string appVersion, string? gufoVersion, IEnumerable<KnownGoodModel> models, DateTime now)
    {
        Directory.CreateDirectory(Folder);
        var safe = string.Concat(appVersion.Select(c => char.IsLetterOrDigit(c) || c is '.' or '_' ? c : '_'));
        var dir = Path.Combine(Folder, $"{safe}-{now:yyyyMMdd-HHmmss}");
        Directory.CreateDirectory(dir);
        var info = new KnownGoodInfo { Time = now, AppVersion = appVersion, GufoVersion = gufoVersion, Models = models.ToList() };
        Util.AtomicFile.WriteAllText(Path.Combine(dir, "settings.json"), JsonSerializer.Serialize(settings, SettingsStore.Json));
        Util.AtomicFile.WriteAllText(Path.Combine(dir, InfoFile), JsonSerializer.Serialize(info, SettingsStore.Json));
        foreach (var old in Directory.GetDirectories(Folder).Where(d => !string.Equals(d, dir, StringComparison.OrdinalIgnoreCase)))
            try { Directory.Delete(old, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return dir;
    }

    /// <summary>The installed models and their files' revisions, from Gufo's manifest in the models folder.</summary>
    public static List<KnownGoodModel> ModelsNow(string modelsDir) =>
        InstalledManifest.Load(modelsDir)?.Models
            .Select(m => new KnownGoodModel(m.Id, string.Join(" ", m.Components.OrderBy(c => c.Role, StringComparer.Ordinal)
                .Select(c => $"{c.Role}={c.Revision ?? "?"}"))))
            .OrderBy(m => m.Id, StringComparer.Ordinal).ToList()
        ?? new List<KnownGoodModel>();

    /// <summary>
    /// How the models differ from the known-good ones, in words. Gufo keeps only each model's current files, so these
    /// can't be put back; the list says what to look at.
    /// </summary>
    public static List<string> ModelDifferences(IReadOnlyList<KnownGoodModel> then, IReadOnlyList<KnownGoodModel> now)
    {
        var d = new List<string>();
        var current = now.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First());
        foreach (var m in then)
        {
            if (!current.TryGetValue(m.Id, out var n)) d.Add($"{m.Id} was removed since");
            else if (n.Files != m.Files) d.Add($"{m.Id} has other files now (updated or downloaded again)");
        }
        foreach (var n in now)
            if (!then.Any(m => m.Id == n.Id)) d.Add($"{n.Id} was added since");
        return d;
    }
}
