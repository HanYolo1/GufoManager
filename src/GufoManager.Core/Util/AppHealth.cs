namespace GufoManager.Core.Util;

/// <summary>
/// Notices when the previous run of the app ended without closing normally (ended from Task
/// Manager, a crash, power loss): a marker file exists while the app runs and is removed on a
/// normal exit.
/// </summary>
public sealed class RunMarker
{
    public string FilePath { get; }

    public RunMarker(string filePath) => FilePath = filePath;

    /// <summary>
    /// Marks this run as started. Returns when the previous run started if it never closed
    /// normally, else null.
    /// </summary>
    public DateTime? Begin(DateTime now)
    {
        DateTime? unclean = null;
        try
        {
            if (File.Exists(FilePath))
            {
                var text = File.ReadAllText(FilePath).Trim();
                unclean = DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var started) ? started : File.GetLastWriteTime(FilePath);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, now.ToString("o"));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return unclean;
    }

    /// <summary>Marks a normal exit.</summary>
    public void End()
    {
        try { File.Delete(FilePath); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Checks that the folders the app writes to can be written to.</summary>
public static class WriteCheck
{
    /// <summary>Creates the folder if needed and writes and deletes a small file. Returns the problem, or null.</summary>
    public static string? Probe(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, $".gufomanager-write-test-{Environment.ProcessId}.tmp");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException or ArgumentException)
        {
            return ErrorHints.Explain(e);
        }
    }

    /// <summary>
    /// 0.59.5: whether folders can be made, renamed and deleted in <paramref name="folder"/>: all a Gufo update does beside
    /// Gufo's folder. Not a file: on a drive's root (C:\Gufo's parent) Windows lets people make folders but not files,
    /// so a file test refused updates that would have worked. Returns the problem, or null.
    /// </summary>
    public static string? ProbeFolders(string folder)
    {
        var a = Path.Combine(folder, $".gufomanager-folder-test-{Environment.ProcessId}");
        var b = a + "-renamed";
        try
        {
            Directory.CreateDirectory(a);
            Directory.Move(a, b);
            Directory.Delete(b);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException or ArgumentException)
        {
            foreach (var d in new[] { a, b }) { try { if (Directory.Exists(d)) Directory.Delete(d); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { } }
            return ErrorHints.Explain(e);
        }
    }

    /// <summary>Probes each (description, folder) pair and describes the ones that failed, or returns null.</summary>
    public static string? Describe(IEnumerable<(string What, string Folder)> folders)
    {
        var problems = new List<string>();
        foreach (var (what, folder) in folders.DistinctBy(f => f.Folder, StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            if (Probe(folder) is { } err) problems.Add($"{what} ({folder}):\n{err}");
        }
        return problems.Count == 0 ? null : string.Join("\n\n", problems);
    }
}
