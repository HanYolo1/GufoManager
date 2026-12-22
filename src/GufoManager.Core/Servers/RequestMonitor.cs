using GufoManager.Core.Util;

namespace GufoManager.Core.Servers;

/// <summary>
/// One request as Monitor shows it: who asked which model, when, how long each part took. Never what was asked or
/// answered. Kept in memory only, until Gufo Manager closes.
/// </summary>
/// <param name="ServerId">The model settings that answered; null when the Gateway turned it away.</param>
public sealed record MonitoredRequest(DateTime Ended, string? ServerId, string Model, string App, string LogId, FinishedRequest Request, string? Why = null)
{
    public bool Failed => !Request.Ok;
    public TimeSpan Took => TimeSpan.FromMilliseconds(Request.DurationMs ?? 0);
    public DateTime Began => Ended - Took;

    /// <summary>Waiting, reading the prompt, writing, in ms; null when Gufo didn't log the parts (or they don't add up).</summary>
    public (double Waiting, double Reading, double Writing)? Parts =>
        Request is { DurationMs: > 0 and var all, FirstWordMs: { } first } && first <= all * 1.01
            ? Math.Min(Request.QueueMs ?? 0, first) is var wait ? (wait, first - wait, Math.Max(0, all - first)) : null
            : null;
}

/// <summary>One program's answer through the Gateway, to say which app or connection a request came from.</summary>
public sealed record GatewayAnswer(DateTime Ended, string ServerId, string App, double Milliseconds, string? ConnectionId = null);

/// <summary>The last requests, and what they say: errors in plain words, and whether sharing a model slows it.</summary>
public sealed class RequestMonitor
{
    public const int Keep = 500;
    private readonly List<MonitoredRequest> _all = new();
    private readonly List<GatewayAnswer> _gateway = new();

    /// <summary>Newest first.</summary>
    public IReadOnlyList<MonitoredRequest> All => _all;

    public void Add(MonitoredRequest r)
    {
        int at = _all.FindIndex(x => x.Ended <= r.Ended);
        _all.Insert(at < 0 ? _all.Count : at, r);
        if (_all.Count > Keep) _all.RemoveRange(Keep, _all.Count - Keep);
    }

    public void Clear() { _all.Clear(); _gateway.Clear(); }

    /// <summary>The Gateway passed a request on: its app is known for sure, where the log only shows Gufo Manager connecting.</summary>
    public void Note(GatewayAnswer a)
    {
        _gateway.Add(a);
        if (_gateway.Count > Keep) _gateway.RemoveAt(0);
    }

    /// <summary>The Gateway's answer a logged request belongs to when it came through the Gateway (each answer is used once); null when it didn't.</summary>
    public GatewayAnswer? GatewayAnswerFor(string serverId, DateTime ended, double? milliseconds)
    {
        // Gufo logs whole seconds, and the Gateway's time includes its own few milliseconds.
        var best = _gateway.Where(a => a.ServerId == serverId && Math.Abs((a.Ended - ended).TotalSeconds) <= 3
                && (milliseconds is not { } ms || (a.Milliseconds >= ms - 50 && a.Milliseconds - ms <= Math.Max(1500, ms * 0.1))))
            .Select(a => (Of: a, Off: milliseconds is { } ms ? Math.Abs(a.Milliseconds - ms) : Math.Abs((a.Ended - ended).TotalMilliseconds)))
            .OrderBy(a => a.Off).ToList();
        // Two apps that fit about as well: no name is better than the wrong one.
        if (best.Count == 0 || best.Any(b => b.Of.App != best[0].Of.App && b.Off - best[0].Off < 100)) return null;
        _gateway.Remove(best[0].Of);
        return best[0].Of;
    }

    /// <summary>When a logged request ended: today at that time, or yesterday when that's still to come.</summary>
    public static DateTime EndedAt(FinishedRequest r, DateTime now) => GufoLog.Since(r.Time, now) is { } ago ? now - ago : now;

    /// <summary>What went wrong in plain words, and what to do.</summary>
    public static string Explain(MonitoredRequest r)
    {
        if (!r.Failed) return "";
        if (r.Why is { Length: > 0 } why) return why;
        var code = r.Request.Problem ?? "";
        if (code.Contains("disconnect", StringComparison.OrdinalIgnoreCase) || code.Contains("cancel", StringComparison.OrdinalIgnoreCase))
            return "The app stopped waiting before the answer was done. If it does that often, raise the time it waits in its settings.";
        if (code.Contains("context", StringComparison.OrdinalIgnoreCase))
            return "The request was longer than the model's context. Give the model a larger context, or start a new chat in the app.";
        if (code.Contains("memory", StringComparison.OrdinalIgnoreCase))
            return "There wasn't enough GPU memory for it. Stop another model, or use a smaller context.";
        var tail = code.Length > 0 ? $" ({SafeCode(code)})" : r.Request.Status is { } s ? $" ({s})" : "";
        return r.Request.Status switch
        {
            404 => $"The app asked for something this model doesn't offer{tail}.",
            429 or 503 => $"The model was too busy to take it{tail}. More sessions in its settings let it answer more at once.",
            >= 400 and < 500 => $"Gufo didn't accept the app's request{tail}. The log has the line.",
            _ => $"Gufo couldn't finish it{tail}. The log around that time says more.",
        };
    }

    private static string SafeCode(string s) => new(s.Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.').Take(60).ToArray());

    /// <summary>
    /// How much slower a model writes while it answers two or more at once (0.3 = 30% slower); null when there's too
    /// little to say, or it isn't clearly slower.
    /// </summary>
    public double? SlowerWhenShared(string serverId)
    {
        var timed = _all.Where(r => r.ServerId == serverId && r.Request is { Ok: true, DecodeTps: > 0, GeneratedTokens: >= 20 }).ToList();
        if (timed.Count < 10) return null;
        var together = timed.ToLookup(r => _all.Any(o => !ReferenceEquals(o, r) && o.ServerId == serverId && o.Began < r.Ended && o.Ended > r.Began
            && (Earlier(o.Ended, r.Ended) - Later(o.Began, r.Began)).TotalMilliseconds > r.Took.TotalMilliseconds / 2));
        var alone = together[false].Select(r => r.Request.DecodeTps!.Value).ToList();
        var shared = together[true].Select(r => r.Request.DecodeTps!.Value).ToList();
        if (alone.Count < 5 || shared.Count < 5) return null;
        double drop = 1 - Middle(shared) / Middle(alone);
        return drop >= 0.1 ? drop : null;
    }

    private static DateTime Earlier(DateTime a, DateTime b) => a < b ? a : b;
    private static DateTime Later(DateTime a, DateTime b) => a > b ? a : b;
    private static double Middle(List<double> v) { v.Sort(); return v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2; }
}

/// <summary>One day's average writing speed.</summary>
public sealed record SpeedDay(DateTime Day, double TokensPerSecond, string? Gufo);

/// <summary>A model's speed day by day, from the usage counts, and what changed.</summary>
public sealed record SpeedTrend(string Server, IReadOnlyList<SpeedDay> Days, string Text)
{
    /// <summary>A day with less writing than this says little about speed.</summary>
    private const double EnoughSeconds = 5;
    private const double Clear = 0.05;

    public static IReadOnlyList<SpeedTrend> Build(IEnumerable<UsageRow> rows, DateTime today, int days = 30)
    {
        var from = UsageBook.DayOf(today.Date.AddDays(-days + 1));
        return rows.Where(r => r.DecodeSeconds > 0 && r.TimedTokens > 0 && string.CompareOrdinal(r.Day, from) >= 0)
            .GroupBy(r => r.Server)
            .Select(g => (Server: g.Key, Days: g.GroupBy(r => r.Day).Where(d => d.Sum(r => r.DecodeSeconds) >= EnoughSeconds)
                .Select(d => new SpeedDay(DateTime.ParseExact(d.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture), d.Sum(r => r.TimedTokens) / d.Sum(r => r.DecodeSeconds),
                    d.Select(r => r.Gufo).LastOrDefault(v => v is not null)))
                .OrderBy(d => d.Day).ToList()))
            .Where(t => t.Days.Count > 0)
            .OrderByDescending(t => t.Days[^1].Day).ThenBy(t => t.Server, StringComparer.CurrentCultureIgnoreCase)
            .Select(t => new SpeedTrend(t.Server, t.Days, Say(t.Days))).ToList();
    }

    /// <summary>"up 8% since Gufo 0.44.0", "down 6% in the last 7 days", "steady", or "" with too few days.</summary>
    private static string Say(IReadOnlyList<SpeedDay> days)
    {
        if (days.Count < 4) return "";
        var version = days[^1].Gufo;
        int changed = version is null ? -1 : days.ToList().FindLastIndex(d => d.Gufo is not null && d.Gufo != version) + 1;
        // A Gufo update with two days or more on each side explains a change better than a date does.
        if (changed >= 2 && days.Count - changed >= 2) return Change(days.Take(changed), days.Skip(changed), $"since Gufo {version}");
        var weekAgo = days[^1].Day.AddDays(-6);
        var before = days.Where(d => d.Day < weekAgo).ToList();
        var after = days.Where(d => d.Day >= weekAgo).ToList();
        return before.Count >= 2 && after.Count >= 2 ? Change(before, after, "in the last 7 days") : "";
    }

    private static string Change(IEnumerable<SpeedDay> before, IEnumerable<SpeedDay> after, string when)
    {
        var c = after.Average(d => d.TokensPerSecond) / before.Average(d => d.TokensPerSecond) - 1;
        return Math.Abs(c) < Clear ? $"steady {when}" : $"{(c > 0 ? "up" : "down")} {Math.Abs(c) * 100:0}% {when}";
    }
}
