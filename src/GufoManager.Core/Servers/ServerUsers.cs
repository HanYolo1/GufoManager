using GufoManager.Core.Util;

namespace GufoManager.Core.Servers;

/// <summary>Who is connected to a server right now: client processes on this PC, and connections from other computers.</summary>
public sealed record ServerUse(IReadOnlyDictionary<int, int> ClientPids, int FromOtherComputers)
{
    public static readonly ServerUse None = new(new Dictionary<int, int>(), 0);
    public bool Any => ClientPids.Count > 0 || FromOtherComputers > 0;
}

/// <summary>
/// "Used by": the programs with open connections to each server's port, and a short "last used by"
/// history, so it's clear what stopping or restarting a server would cut off.
/// </summary>
public sealed class ServerUsers
{
    /// <summary>
    /// The connections to the server listening on <paramref name="port"/>. A connection is matched on
    /// both ends (the server's side names the client's port), so connections to some other machine's
    /// port with the same number don't count. Connections of <paramref name="ignorePid"/> (Gufo Manager's own checks) are left out.
    /// </summary>
    public static ServerUse Find(IReadOnlyList<TcpRow> table, int port, int ignorePid = 0) =>
        Find(table, port, new HashSet<int> { ignorePid });

    /// <summary>
    /// As above, leaving out the connections of every process in <paramref name="ignorePids"/>: 0.55.1 passes each running
    /// Gufo Manager (a test copy beside the installed one checks the same servers), so their health checks aren't "used by".
    /// </summary>
    public static ServerUse Find(IReadOnlyList<TcpRow> table, int port, IReadOnlySet<int> ignorePids)
    {
        var serverPids = table.Where(r => r.State == TcpState.Listen && r.LocalPort == port).Select(r => r.Pid).ToHashSet();
        if (serverPids.Count == 0) return ServerUse.None;
        var serverSide = table.Where(r => r.State == TcpState.Established && r.LocalPort == port && serverPids.Contains(r.Pid)).ToList();
        var clientPorts = serverSide.Select(r => r.RemotePort).ToHashSet();
        var clients = table.Where(r => r.State == TcpState.Established && r.RemotePort == port &&
                                       clientPorts.Contains(r.LocalPort) && !serverPids.Contains(r.Pid)).ToList();
        var ignoredPorts = clients.Where(c => ignorePids.Contains(c.Pid)).Select(c => c.LocalPort).ToHashSet();
        clients.RemoveAll(c => ignorePids.Contains(c.Pid));
        var matched = clients.Select(c => c.LocalPort).ToHashSet();
        var counts = clients.GroupBy(c => c.Pid).ToDictionary(g => g.Key, g => g.Count());
        return new ServerUse(counts, serverSide.Count(r => !matched.Contains(r.RemotePort) && !ignoredPorts.Contains(r.RemotePort)));
    }

    private sealed record Last(string Who, DateTime At);
    private readonly Dictionary<int, string> _now = new();
    private readonly Dictionary<int, Last> _last = new();

    /// <summary>Records what is connected to the port now; <paramref name="name"/> turns a pid into a program name.</summary>
    public void Record(int port, ServerUse use, Func<int, string> name, DateTime now)
    {
        var parts = use.ClientPids
            .GroupBy(kv => name(kv.Key), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.Key, Count: g.Sum(kv => kv.Value)))
            .OrderByDescending(x => x.Count).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => $"{x.Name} ({x.Count})")
            .ToList();
        if (use.FromOtherComputers > 0) parts.Add($"other computers ({use.FromOtherComputers})");
        if (parts.Count == 0) { _now.Remove(port); return; }
        _now[port] = string.Join(", ", parts);
        _last[port] = new Last(string.Join(", ", use.ClientPids.Keys.Select(name).Distinct(StringComparer.OrdinalIgnoreCase)
            .Concat(use.FromOtherComputers > 0 ? new[] { "other computers" } : Array.Empty<string>())), now);
    }

    /// <summary>When something was last seen connected to the port; null when never (since Gufo Manager started).</summary>
    public DateTime? LastUsedAt(int port) => _last.TryGetValue(port, out var l) ? l.At : null;

    /// <summary>"Hermes (2), Code (1)" while connected; null when nothing is.</summary>
    public string? Current(int port) => _now.TryGetValue(port, out var s) ? s : null;

    /// <summary>"used by Hermes (2)", "last used by Hermes, 5 min ago", or "" when nothing was seen since Gufo Manager started.</summary>
    public string Text(int port, DateTime now)
    {
        if (Current(port) is { } c) return $"used by {c}";
        if (_last.TryGetValue(port, out var l)) return $"last used by {l.Who}, {Ago(now - l.At)}";
        return "";
    }

    public static string Ago(TimeSpan t) =>
        t < TimeSpan.FromMinutes(1) ? "just now" :
        t < TimeSpan.FromHours(1) ? $"{(int)t.TotalMinutes} min ago" :
        t < TimeSpan.FromDays(1) ? $"{(int)t.TotalHours} h ago" : $"{(int)t.TotalDays} d ago";

    /// <summary>A line for Stop / Restart confirmations, or null when nothing is connected.</summary>
    public string? Warning(int port) =>
        Current(port) is { } c ? $"Connected now: {c}. They lose the server until it's back." : null;
}
