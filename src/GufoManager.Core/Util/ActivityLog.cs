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
