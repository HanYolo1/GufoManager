using GufoManager.Core.Servers;

namespace GufoManager.Core.Settings;

/// <summary>A folder of Gufo Manager's own data that uninstalling may remove.</summary>
public sealed record OwnFolder(string What, string Path);

/// <summary>
/// Uninstall clean-up: Gufo Manager's own settings, logs, usage counts, speed history and prompt cache. Never the
/// models, hand-downloaded GGUF files, the Hugging Face cache, Gufo itself or its backups: a folder that is one of
/// those, or holds one, is only emptied of everything else.
/// </summary>
public static class OwnData
{
    public static IReadOnlyList<OwnFolder> Folders(SettingsStore store, AppSettings s)
    {
        var list = new List<OwnFolder>
        {
            new("Settings", Path.GetDirectoryName(store.FilePath)!),
            new("The server list for agent tools (servers.json)", Path.GetDirectoryName(store.ServersJsonPath)!),
            new("Logs, usage counts, speed history and model checks", store.Machine.AppData),
            new("Server logs", s.LogDir),
            new("Prompt cache", ServerManager.DiskCacheDirFor(new ServerProfile(), s)),
        };
        foreach (var p in s.Servers.Where(p => !string.IsNullOrWhiteSpace(p.DiskCacheDir)))
            list.Add(new("Prompt cache", p.DiskCacheDir.Trim()));
        // A test copy's settings folder is its test root, which holds the rest too: one entry is enough.
        return list.Where(f => !string.IsNullOrWhiteSpace(f.Path))
            .Select(f => f with { Path = Norm(f.Path) })
            .DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .Where(f => !list.Any(o => !Same(o.Path, f.Path) && IsInside(Norm(f.Path), Norm(o.Path))))
            .ToList();
    }

    /// <summary>Folders that are never removed: the models, GGUF files, Hugging Face cache, Gufo and its backups, and the user's own folders.</summary>
    public static IReadOnlyList<string> Protected(AppSettings s)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[]
        {
            s.ModelsDir, s.GgufDir, s.HfHome, s.GufoDir, s.BackupRoot, home,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(Norm).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The files that would be removed, and their total size.</summary>
    public static (int Files, long Bytes) Measure(IEnumerable<OwnFolder> folders, IReadOnlyList<string> keep)
    {
        int n = 0; long bytes = 0;
        foreach (var f in folders)
            foreach (var file in Removable(f.Path, keep))
            {
                n++;
                try { bytes += new FileInfo(file).Length; } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        return (n, bytes);
    }

    /// <summary>Removes the folders, leaving anything protected (and the folders on the way to it). Returns what couldn't be removed.</summary>
    public static IReadOnlyList<string> Remove(IEnumerable<OwnFolder> folders, IReadOnlyList<string> keep)
    {
        var failed = new List<string>();
        foreach (var f in folders) RemoveTree(Norm(f.Path), keep, failed);
        return failed;
    }

    private static void RemoveTree(string dir, IReadOnlyList<string> keep, List<string> failed)
    {
        if (!Directory.Exists(dir) || IsDriveRoot(dir)) return;
        if (keep.Any(k => Same(k, dir))) return;
        if (!keep.Any(k => IsInside(k, dir)))
        {
            try { Directory.Delete(dir, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed.Add(dir); }
            return;
        }
        // It holds something protected: remove everything else in it.
        foreach (var file in SafeFiles(dir))
            try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed.Add(file); }
        foreach (var sub in SafeDirs(dir)) RemoveTree(sub, keep, failed);
    }

    private static IEnumerable<string> Removable(string dir, IReadOnlyList<string> keep)
    {
        dir = Norm(dir);
        if (!Directory.Exists(dir) || IsDriveRoot(dir) || keep.Any(k => Same(k, dir))) yield break;
        foreach (var file in SafeFiles(dir)) yield return file;
        foreach (var sub in SafeDirs(dir))
            foreach (var f in Removable(sub, keep)) yield return f;
    }

    private static string[] SafeFiles(string dir) { try { return Directory.GetFiles(dir); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; } }
    private static string[] SafeDirs(string dir)
    {
        try { return Directory.GetDirectories(dir).Where(d => !new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint)).ToArray(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public static string Norm(string p) => Path.GetFullPath(p.Trim()).TrimEnd('\\', '/');
    private static bool Same(string a, string b) => string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase);
    /// <summary>Whether <paramref name="inner"/> is below <paramref name="outer"/>.</summary>
    public static bool IsInside(string inner, string outer) =>
        Norm(inner).StartsWith(Norm(outer) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    private static bool IsDriveRoot(string dir) => Path.GetPathRoot(dir) is { } r && Same(r, dir);
}
