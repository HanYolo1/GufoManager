using System.Globalization;
using GufoManager.Core.Gufo;

namespace GufoManager.Core.Settings;

/// <summary>One Gufo model that was installed on the PC a settings file came from, with its optional parts.</summary>
public sealed record MovedModel(string Id, List<string> Parts);

/// <summary>
/// 0.42.0: what a saved settings file says about the PC it came from, so another PC can be set up from it:
/// which PC, when, and which Gufo models it had.
/// </summary>
public sealed class MoveInfo
{
    public string Machine { get; set; } = "";
    public DateTime Saved { get; set; }
    public string AppVersion { get; set; } = "";
    public List<MovedModel> Models { get; set; } = new();

    /// <summary>"Saved on DESKTOP-1 on 14 Dec 2026 at 09:30 (Gufo Manager 0.42.0)".</summary>
    public string Describe() =>
        $"Saved on {(Machine.Length > 0 ? Machine : "another PC")} on {Saved.ToString("d MMM yyyy", CultureInfo.InvariantCulture)} at " +
        $"{Saved.ToString("HH:mm", CultureInfo.InvariantCulture)}" + (AppVersion.Length > 0 ? $" (Gufo Manager {AppVersion})" : "");
}

/// <summary>A folder in the file that isn't on this PC; this PC's own folder is used instead.</summary>
public sealed record MoveFolder(string Name, string FromFile, string Here);

/// <summary>A model the other PC had and this one hasn't: what it takes to download it.</summary>
public sealed record MoveModel(string Id, List<string> Parts, long Bytes, bool CanGet, string Note);

/// <summary>
/// 0.42.0, "Moving to a new PC": the steps between reading a saved settings file and using it on this PC.
/// Folders the file names but this PC hasn't keep this PC's own; the user's own models and engines are looked
/// for again by file name; the other PC's Gufo models are offered for download. Nothing here touches the disk
/// except through the functions passed in, so it can be tested.
/// </summary>
public static class SettingsMove
{
    /// <summary>What to put in a saved file about this PC: its name, the time and the installed Gufo models.</summary>
    public static MoveInfo Describe(string machine, DateTime now, string appVersion, InstalledManifest? manifest, ModelCatalog? catalog) => new()
    {
        Machine = machine,
        Saved = now,
        AppVersion = appVersion,
        Models = (manifest?.Models ?? new()).Select(m =>
        {
            var optional = catalog?.Find(m.Id)?.OptionalComponents.Select(c => c.Role).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var parts = optional is null ? new List<string>()
                : m.Components.Select(c => c.Role).Where(optional.Contains).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(r => r, StringComparer.Ordinal).ToList();
            return new MovedModel(m.Id, parts);
        }).OrderBy(m => m.Id, StringComparer.Ordinal).ToList(),
    };

    private static IEnumerable<(string Name, Func<AppSettings, string?> Get, Action<AppSettings, string> Set, bool IsGufo)> Folders()
    {
        yield return ("Gufo folder", s => s.GufoDir, (s, v) => s.GufoDir = v, true);
        yield return ("Models folder", s => s.ModelsDir, (s, v) => s.ModelsDir = v, false);
        yield return ("GGUF folder", s => s.GgufDir, (s, v) => s.GgufDir = v, false);
        yield return ("Hugging Face cache", s => s.HfHome, (s, v) => s.HfHome = v, false);
        yield return ("Log folder", s => s.LogDir, (s, v) => s.LogDir = v, false);
        yield return ("Prompt cache folder", s => s.CacheDir, (s, v) => s.CacheDir = v.Length == 0 ? null : v, false);
    }

    /// <summary>
    /// The folders in the file that aren't on this PC (for the Gufo folder: no gufo.exe in it). Those keep this
    /// PC's own folder; a folder that's the same as here, or that exists, isn't listed.
    /// </summary>
    public static List<MoveFolder> MissingFolders(AppSettings current, AppSettings imported, Func<string, bool> dirExists, Func<string, bool> fileExists)
    {
        var list = new List<MoveFolder>();
        foreach (var (name, get, _, isGufo) in Folders())
        {
            var from = get(imported); var here = get(current) ?? "";
            if (string.IsNullOrWhiteSpace(from) || string.Equals(Norm(from), Norm(here), StringComparison.OrdinalIgnoreCase)) continue;
            var there = isGufo ? fileExists(Path.Combine(from, "gufo.exe")) : dirExists(from);
            if (!there) list.Add(new MoveFolder(name, from, here));
        }
        return list;
    }

    /// <summary>Puts the chosen folder into the imported settings (this PC's own, or one the user picked).</summary>
    public static void SetFolder(AppSettings imported, string name, string folder)
    {
        foreach (var (n, _, set, _) in Folders())
            if (n == name) { set(imported, folder); return; }
        throw new ArgumentException("No such folder: " + name, nameof(name));
    }

    /// <summary>
    /// The other PC's Gufo models that aren't installed here, with their size and whether they can be downloaded
    /// now (from this PC's Gufo catalog; with no catalog, e.g. Gufo not set up yet, none can).
    /// </summary>
    public static List<MoveModel> ModelsToGet(MoveInfo? from, InstalledManifest? here, ModelCatalog? catalog)
    {
        var list = new List<MoveModel>();
        foreach (var m in from?.Models ?? new())
        {
            if (here?.Find(m.Id) is not null) continue;
            var c = catalog?.Find(m.Id);
            var parts = c is null ? m.Parts : m.Parts.Where(p => c.OptionalComponents.Any(o => o.Role.Equals(p, StringComparison.OrdinalIgnoreCase))).ToList();
            long bytes = c is null ? 0 : c.DefaultBytes + c.OptionalComponents.Where(o => parts.Contains(o.Role, StringComparer.OrdinalIgnoreCase)).Sum(o => o.Bytes);
            var note = catalog is null ? "Set up Gufo first, then download it on the Models page."
                : c is null ? "Not in this Gufo's model list."
                : c.NeedsExtension ? "Needs its Gufo extension first (Models page)."
                : !c.CanDownload ? "Gufo can't download it." : "";
            list.Add(new MoveModel(m.Id, parts, bytes, note.Length == 0, note));
        }
        return list;
    }

    /// <summary>
    /// Looks again for the user's own models' files (and drafter and vision files) that aren't where the other PC
    /// kept them, by file name in the given folders. Returns how many were found.
    /// </summary>
    public static int Relink(AppSettings imported, IEnumerable<string> folders, Func<string, bool> fileExists, Func<string, string, string?> find)
    {
        var dirs = folders.Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        int found = 0;
        string Fix(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || fileExists(path)) return path;
            var name = Path.GetFileName(path);
            foreach (var d in dirs)
                if (find(d, name) is { } hit) { found++; return hit; }
            return path;
        }
        foreach (var m in imported.OwnModels)
        {
            m.Path = Fix(m.Path);
            m.Drafter = Fix(m.Drafter);
            m.Mmproj = Fix(m.Mmproj);
        }
        return found;
    }

    /// <summary>What still needs the user after the move: own models and engines whose files aren't on this PC.</summary>
    public static List<string> StillMissing(AppSettings imported, Func<string, bool> fileExists)
    {
        var list = new List<string>();
        foreach (var m in imported.OwnModels.Where(m => !string.IsNullOrWhiteSpace(m.Path) && !fileExists(m.Path)))
            list.Add($"Your model {(m.Name.Length > 0 ? m.Name : Path.GetFileNameWithoutExtension(m.Path))} isn't on this PC ({m.Path}). Copy it here, then add it again on Models, Bring your own model.");
        foreach (var e in imported.Engines.Where(e => !string.IsNullOrWhiteSpace(e.Exe) && !fileExists(e.Exe)))
            list.Add($"Engine {e.Name}: {e.Exe} isn't on this PC. Install it, then pick its program on Settings, Other engines.");
        return list;
    }

    /// <summary>Finds a file by name in a folder or up to three folders down; null when it isn't there.</summary>
    public static string? FindFile(string folder, string name)
    {
        try
        {
            if (!Directory.Exists(folder)) return null;
            return Directory.EnumerateFiles(folder, name, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).FirstOrDefault();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private static string Norm(string p) => p.Trim().TrimEnd('\\', '/');
}
