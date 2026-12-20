using System.Text.Json;
using System.Text.RegularExpressions;
using GufoManager.Core.Gufo;

namespace GufoManager.Core.Models;

public sealed record DownloadState(
    string What, int Pid, double DoneBytes, double TotalBytes, DateTime Time,
    double BytesPerSecond, TimeSpan? Remaining)
{
    public bool Started => DoneBytes > 0;
    public bool Complete => TotalBytes > 0 && DoneBytes >= TotalBytes;
    public double Fraction => TotalBytes > 0 ? Math.Min(1.0, DoneBytes / TotalBytes) : 0;
}

/// <summary>
/// Progress of the model download gufo is running, whoever started it. gufo installs one
/// model at a time; while it does, &lt;models&gt;\downloads holds a preallocated .part file per
/// file and, once that file has started, a .progress file listing its finished chunks.
/// Finished files leave the folder, so progress counts what is still to fetch.
/// </summary>
public sealed partial class DownloadMonitor
{
    private readonly List<(DateTime T, double Done)> _samples = new();
    private string? _key;

    public TimeSpan SpeedWindow { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Bytes fetched and bytes in all for the files in a downloads folder.</summary>
    public static (double Remaining, double PartBytes) ReadFolder(string downloadsDir)
    {
        double parts = 0, left = 0;
        if (!Directory.Exists(downloadsDir)) return (0, 0);
        foreach (var f in new DirectoryInfo(downloadsDir).EnumerateFiles("*.part"))
        {
            double size;
            try { size = f.Length; } catch (IOException) { continue; }
            parts += size;
            double got = 0;
            var prog = Path.Combine(downloadsDir, Path.GetFileNameWithoutExtension(f.Name) + ".progress");
            if (File.Exists(prog))
            {
                try
                {
                    using var fs = new FileStream(prog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var doc = JsonDocument.Parse(fs);
                    var r = doc.RootElement;
                    double chunk = r.GetProperty("chunk").GetDouble();
                    int chunks = r.GetProperty("done").GetArrayLength();
                    got = Math.Min(size, chunks * chunk);
                }
                catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or InvalidOperationException) { }
            }
            left += size - got;
        }
        return (left, parts);
    }

    /// <summary>0.63.0: the partly downloaded files in a downloads folder (.part and .progress).</summary>
    public static IReadOnlyList<FileInfo> PartialFiles(string downloadsDir) =>
        !Directory.Exists(downloadsDir) ? Array.Empty<FileInfo>()
        : new DirectoryInfo(downloadsDir).EnumerateFiles("*.part").Concat(new DirectoryInfo(downloadsDir).EnumerateFiles("*.progress")).ToList();

    /// <summary>0.65.0: the partial files there now and when each was last written, taken when a download starts.</summary>
    public static IReadOnlyDictionary<string, DateTime> Snapshot(string downloadsDir)
    {
        var d = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in PartialFiles(downloadsDir))
            try { d[f.Name] = f.LastWriteTimeUtc; } catch (IOException) { }
        return d;
    }

    /// <summary>
    /// 0.65.0: the partial files one download wrote: those not in the snapshot taken when it started, or written since
    /// (their write time changed). Partial files other models kept from earlier aren't touched by gufo while it fetches
    /// this one, so they stay, however recently they were written. No clock is compared, so a network drive's clock
    /// doesn't matter. A .part and its .progress go together.
    /// </summary>
    public static IReadOnlyList<FileInfo> PartialFilesChanged(string downloadsDir, IReadOnlyDictionary<string, DateTime> before)
    {
        var all = PartialFiles(downloadsDir);
        bool Changed(FileInfo f)
        {
            try { f.Refresh(); return !before.TryGetValue(f.Name, out var t) || f.LastWriteTimeUtc != t; }
            catch (IOException) { return false; }
        }
        var stems = all.Where(Changed).Select(f => Path.GetFileNameWithoutExtension(f.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return all.Where(f => stems.Contains(Path.GetFileNameWithoutExtension(f.Name))).ToList();
    }

    /// <summary>Total size of the files; ones that can't be read count as 0.</summary>
    public static long SizeOf(IEnumerable<FileInfo> files) => files.Sum(f => { try { f.Refresh(); return f.Exists ? f.Length : 0L; } catch (IOException) { return 0L; } });

    /// <summary>
    /// 0.63.0: deletes the given partial files after a cancelled download, trying the ones still locked again each
    /// round while the stopped process lets go of them (all of them together, so the wait is at most tries x waitMs).
    /// Only .part and .progress files; anything else in the list is left alone.
    /// </summary>
    public static (int Deleted, long Bytes, List<string> Failed) DeletePartial(IEnumerable<FileInfo> files, int tries = 10, int waitMs = 500)
    {
        int deleted = 0; long bytes = 0;
        var left = files.Where(f => f.Extension.Equals(".part", StringComparison.OrdinalIgnoreCase) || f.Extension.Equals(".progress", StringComparison.OrdinalIgnoreCase)).ToList();
        for (int round = 1; left.Count > 0; round++)
        {
            var still = new List<FileInfo>();
            foreach (var f in left)
            {
                long size = 0;
                try { f.Refresh(); if (!f.Exists) continue; size = f.Length; } catch (IOException) { }
                try { f.Delete(); deleted++; bytes += size; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { still.Add(f); }
            }
            left = still;
            if (left.Count == 0 || round >= tries) break;
            Thread.Sleep(waitMs);
        }
        return (deleted, bytes, left.Select(f => f.Name).ToList());
    }

    /// <summary>
    /// 0.63.0: whether the process seen now is still the download Cancel was asked to stop: same pid and start time,
    /// gufo, and installing the same model. Pids are reused, so any difference means that download already ended.
    /// </summary>
    public static bool SameDownload(GufoProcess? now, int pid, DateTime? startedAt, string what) =>
        now is { IsGufo: true } && now.Pid == pid && startedAt is not null && now.StartedAt == startedAt
        && ParseInstallTarget(now.CommandLine) == what;

    /// <summary>Which model a `gufo model install|update` command line works on; null if it isn't one.</summary>
    public static string? ParseInstallTarget(string commandLine)
    {
        var m = InstallRegex().Match(commandLine);
        if (!m.Success) return null;
        return m.Groups[2].Success ? m.Groups[2].Value : "models";
    }

    /// <summary>
    /// The size key for a download: the model id, plus "+role" for each `--component ROLE`
    /// (roles sorted), so adding one part to an installed model is measured against that part's size.
    /// </summary>
    public static string SizeKey(string commandLine, string what)
    {
        var roles = ComponentRegex().Matches(commandLine).Select(m => m.Groups[1].Value.ToLowerInvariant()).Distinct().Order().ToList();
        return roles.Count == 0 ? what : what + "+" + string.Join("+", roles);
    }

    /// <param name="catalogBytes">Download size per <see cref="SizeKey"/>, to report against the full size.</param>
    public DownloadState? Poll(string modelsDir, IReadOnlyList<GufoProcess> processes, IReadOnlyDictionary<string, long> catalogBytes, DateTime? now = null)
    {
        var t = now ?? DateTime.UtcNow;
        GufoProcess? proc = null; string? what = null;
        foreach (var p in processes)
        {
            if (!p.IsGufo) continue;
            what = ParseInstallTarget(p.CommandLine);
            if (what is not null) { proc = p; break; }
        }
        if (proc is null || what is null) { _samples.Clear(); _key = null; return null; }

        var (left, parts) = ReadFolder(Path.Combine(modelsDir, "downloads"));
        double total = parts;
        if (catalogBytes.TryGetValue(SizeKey(proc.CommandLine, what), out var cat) && cat >= parts) total = cat;
        double done = parts > 0 ? total - left : 0;

        var key = $"{proc.Pid}:{what}";
        if (key != _key) { _samples.Clear(); _key = key; }
        _samples.Add((t, done));
        while (_samples.Count > 2 && t - _samples[0].T > SpeedWindow) _samples.RemoveAt(0);

        // gufo writes its progress files in bursts; measure over the window, not tick to tick.
        double speed = 0;
        var first = _samples[0];
        var secs = (t - first.T).TotalSeconds;
        if (secs >= 4 && first.Done > 0 && done > first.Done) speed = (done - first.Done) / secs;
        TimeSpan? remaining = speed > 0 && total > done ? TimeSpan.FromSeconds((total - done) / speed) : null;
        return new DownloadState(what, proc.Pid, done, total, t, speed, remaining);
    }

    [GeneratedRegex(@"\smodel\s+(install|update)\b(?:\s+(?!--)(\S+))?")]
    private static partial Regex InstallRegex();

    [GeneratedRegex(@"--component[\s=]+(\S+)")]
    private static partial Regex ComponentRegex();
}
