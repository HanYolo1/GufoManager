using GufoManager.Core.Updates;

namespace GufoManager.Core.Util;

/// <summary>Something the disk clean-up can delete: a file or a folder, its size, and what it is.</summary>
/// <param name="SameAs">0.51.0: for a duplicate model file, the copy that's kept; it's compared in full before this one is deleted.</param>
public sealed record CleanupItem(string Group, string Label, string Path, long Bytes, string Note = "", string? SameAs = null);

/// <summary>
/// The disk clean-up helper's list. Only things Gufo Manager or Gufo can do without: old Gufo backups, downloaded
/// release files, Gufo's unfinished model downloads (only while no download runs), Hugging Face cache entries, and
/// prompt caches of servers that aren't running. Installed models are never in it. Nothing is deleted here.
/// </summary>
public static class DiskCleanup
{
    public const string Backups = "Old Gufo versions";
    public const string Downloads = "Downloaded release files";
    public const string Unfinished = "Unfinished model downloads";
    public const string HfCache = "Hugging Face cache";
    public const string PromptCache = "Prompt caches";
    public const string Duplicates = "Duplicate model files";
    public const string Retired = "Old Experimental downloads";

    /// <summary>
    /// 0.55.0: models an older Gufo Manager downloaded from its Experimental list, now that Gufo's catalog has its own
    /// build. Left out while a server is set up with one of its files: its card offers Gufo's build first.
    /// </summary>
    public static IEnumerable<CleanupItem> RetiredDownloads(string ggufDir, IEnumerable<string> serverModels) =>
        Models.RetiredDownloads.All
            .Where(m => Models.RetiredDownloads.OnDisk(m, ggufDir))
            .Where(m => !serverModels.Any(s => Models.RetiredDownloads.ForFileName(s) == m))
            .Select(m => new CleanupItem(Retired, m.Name, m.Dir(ggufDir), Size(m.Dir(ggufDir)),
                $"Downloaded by an older Gufo Manager; Gufo's catalog has its own build, {m.SupersededBy}, on the Models page. No server uses these files"));

    /// <summary>0.51.0: the extra copies of model files found in more than one place; the kept copy is never listed.</summary>
    public static IEnumerable<CleanupItem> DuplicateModels(IEnumerable<Models.DuplicateGroup> groups) =>
        groups.SelectMany(g => g.Extra.Select(c => new CleanupItem(Duplicates, $"{g.Name} in {c.Where}", c.Path, c.Bytes,
            $"The same file is kept in {g.Kept.Where} ({g.Kept.Path}). Apps that use this copy (such as {c.Where}) no longer list it",
            g.Kept.Path)));

    public static IEnumerable<CleanupItem> GufoBackups(IEnumerable<BackupInfo> backups) =>
        backups.Select(b => new CleanupItem(Backups, $"Gufo {b.Version} (saved {b.Created.ToString("d MMM yyyy", CultureInfo.CurrentCulture)})",
            b.Path, Size(b.Path), "Rolling back to this version won't be possible any more"));

    /// <summary>Gufo releases and Gufo Manager setups downloaded for updates, except <paramref name="keep"/> (one being installed).</summary>
    public static IEnumerable<CleanupItem> DownloadedReleases(string dir, string? keep = null) =>
        Entries(dir).Where(p => keep is null || !SamePath(p, keep))
            .Select(p => new CleanupItem(Downloads, System.IO.Path.GetFileName(p), p, Size(p), "Downloaded again if needed"));

    /// <summary>The partial files in Gufo's models\downloads folder. Offered only while no model download runs.</summary>
    public static IEnumerable<CleanupItem> UnfinishedDownloads(string modelsDir, bool downloadRunning) =>
        downloadRunning ? Enumerable.Empty<CleanupItem>()
            : Entries(System.IO.Path.Combine(modelsDir, "downloads"))
                .Select(p => new CleanupItem(Unfinished, System.IO.Path.GetFileName(p), p, Size(p), "A download started again starts from the beginning"));

    /// <summary>Models in the Hugging Face cache (hub\models--owner--name). Gufo keeps its own copies in the models folder.</summary>
    public static IEnumerable<CleanupItem> HuggingFaceCache(string hfHome) =>
        Entries(System.IO.Path.Combine(hfHome, "hub"))
            .Where(p => System.IO.Path.GetFileName(p).StartsWith("models--", StringComparison.Ordinal) && Directory.Exists(p))
            .Select(p => new CleanupItem(HfCache, System.IO.Path.GetFileName(p)["models--".Length..].Replace("--", "/", StringComparison.Ordinal), p, Size(p),
                "Shared with other apps that use Hugging Face; they download it again when needed"));

    /// <summary>Prompt-cache folders; a folder a running server uses is left out.</summary>
    public static IEnumerable<CleanupItem> PromptCaches(IEnumerable<(string Dir, bool InUse)> dirs) =>
        dirs.GroupBy(d => System.IO.Path.GetFullPath(d.Dir).TrimEnd('\\'), StringComparer.OrdinalIgnoreCase)
            .Where(g => !g.Any(d => d.InUse) && Directory.Exists(g.Key))
            .Select(g => new CleanupItem(PromptCache, g.Key, g.Key, Size(g.Key), "Rebuilt as the server answers again"))
            .Where(i => i.Bytes > 0);

    /// <summary>Deletes one item; returns an error message, or null when it's gone.</summary>
    public static string? Delete(CleanupItem item)
    {
        // A duplicate goes only if it's still byte for byte the same as the copy that's kept.
        if (item.SameAs is { } kept && !Models.DuplicateModels.SameBytes(item.Path, kept))
            return $"{item.Label}: not deleted, because it no longer matches {kept} byte for byte (or one of them can't be read)";
        try
        {
            if (Directory.Exists(item.Path)) Directory.Delete(item.Path, recursive: true);
            else if (File.Exists(item.Path)) File.Delete(item.Path);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"{item.Label}: {e.Message}"; }
    }

    public static long Size(string path)
    {
        try
        {
            if (File.Exists(path)) return new FileInfo(path).Length;
            if (!Directory.Exists(path)) return 0;
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            return new DirectoryInfo(path).EnumerateFiles("*", opts).Sum(f => f.Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static IEnumerable<string> Entries(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return Enumerable.Empty<string>();
        try { return Directory.EnumerateFileSystemEntries(dir).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Enumerable.Empty<string>(); }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(System.IO.Path.GetFullPath(a).TrimEnd('\\'), System.IO.Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}
