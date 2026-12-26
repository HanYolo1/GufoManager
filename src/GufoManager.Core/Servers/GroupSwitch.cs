using GufoManager.Core.Util;

namespace GufoManager.Core.Servers;

/// <summary>A managed server as it is now, for planning a switch.</summary>
/// <param name="Busy">What a stop would cut off ("1 request in progress", "used by Hermes"), or null.</param>
/// <param name="GpuBytes">GPU memory it uses now (0 when stopped or unknown).</param>
/// <param name="Estimate">What it's expected to take when started (null: unknown).</param>
/// <param name="LoadSeconds">Redesign: how long its last load took (0: not measured).</param>
public sealed record ServerNow(string Id, string Name, bool Running, string? Busy = null, long GpuBytes = 0, MemoryEstimate? Estimate = null, int LoadSeconds = 0);

/// <summary>What a switch does: servers to stop, to start, and ones that keep running.</summary>
public sealed record SwitchPlan(IReadOnlyList<ServerNow> Stop, IReadOnlyList<ServerNow> Start, IReadOnlyList<ServerNow> Keep)
{
    public bool NothingToDo => Stop.Count == 0 && Start.Count == 0;
    public bool CutsSomethingOff => Stop.Any(s => s.Busy is not null);

    /// <summary>Whether this plan does nothing the user didn't agree to: no other stop or start, and nobody cut off they didn't know of.</summary>
    public bool StaysWithin(SwitchPlan agreed) =>
        Stop.All(s => agreed.Stop.Any(a => a.Id == s.Id && (s.Busy is null || a.Busy is not null))) && Start.All(s => agreed.Start.Any(a => a.Id == s.Id));
}

public static class GroupSwitch
{
    /// <summary>
    /// The queue's turn for a switch the user agreed to, held until the whole switch is done, so no start for an app is
    /// decided halfway. What runs may have changed while it waited: a plan that would then do more is asked about again,
    /// without holding the turn meanwhile. Null when the user says no to that, or cancels while it waits.
    /// </summary>
    /// <param name="now">The plan as things are now, and whether it passes the memory warning.</param>
    /// <param name="ask">Asks about such a plan; true to go on.</param>
    public static async Task<(IDisposable Turn, SwitchPlan Plan)?> TurnForAsync(StartQueue queue, SwitchPlan agreed, bool agreedPastWarning,
        Func<Task<(SwitchPlan Plan, bool PastWarning)>> now, Func<SwitchPlan, bool> ask, CancellationToken ct = default)
    {
        while (true)
        {
            IDisposable turn;
            try { turn = await queue.TurnAsync(ct); }
            catch (OperationCanceledException) { return null; }
            bool keep = false;
            SwitchPlan plan; bool past;
            try
            {
                (plan, past) = await now();
                if (ct.IsCancellationRequested) return null;   // cancelled just as its turn came
                keep = plan.StaysWithin(agreed) && (agreedPastWarning || !past);
                if (keep) return (turn, plan);
            }
            finally { if (!keep) turn.Dispose(); }
            if (!ask(plan)) return null;
            (agreed, agreedPastWarning) = (plan, past);
        }
    }

    /// <summary>GPU memory in use after the switch: now, less what stops, plus what starts (estimates; unknown counts 0).</summary>
    public static long UsedAfter(SwitchPlan plan, long usedNow) =>
        Math.Max(0, usedNow - plan.Stop.Sum(s => s.GpuBytes) + plan.Start.Sum(s => s.Estimate?.Bytes ?? 0));

    /// <summary>The question before a switch: what stops (and what that cuts off), what starts, and GPU memory afterwards.</summary>
    /// <summary>"and"-joined names: "A", "A and B", "A, B and C".</summary>
    public static string Join(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };

    /// <summary>"about 40 seconds", "about 2 minutes": the loads of what starts, one after another; "" when none was measured.</summary>
    public static string TimeText(SwitchPlan plan)
    {
        int secs = plan.Start.Sum(s => s.LoadSeconds);
        if (secs <= 0) return "";
        return secs < 60 ? $"about {Math.Max(5, (secs + 4) / 5 * 5)} seconds" : (secs + 30) / 60 is var min && min <= 1 ? "about 1 minute" : $"about {min} minutes";
    }

    /// <summary>Redesign: the short question before a switch: one line of what stops and starts (and how long), then what matters.</summary>
    public static string Preview(string name, SwitchPlan plan, MemoryPlan? memory) => Question($"Switch to \"{name}\"?", plan, memory);

    private static string Question(string heading, SwitchPlan plan, MemoryPlan? memory)
    {
        var lines = new List<string>();
        var what = new List<string>();
        if (plan.Stop.Count > 0) what.Add("stops " + Join(plan.Stop.Select(s => s.Name).ToList()));
        if (plan.Start.Count > 0) what.Add("starts " + Join(plan.Start.Select(s => s.Name).ToList()));
        if (TimeText(plan) is { Length: > 0 } time) what.Add(time);
        if (what.Count > 0) lines.Add(char.ToUpperInvariant(what[0][0]) + string.Join(", ", what)[1..] + ".");
        foreach (var busy in plan.Stop.Where(s => s.Busy is not null)) lines.Add($"{busy.Name}: {busy.Busy}.");
        if (memory is { Total: > 0 } m)
        {
            var after = UsedAfter(plan, Math.Max(m.Used, m.ServersBytes));
            var pct = after * 100.0 / m.Total;
            var line = $"GPU memory afterwards: about {MemoryPlan.Gb(after)} of {MemoryPlan.Gb(m.Total)} ({pct:0}%)";
            if (pct >= m.WarnPercent) line += $", past your {m.WarnPercent}% warning: a server may fail to load";
            if (plan.Start.Any(s => s.Estimate is null)) line += " (not counting servers whose size isn't known)";
            lines.Add(line + ".");
        }
        if (plan.CutsSomethingOff) lines.Add("Stopping now cuts that off.");
        return heading + "\n\n" + string.Join("\n", lines);
    }

    /// <summary>The question before a group's start that would pass the memory warning.</summary>
    public static string StartPreview(string name, SwitchPlan plan, MemoryPlan? memory) => Question($"Start \"{name}\"?", plan, memory);

    /// <summary>The question before a group's stop that would cut something off.</summary>
    public static string StopPreview(string name, SwitchPlan plan) =>
        $"Stop \"{name}\"?\n\n" + string.Join("\n", plan.Stop.Where(s => s.Busy is not null).Select(s => $"{s.Name}: {s.Busy}.")) + "\nStopping now cuts that off.";

    /// <summary>"Stop all": the managed servers that run now, as a plan that starts nothing.</summary>
    public static SwitchPlan StopAll(IEnumerable<ServerNow> servers) =>
        new(servers.Where(s => s.Running).ToList(), Array.Empty<ServerNow>(), Array.Empty<ServerNow>());

    /// <summary>The question before "Stop all": what stops (and what that cuts off), and which servers started elsewhere keep running.</summary>
    public static string StopAllPreview(SwitchPlan plan, IReadOnlyList<string> outside)
    {
        var lines = new List<string>
        {
            "Stops:\n" + string.Join("\n", plan.Stop.Select(s => "   " + s.Name + (s.Busy is null ? "" : $" ({s.Busy})"))),
        };
        if (plan.CutsSomethingOff) lines.Add("Stopping now cuts off what's marked above. Apps using these servers lose them until they're started again.");
        else lines.Add("Apps using these servers lose them until they're started again.");
        if (outside.Count > 0)
            lines.Add($"Servers started by other apps ({outside.Count}) aren't included; you'll be asked about them next.");
        return $"Stop all {(plan.Stop.Count == 1 ? "1 server" : $"{plan.Stop.Count} servers")} Gufo Manager runs?\n\n" + string.Join("\n\n", lines);
    }

    /// <summary>The second question of "Stop all": also stop servers other apps started (asked only when some run).</summary>
    public static string StopOutsidePreview(IReadOnlyList<string> outside) =>
        $"Also stop {(outside.Count == 1 ? "this server" : $"these {outside.Count} servers")} started by other apps?\n\n" +
        string.Join("\n", outside.Select(o => "   " + o)) + "\n\n" +
        "Another app started them (for example an agent) and may be using them. Gufo Manager can't start them again " +
        "unless you choose \"Manage this server\" first.";

    /// <summary>"Coding", else "Coding 2", "Coding 3"...: a name no other group has.</summary>
    public static string UniqueName(string name, IEnumerable<ModelGroup> groups)
    {
        var names = groups.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(name)) return name;
        for (int i = 2; ; i++) if (!names.Contains($"{name} {i}")) return $"{name} {i}";
    }
}
