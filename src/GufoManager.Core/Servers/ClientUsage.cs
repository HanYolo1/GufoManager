using System.Text.Json;
using GufoManager.Core.Util;

namespace GufoManager.Core.Servers;

/// <summary>A finished request and the program it's credited to.</summary>
public sealed record CreditedRequest(string Client, FinishedRequest Request);

/// <summary>
/// Requests and tokens per program. Gufo's log has each request's tokens but not who sent it, so a request is
/// credited to the program connected to that server while it ran (seen at the two-second checks):
/// one program: that one; two or more: <see cref="Shared"/>; none seen (it came and went between two checks):
/// <see cref="NotSeen"/>. Gufo Manager's own requests (test chat, speed test) count as <see cref="Self"/>.
/// </summary>
public sealed class UsageTracker
{
    public const string Shared = "Shared";
    public const string NotSeen = "Not seen";
    public const string Self = "Gufo Manager";
    public const string OtherComputers = "Other computers";

    private sealed class PortState
    {
        public readonly Dictionary<string, (HashSet<string> Names, DateTime At)> Seen = new();
        public HashSet<string> Done = new();
        public HashSet<string> LastNames = new(StringComparer.OrdinalIgnoreCase);
        public bool Primed;
    }

    private readonly Dictionary<int, PortState> _ports = new();
    private readonly Dictionary<int, int> _ownBusy = new();

    /// <summary>Gufo Manager itself is sending requests to the port (call <see cref="OwnDone"/> after).</summary>
    public void OwnBusy(int port) { lock (_ownBusy) _ownBusy[port] = _ownBusy.GetValueOrDefault(port) + 1; }
    public void OwnDone(int port) { lock (_ownBusy) if (_ownBusy.GetValueOrDefault(port) > 0) _ownBusy[port]--; }
    private bool IsOwnBusy(int port) { lock (_ownBusy) return _ownBusy.GetValueOrDefault(port) > 0; }

    /// <summary>The names a <see cref="ServerUse"/> stands for: each program, and "Other computers".</summary>
    public static HashSet<string> Names(ServerUse use, Func<int, string> name)
    {
        var set = new HashSet<string>(use.ClientPids.Keys.Select(name), StringComparer.OrdinalIgnoreCase);
        if (use.FromOtherComputers > 0) set.Add(OtherComputers);
        return set;
    }

    /// <summary>Who a request goes to, from the names seen while it ran.</summary>
    public static string Credit(IReadOnlyCollection<string> names) =>
        names.Count switch { 0 => NotSeen, 1 => names.First(), _ => Shared };

    /// <summary>
    /// One check of a server: <paramref name="lines"/> is its log's tail, <paramref name="namesNow"/> who is connected now.
    /// Returns the requests that finished since the last check, each credited. The first check of a port only
    /// notes what's already finished (Gufo Manager wasn't watching then), so nothing is counted twice or guessed.
    /// </summary>
    public IReadOnlyList<CreditedRequest> Check(int port, IReadOnlyList<GufoLogLine> lines, IReadOnlyCollection<string> namesNow, DateTime now) =>
        CheckAll(port, lines, namesNow, now).Where(r => r.Request.Ok).ToList();

    /// <summary>The same, with the requests that failed.</summary>
    public IReadOnlyList<CreditedRequest> CheckAll(int port, IReadOnlyList<GufoLogLine> lines, IReadOnlyCollection<string> namesNow, DateTime now)
    {
        if (!_ports.TryGetValue(port, out var st)) _ports[port] = st = new PortState();
        var names = new HashSet<string>(namesNow, StringComparer.OrdinalIgnoreCase);
        if (IsOwnBusy(port)) names.Add(Self);

        foreach (var o in GufoLog.OpenRequests(lines))
        {
            if (!st.Seen.TryGetValue(o.Id, out var s)) st.Seen[o.Id] = s = (new HashSet<string>(StringComparer.OrdinalIgnoreCase), now);
            s.Names.UnionWith(names);
        }

        var finished = GufoLog.Ended(lines);
        var keys = new HashSet<string>();
        var result = new List<CreditedRequest>();
        foreach (var f in finished)
        {
            var key = $"{f.Time}|{f.Id}";
            keys.Add(key);
            if (!st.Primed || st.Done.Contains(key)) continue;
            HashSet<string> who;
            if (st.Seen.Remove(f.Id, out var s) && s.Names.Count > 0) who = s.Names;
            else
            {
                // Finished before a check saw it running: whoever was connected just before or is now.
                who = new HashSet<string>(st.LastNames, StringComparer.OrdinalIgnoreCase);
                who.UnionWith(names);
            }
            result.Add(new CreditedRequest(Credit(who), f));
        }
        st.Done = keys;   // only what the tail still shows: older lines never come back
        st.Primed = true;
        st.LastNames = names;
        foreach (var stale in st.Seen.Where(kv => now - kv.Value.At > TimeSpan.FromHours(6)).Select(kv => kv.Key).ToList())
            st.Seen.Remove(stale);   // a request that never finished (the server stopped or crashed)
        return result;
    }
}

/// <summary>One day's totals for one program on one server.</summary>
/// <param name="DecodeSeconds">0.58.0: seconds spent generating the requests whose speed Gufo logged (for the weekly summary's speed).</param>
/// <param name="TimedTokens">0.58.0: the tokens those requests generated.</param>
public sealed record UsageRow(string Day, string Server, string Client, int Requests, long PromptTokens, long GeneratedTokens,
    double DecodeSeconds = 0, long TimedTokens = 0)
{
    /// <summary>The Gufo version that answered that day (the last one, if it was updated), for "since Gufo 0.44.0".</summary>
    public string? Gufo { get; init; }
}

/// <summary>A program's totals over a period, for the table.</summary>
public sealed record UsageTotal(string Client, string Server, int Requests, long PromptTokens, long GeneratedTokens);

/// <summary>
/// The per-day totals (usage.json in the app's data folder), kept for <see cref="KeepDays"/> days.
/// </summary>
public sealed class UsageBook
{
    public const int KeepDays = 92;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path;
    private List<UsageRow> _rows = new();
    private bool _dirty;

    public UsageBook(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path)) _rows = JsonSerializer.Deserialize<List<UsageRow>>(File.ReadAllText(path), Json) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { _rows = new(); }
    }

    public IReadOnlyList<UsageRow> Rows => _rows;

    public static string DayOf(DateTime t) => t.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public void Add(DateTime when, string server, CreditedRequest r, string? gufo = null)
    {
        var day = DayOf(when);
        int i = _rows.FindIndex(x => x.Day == day && x.Server == server && string.Equals(x.Client, r.Client, StringComparison.OrdinalIgnoreCase));
        var old = i >= 0 ? _rows[i] : new UsageRow(day, server, r.Client, 0, 0, 0);
        var row = old with
        {
            Requests = old.Requests + 1,
            PromptTokens = old.PromptTokens + (r.Request.PromptTokens ?? 0),
            GeneratedTokens = old.GeneratedTokens + (r.Request.GeneratedTokens ?? 0),
            Gufo = gufo ?? old.Gufo,
        };
        if (r.Request.DecodeTps is > 0 and var tps && r.Request.GeneratedTokens is > 1 and var gen)
            row = row with { DecodeSeconds = row.DecodeSeconds + gen / tps, TimedTokens = row.TimedTokens + gen };
        if (i >= 0) _rows[i] = row; else _rows.Add(row);
        _dirty = true;
    }

    /// <summary>Totals per program and server since <paramref name="fromDay"/> (inclusive), the most tokens first.</summary>
    public IReadOnlyList<UsageTotal> Totals(DateTime fromDay) =>
        Sum(_rows.Where(r => string.CompareOrdinal(r.Day, DayOf(fromDay)) >= 0));

    public static IReadOnlyList<UsageTotal> Sum(IEnumerable<UsageRow> rows) =>
        rows.Select(r => IsGufoManager(r.Client) ? r with { Client = UsageTracker.Self } : r)
            .GroupBy(r => (Client: r.Client.ToLowerInvariant(), r.Server))
            .Select(g => new UsageTotal(g.First().Client, g.Key.Server, g.Sum(r => r.Requests), g.Sum(r => r.PromptTokens), g.Sum(r => r.GeneratedTokens)))
            .OrderByDescending(t => t.PromptTokens + t.GeneratedTokens).ThenByDescending(t => t.Requests).ThenBy(t => t.Client, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// 0.55.1: another running Gufo Manager (a test copy) was counted under its process name, "GufoManager", beside
    /// this one's "Gufo Manager"; both are shown as one row.
    /// </summary>
    private static bool IsGufoManager(string client) => string.Equals(client, "GufoManager", StringComparison.OrdinalIgnoreCase);

    /// <summary>Writes the file if anything changed, dropping days older than <see cref="KeepDays"/>.</summary>
    public void Save(DateTime now)
    {
        if (!_dirty) return;
        var oldest = DayOf(now.Date.AddDays(-KeepDays));
        _rows.RemoveAll(r => string.CompareOrdinal(r.Day, oldest) < 0);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            Util.AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(_rows, Json));
            _dirty = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Clear() { _rows.Clear(); _dirty = true; }

    /// <summary>0.49.0: puts cleared rows back (Undo), added to any counted since.</summary>
    public void Restore(IEnumerable<UsageRow> old)
    {
        foreach (var o in old)
        {
            int i = _rows.FindIndex(r => r.Day == o.Day && r.Server == o.Server && r.Client == o.Client);
            if (i < 0) _rows.Add(o);
            else
            {
                var r = _rows[i];
                _rows[i] = r with { Requests = r.Requests + o.Requests, PromptTokens = r.PromptTokens + o.PromptTokens, GeneratedTokens = r.GeneratedTokens + o.GeneratedTokens };
            }
        }
        _dirty = true;
    }
}
