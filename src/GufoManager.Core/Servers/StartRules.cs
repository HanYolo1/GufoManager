using GufoManager.Core.Util;

namespace GufoManager.Core.Servers;

/// <summary>What a group does when an app or agent asks for one of its models that isn't running.</summary>
public enum OnDemand { Start, AskFirst }

/// <summary>What a group does when the model asked for doesn't fit in GPU memory.</summary>
public enum WhenFull { Ask, StopLeastRecentlyUsed, Refuse }

/// <summary>A group's choices for starts nobody clicked.</summary>
public sealed class GroupRules
{
    /// <summary>When an app or agent asks for one of the group's models that isn't running.</summary>
    public OnDemand OnDemand { get; set; } = OnDemand.Start;
    /// <summary>When that model doesn't fit.</summary>
    public WhenFull WhenFull { get; set; } = WhenFull.Ask;
    /// <summary>With <see cref="WhenFull.Ask"/>, what happens when nobody answers (never "ask" again).</summary>
    public WhenFull NoAnswer { get; set; } = WhenFull.StopLeastRecentlyUsed;

    public GroupRules Copy() => new() { OnDemand = OnDemand, WhenFull = WhenFull, NoAnswer = NoAnswer };
    public bool Same(GroupRules o) => OnDemand == o.OnDemand && WhenFull == o.WhenFull && NoAnswer == o.NoAnswer;

    /// <summary>"starts when an app asks; when it doesn't fit, asks you" for Activity.</summary>
    public string Describe() => (OnDemand == OnDemand.Start ? "starts when an app asks" : "asks you before starting for an app") + "; when it doesn't fit, " + WhenFull switch
    {
        WhenFull.StopLeastRecentlyUsed => "stops the least recently used",
        WhenFull.Refuse => "refuses",
        _ => "asks you" + (NoAnswer == WhenFull.StopLeastRecentlyUsed ? " (no answer: stops the least recently used)" : " (no answer: refuses)"),
    };
}

/// <summary>A running model, as the rules see it.</summary>
/// <param name="Busy">It's answering a request now, or has one waiting: never stopped automatically.</param>
/// <param name="ByHand">The user started it: stopped automatically only when they allowed that.</param>
/// <param name="InOtherActiveGroup">Another group in use has it: never stopped automatically.</param>
public sealed record RunningModel(string Id, string Name, long GpuBytes, DateTime LastUsed, bool Busy, bool ByHand, bool InOtherActiveGroup);

public enum StartVerdict { Start, StopThenStart, Ask, Refuse }

/// <summary>What to do about a start: go ahead, stop these first, ask the user, or refuse, and why in plain words.</summary>
/// <param name="Stop">For StopThenStart, what stops, in order. For Ask, the models the user could pick to stop.</param>
public sealed record StartDecision(StartVerdict Verdict, IReadOnlyList<RunningModel> Stop, string Reason)
{
    public static StartDecision Go => new(StartVerdict.Start, Array.Empty<RunningModel>(), "");
}

/// <summary>
/// The rules for a start nobody clicked: whether a model fits, and what may be stopped for it. Only models of the same
/// group are ever stopped, and never one that's answering, that another group in use has, or that the user started
/// by hand (unless they allowed it). When the rules find nothing to stop, the answer is no.
/// </summary>
public static class StartRules
{
    /// <summary>
    /// Decides a start in a group. <paramref name="room"/> is the GPU memory that may still be used, with other starts'
    /// reservations already taken off; null when the GPU's memory isn't known.
    /// </summary>
    /// <param name="need">What the model is expected to take; null when its size isn't known.</param>
    /// <param name="group">The group's other models that run now.</param>
    public static StartDecision Decide(string name, long? need, long? room, IReadOnlyList<RunningModel> group, WhenFull whenFull, bool mayStopByHand)
    {
        if (room is not { } r) return StartDecision.Go;   // no GPU total to compare with: as a start by hand
        // Not known to fit: nothing is stopped for a guess, so the user decides, or it's refused.
        if (need is not { } n)
            return group.Count == 0 && whenFull != WhenFull.Refuse ? StartDecision.Go
                : whenFull == WhenFull.Ask ? new(StartVerdict.Ask, group, $"How much memory {name} needs isn't known yet.")
                : Refuse($"How much memory {name} needs isn't known yet, so it isn't started beside other models. Start it once in Gufo Manager to measure it.");
        if (n <= r) return StartDecision.Go;
        var gap = $"{name} needs about {MemoryPlan.Gb(n)} and {MemoryPlan.Gb(Math.Max(0, r))} is free";
        return whenFull switch
        {
            WhenFull.Ask => new(StartVerdict.Ask, group, gap + "."),
            WhenFull.StopLeastRecentlyUsed => MakeRoom(n - r, group, mayStopByHand) is { } stop
                ? new(StartVerdict.StopThenStart, stop, gap + ".")
                : Refuse(gap + ". " + WhyNothingStops(group, mayStopByHand)),
            _ => Refuse(gap + "."),
        };
    }

    /// <summary>
    /// After an unanswered question: the group's backup rule, within the same protections. A backup of "ask" can't ask
    /// again, so it refuses.
    /// </summary>
    public static StartDecision Unanswered(string name, long? need, long? room, IReadOnlyList<RunningModel> group, WhenFull backup, bool mayStopByHand) =>
        Decide(name, need, room, group, backup == WhenFull.Ask ? WhenFull.Refuse : backup, mayStopByHand);

    /// <summary>
    /// The least recently used models to stop to free this much, or null when the allowed ones don't free enough (then
    /// none is stopped). One that turns out not to be needed, because a later, larger one covers it, is left running.
    /// </summary>
    public static IReadOnlyList<RunningModel>? MakeRoom(long bytes, IEnumerable<RunningModel> group, bool mayStopByHand)
    {
        var stop = new List<RunningModel>();
        long freed = 0;
        foreach (var m in group.Where(m => MayStop(m, mayStopByHand) && m.GpuBytes > 0).OrderBy(m => m.LastUsed))
        {
            if (freed >= bytes) break;
            stop.Add(m);
            freed += m.GpuBytes;
        }
        if (freed < bytes) return null;
        // Spare the most recently used first.
        foreach (var m in stop.OrderByDescending(m => m.LastUsed).ToList())
            if (freed - m.GpuBytes >= bytes) { stop.Remove(m); freed -= m.GpuBytes; }
        return stop;
    }

    public static bool MayStop(RunningModel m, bool mayStopByHand) => !m.Busy && !m.InOtherActiveGroup && (mayStopByHand || !m.ByHand);

    private static string WhyNothingStops(IReadOnlyList<RunningModel> group, bool mayStopByHand)
    {
        if (group.Count == 0) return "Nothing else in this group is running, so there is nothing to stop.";
        if (group.Any(m => m.Busy)) return "The group's other models are answering, or can't be stopped automatically.";
        if (!mayStopByHand && group.Any(m => m.ByHand)) return "Models you started by hand aren't stopped automatically.";
        return group.Any(m => m.InOtherActiveGroup) ? "Another group in use has the models that could be stopped." : "Stopping the group's other models wouldn't free enough.";
    }

    private static StartDecision Refuse(string why) => new(StartVerdict.Refuse, Array.Empty<RunningModel>(), why);
}

/// <summary>
/// One line for every start nobody clicked: they're decided one at a time, and the memory a started model will take is
/// kept aside until it shows in the GPU's own numbers, so two starts can't both count the same free memory.
/// </summary>
public sealed class StartQueue
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly object _gate = new();
    private readonly Dictionary<string, long> _reserved = new(StringComparer.Ordinal);

    /// <summary>Memory kept aside for models that are still loading.</summary>
    public long Reserved { get { lock (_gate) return _reserved.Values.Sum(); } }

    /// <summary>Waits for this start's turn to be decided; dispose it once the start is decided and reserved.</summary>
    public async Task<IDisposable> TurnAsync(CancellationToken ct = default)
    {
        await _turn.WaitAsync(ct).ConfigureAwait(false);
        return new Turn(_turn);
    }

    /// <summary>Keeps memory aside for a model that is starting. The latest amount for a model counts, once.</summary>
    public void Reserve(string id, long bytes) { lock (_gate) _reserved[id] = Math.Max(0, bytes); }

    /// <summary>The model has loaded, stopped or failed: its memory is counted from the GPU's numbers again.</summary>
    public void Release(string id) { lock (_gate) _reserved.Remove(id); }

    /// <summary>
    /// What's still to come: a loading model's reservation less what it already uses, so memory it has taken isn't
    /// counted twice while it loads.
    /// </summary>
    public long Outstanding(Func<string, long> usedNow)
    {
        KeyValuePair<string, long>[] all;
        lock (_gate) all = _reserved.ToArray();
        return all.Sum(kv => Math.Max(0, kv.Value - Math.Max(0, usedNow(kv.Key))));
    }

    private sealed class Turn(SemaphoreSlim turn) : IDisposable
    {
        private SemaphoreSlim? _turn = turn;
        public void Dispose() => Interlocked.Exchange(ref _turn, null)?.Release();
    }
}
