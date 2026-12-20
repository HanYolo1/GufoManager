using System.Text.Json;

namespace GufoManager.Core.Util;

/// <summary>One line of the activity timeline.</summary>
public sealed record ActivityEntry(DateTime Time, string Text, bool Problem = false)
{
    public string Line => $"{Time.ToString("d MMM HH:mm", CultureInfo.CurrentCulture)}  {(Problem ? "! " : "")}{Text}";
    [System.Text.Json.Serialization.JsonIgnore]
    public string When => Time.ToString("d MMM HH:mm", CultureInfo.CurrentCulture);
}

/// <summary>
/// The activity timeline: starts, stops, crashes, updates, profile switches, restores and apps connecting, one JSON
/// object per line in activity.jsonl. Kept short: past <see cref="Keep"/> entries the oldest are dropped. Not part of
/// the settings backups, so restoring one doesn't rewrite the history of what happened.
/// </summary>
/// <summary>
/// Ideas: "Since you last looked" at the top of the Activity page: how much happened since the page was last looked at,
/// and the problems among it (the newest three), so nothing that went wrong is missed in a long list.
/// </summary>
public static class ActivitySince
{
    /// <param name="newestFirst">The entries, newest first (as <see cref="ActivityLog.Recent"/> gives them).</param>
    /// <param name="since">When the page was last looked at; null the first time (nothing to say then).</param>
    public static (string Line, IReadOnlyList<string> Problems) Summary(IReadOnlyList<ActivityEntry> newestFirst, DateTime? since)
    {
        if (since is not { } t) return ("", Array.Empty<string>());
        var fresh = newestFirst.TakeWhile(e => e.Time > t).ToList();
        if (fresh.Count == 0) return ("", Array.Empty<string>());
        int problems = fresh.Count(e => e.Problem);
        var when = t.Date == DateTime.Today ? t.ToString("HH:mm", CultureInfo.CurrentCulture) : t.ToString("d MMM HH:mm", CultureInfo.CurrentCulture);
        var line = $"{fresh.Count} {(fresh.Count == 1 ? "entry" : "entries")} since {when}" +
                   (problems == 0 ? ", none of them a problem." : problems == 1 ? ", 1 of them a problem:" : $", {problems} of them problems:");
        var list = fresh.Where(e => e.Problem).Take(3).Select(e => $"{e.When}  {e.Text}").ToList();
        if (problems > 3) list.Add($"and {problems - 3} more (Problems shows them all)");
        return (line, list);
    }
}

public sealed class ActivityLog
{
    public const int Keep = 1000;
    private readonly object _lock = new();
    private int? _count;

    public string Path { get; }
    public event Action? Changed;

    public ActivityLog(string path) => Path = path;

    public void Record(string text, bool problem = false) => Record(new ActivityEntry(DateTime.Now, text, problem));

    public void Record(ActivityEntry e)
    {
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                File.AppendAllText(Path, JsonSerializer.Serialize(e) + "\n");
                _count = (_count ?? ReadAll().Count - 1) + 1;
                if (_count > Keep + Keep / 5)
                {
                    var keep = ReadAll().TakeLast(Keep).Select(x => JsonSerializer.Serialize(x));
                    AtomicFile.WriteAllText(Path, string.Join("\n", keep) + "\n");
                    _count = Keep;
                }
            }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return; }
        Changed?.Invoke();
    }

    /// <summary>Empties the timeline; returns what it held (oldest first), for Undo.</summary>
    public IReadOnlyList<ActivityEntry> Clear()
    {
        List<ActivityEntry> old;
        try
        {
            lock (_lock)
            {
                old = ReadAll();
                if (File.Exists(Path)) AtomicFile.WriteAllText(Path, "");
                _count = 0;
            }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return Array.Empty<ActivityEntry>(); }
        Changed?.Invoke();
        return old;
    }

    /// <summary>Undo of <see cref="Clear"/>: puts the old entries back before anything recorded since.</summary>
    public void Restore(IReadOnlyList<ActivityEntry> old)
    {
        if (old.Count == 0) return;
        try
        {
            lock (_lock)
            {
                var all = old.Concat(ReadAll()).TakeLast(Keep).ToList();
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                AtomicFile.WriteAllText(Path, string.Join("\n", all.Select(x => JsonSerializer.Serialize(x))) + "\n");
                _count = all.Count;
            }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return; }
        Changed?.Invoke();
    }

    /// <summary>The latest <paramref name="count"/> entries, newest first.</summary>
    public IReadOnlyList<ActivityEntry> Recent(int count)
    {
        lock (_lock) return ReadAll().TakeLast(count).Reverse().ToList();
    }

    private List<ActivityEntry> ReadAll()
    {
        var list = new List<ActivityEntry>();
        if (!File.Exists(Path)) return list;
        foreach (var line in File.ReadLines(Path))
        {
            if (line.Length == 0) continue;
            try { if (JsonSerializer.Deserialize<ActivityEntry>(line) is { } e) list.Add(e); }
            catch (JsonException) { }
        }
        return list;
    }
}
