using System.Collections.Concurrent;
using System.Text.Json;
using GufoManager.Core.Gufo;

namespace GufoManager.Core.Servers;

/// <summary>What Gufo Manager saw about a server's start: the program that started it and that program's own starter.</summary>
public sealed record SeenServer(int Pid, DateTime StartedAt, string? Parent, string? GrandParent, DateTime SeenAt);

/// <summary>
/// "Started by": Windows doesn't remember which program started a process once that program exits,
/// so the first time Gufo Manager sees a server started elsewhere it looks up the parent and
/// grandparent right away and keeps them in servers-seen.json (keyed by pid and start time, since
/// pids are reused). A server whose starter had already exited stays "started outside Gufo Manager".
/// </summary>
public sealed class ServerOrigins
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    /// <summary>Programs that only pass a start along; the program behind them is the real starter.</summary>
    private static readonly HashSet<string> Relays = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd.exe", "powershell.exe", "pwsh.exe", "conhost.exe", "bash.exe", "sh.exe", "wsl.exe",
        "wscript.exe", "cscript.exe", "OpenConsole.exe", "WindowsTerminal.exe", "start.exe",
    };

    private readonly Dictionary<string, SeenServer> _seen = new();
    /// <summary>Starters read the moment a gufo.exe started (see <see cref="Seen"/>), waiting for the next <see cref="Update"/>.</summary>
    private readonly ConcurrentDictionary<string, (ProcessInfo? Parent, ProcessInfo? Grand, DateTime At)> _early = new();

    /// <summary>
    /// Called from <see cref="GufoStartWatcher"/> right after a gufo.exe starts, with its parent and
    /// grandparent read at once (while they may still run). Thread-safe; used by the next Update.
    /// </summary>
    public void Seen(GufoProcess p, ProcessInfo? parent, ProcessInfo? grand, DateTime now)
    {
        if (p.StartedAt is { } t) _early[Key(p.Pid, t)] = (parent, grand, now);
    }
    public string FilePath { get; }

    public ServerOrigins(string filePath)
    {
        FilePath = filePath;
        try
        {
            if (File.Exists(filePath) && JsonSerializer.Deserialize<List<SeenServer>>(File.ReadAllText(filePath)) is { } list)
                foreach (var s in list) _seen[Key(s.Pid, s.StartedAt)] = s;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }

    public IReadOnlyCollection<SeenServer> All => _seen.Values;

    /// <summary>Pid plus start time to the millisecond (UTC), so a reload from JSON matches exactly.</summary>
    private static string Key(int pid, DateTime started) => $"{pid}@{started.ToUniversalTime().Ticks / TimeSpan.TicksPerMillisecond}";

    /// <summary>
    /// Records the starters of servers not seen before and forgets servers that are gone; saves when
    /// something changed. <paramref name="info"/> looks up a process (null when it has exited).
    /// </summary>
    public bool Update(IEnumerable<GufoProcess> servers, Func<int, ProcessInfo?> info, DateTime now, Func<int, bool>? alive = null)
    {
        alive ??= GufoProcesses.IsAlive;
        var changed = false;
        var live = new HashSet<string>();
        foreach (var p in servers)
        {
            if (p.StartedAt is not { } started) continue;
            var key = Key(p.Pid, started);
            live.Add(key);
            if (_seen.ContainsKey(key)) continue;
            ProcessInfo? parent, grand;
            var seenAt = now;
            if (_early.TryRemove(key, out var e) && e.Parent is not null)
            {
                (parent, grand, seenAt) = (e.Parent, e.Grand, e.At);
            }
            else
            {
                parent = info(p.ParentPid);
                grand = parent is null ? null : info(parent.ParentPid);
            }
            parent = StartedBefore(parent, started);
            grand = parent is null ? null : StartedBefore(grand, parent.StartedAt ?? started);
            _seen[key] = new SeenServer(p.Pid, started, parent?.Name, grand?.Name, seenAt);
            changed = true;
        }
        // Forget servers that are gone. A pid that is still in use (by this server, or reused) is kept:
        // an empty process list can also mean Windows didn't answer.
        foreach (var (key, s) in _seen.ToList())
            if (!live.Contains(key) && !alive(s.Pid)) { _seen.Remove(key); changed = true; }
        // Early sightings of servers this list never gets (Gufo Manager's own) are dropped after a while.
        foreach (var (key, e) in _early)
            if (now - e.At > TimeSpan.FromMinutes(2)) _early.TryRemove(key, out _);
        if (changed) Save();
        return changed;
    }

    /// <summary>The process, unless it started after <paramref name="child"/> (then the pid was reused).</summary>
    private static ProcessInfo? StartedBefore(ProcessInfo? p, DateTime child) =>
        p is null || p.StartedAt is { } t && t > child.AddSeconds(1) ? null : p;

    public SeenServer? For(int pid, DateTime? startedAt) =>
        startedAt is { } t && _seen.TryGetValue(Key(pid, t), out var s) ? s : null;

    /// <summary>"started by hermes.exe (seen at 16:40)", or "started outside Gufo Manager" when the starter wasn't seen.</summary>
    public static string Label(SeenServer? s)
    {
        if (s?.Parent is not { } parent) return "started outside Gufo Manager";
        var names = new[] { parent, s.GrandParent };
        if (names.Any(n => n is not null && n.Equals("GufoManager.exe", StringComparison.OrdinalIgnoreCase)))
            return $"restarted by Gufo Manager (seen at {s.SeenAt:HH:mm})";
        var who = Relays.Contains(parent) && s.GrandParent is { } g ? $"{g} via {parent}" : parent;
        return $"started by {who} (seen at {s.SeenAt:HH:mm})";
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_seen.Values.OrderBy(s => s.SeenAt).ToList(), Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
