namespace GufoManager.Core.Servers;

/// <summary>A program seen connected to a server: now, or earlier today.</summary>
public sealed record AppSeen(string Program, int Port, int Connections, DateTime Since, DateTime LastSeen, bool Now);

/// <summary>
/// "Connected now" and "Seen recently" for the Connect apps page: which programs have connections open to which
/// server, since when, and when each was last seen. Built from the same 2-second samples as "used by" on the
/// Server page, so a program that connects for a moment between two samples can be missed.
/// </summary>
public sealed class AppConnections
{
    private readonly Dictionary<(string Program, int Port), AppSeen> _seen = new();

    /// <summary>A program connected to a port for the first time today (for the activity timeline).</summary>
    public event Action<string, int>? FirstSeenToday;

    /// <summary>Records one sample: what is connected to each port now. <paramref name="name"/> turns a pid into a program name.</summary>
    public void Record(IReadOnlyDictionary<int, ServerUse> uses, Func<int, string> name, DateTime now)
    {
        var current = new Dictionary<(string, int), int>();
        foreach (var (port, use) in uses)
        {
            foreach (var (pid, count) in use.ClientPids)
            {
                var key = (name(pid), port);
                current[key] = current.GetValueOrDefault(key) + count;
            }
            if (use.FromOtherComputers > 0) current[(UsageTracker.OtherComputers, port)] = use.FromOtherComputers;
        }
        foreach (var (key, count) in current)
        {
            if (!_seen.ContainsKey(key)) FirstSeenToday?.Invoke(key.Item1, key.Item2);
            var since = _seen.TryGetValue(key, out var was) && was.Now ? was.Since : now;
            _seen[key] = new AppSeen(key.Item1, key.Item2, count, since, now, true);
        }
        foreach (var key in _seen.Keys.Where(k => !current.ContainsKey(k)).ToList())
        {
            var was = _seen[key];
            if (was.Now) _seen[key] = was with { Now = false, Connections = 0 };
            else if (was.LastSeen.Date < now.Date) _seen.Remove(key);
        }
    }

    /// <summary>0.65.0: forgets the programs seen earlier (not the ones connected now); how many were forgotten.</summary>
    public int ForgetEarlier()
    {
        var old = _seen.Where(kv => !kv.Value.Now).Select(kv => kv.Key).ToList();
        foreach (var k in old) _seen.Remove(k);
        return old.Count;
    }

    /// <summary>Connected now (longest first), then the ones seen earlier today (latest first).</summary>
    public IReadOnlyList<AppSeen> List(DateTime now) =>
        _seen.Values.Where(s => s.Now || s.LastSeen.Date == now.Date)
            .OrderByDescending(s => s.Now).ThenBy(s => s.Now ? s.Since.Ticks : -s.LastSeen.Ticks)
            .ThenBy(s => s.Program, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The setup guide a program name belongs to ("vscode", "hermes"), or null when it can't be told.</summary>
    public static string? GuideOf(string program) =>
        program.Equals("Code", StringComparison.OrdinalIgnoreCase) || program.Contains("Visual Studio Code", StringComparison.OrdinalIgnoreCase) ? "vscode"
        : program.Contains("hermes", StringComparison.OrdinalIgnoreCase) ? "hermes"
        : null;
}
