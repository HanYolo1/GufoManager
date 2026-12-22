using GufoManager.Core.Util;

namespace GufoManager.Core.Servers;

/// <summary>
/// A task profile ("Coding", "Voice"): which of Gufo Manager's servers run. Switching to it stops the managed
/// servers that aren't in it and starts the ones that are. A profile never changes a server's own settings (a
/// different text model for a task is a second text server); servers started elsewhere are left alone.
/// </summary>
public sealed class TaskProfile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Ids of the managed servers (<see cref="ServerProfile.Id"/>) that run in this profile.</summary>
    public List<string> Servers { get; set; } = new();
    /// <summary>
    /// The Gateway aliases of 0.45.0 to the redesign, read from older settings only so they can be dropped with a note
    /// in Activity (setup names are the only names apps use now). Never written.
    /// </summary>
    [System.Text.Json.Serialization.JsonPropertyName("Aliases")]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? OldAliases { get; set; }
    /// <summary>Redesign: context tokens per setup id while this profile runs it (0 or missing: the setup's own).</summary>
    public Dictionary<string, int> Context { get; set; } = new();
    /// <summary>Redesign: how it was made ("builder" with these uses, "copy", "empty"), for the card's line.</summary>
    public List<string> Uses { get; set; } = new();
}

/// <summary>A managed server as it is now, for planning a switch.</summary>
/// <param name="Busy">What a stop would cut off ("1 request in progress", "used by Hermes"), or null.</param>
/// <param name="GpuBytes">GPU memory it uses now (0 when stopped or unknown).</param>
/// <param name="Estimate">What it's expected to take when started (null: unknown).</param>
/// <param name="LoadSeconds">Redesign: how long its last load took (0: not measured).</param>
/// <param name="Context">Redesign: a text setup's context now (while running, what it started with); 0: not compared.</param>
/// <param name="OwnContext">Its own context setting, used when a profile asks for none.</param>
public sealed record ServerNow(string Id, string Name, bool Running, string? Busy = null, long GpuBytes = 0, MemoryEstimate? Estimate = null, int LoadSeconds = 0,
    int Context = 0, int OwnContext = 0);

/// <summary>What a switch does: servers to stop, to start, and ones that keep running.</summary>
public sealed record SwitchPlan(IReadOnlyList<ServerNow> Stop, IReadOnlyList<ServerNow> Start, IReadOnlyList<ServerNow> Keep)
{
    public bool NothingToDo => Stop.Count == 0 && Start.Count == 0;
    public bool CutsSomethingOff => Stop.Any(s => s.Busy is not null);
}

public static class ProfileSwitch
{
    public static SwitchPlan Plan(TaskProfile profile, IEnumerable<ServerNow> servers)
    {
        var wanted = profile.Servers.ToHashSet(StringComparer.Ordinal);
        var list = servers.ToList();
        // Redesign review: a running setup with another context than the profile asks for restarts (stops, then starts).
        bool otherContext(ServerNow s) => s.Context > 0 && (profile.Context.GetValueOrDefault(s.Id) is > 0 and var c ? c : s.OwnContext) is > 0 and var want && want != s.Context;
        return new SwitchPlan(
            list.Where(s => s.Running && (!wanted.Contains(s.Id) || otherContext(s))).ToList(),
            list.Where(s => wanted.Contains(s.Id) && (!s.Running || otherContext(s))).ToList(),
            list.Where(s => s.Running && wanted.Contains(s.Id) && !otherContext(s)).ToList());
    }

    /// <summary>Whether what runs now is exactly this profile (servers it names that no longer exist don't count).</summary>
    public static bool Matches(TaskProfile profile, IEnumerable<ServerNow> servers) => Plan(profile, servers).NothingToDo;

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
    public static string Preview(string name, SwitchPlan plan, MemoryPlan? memory)
    {
        var lines = new List<string>();
        var what = new List<string>();
        var again = plan.Stop.Select(s => s.Id).Intersect(plan.Start.Select(s => s.Id)).ToHashSet();
        if (plan.Stop.Any(s => !again.Contains(s.Id))) what.Add("stops " + Join(plan.Stop.Where(s => !again.Contains(s.Id)).Select(s => s.Name).ToList()));
        if (again.Count > 0) what.Add("restarts " + Join(plan.Start.Where(s => again.Contains(s.Id)).Select(s => s.Name).ToList()) + " with the profile's context");
        if (plan.Start.Any(s => !again.Contains(s.Id))) what.Add("starts " + Join(plan.Start.Where(s => !again.Contains(s.Id)).Select(s => s.Name).ToList()));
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
        return $"Switch to \"{name}\"?\n\n" + string.Join("\n", lines);
    }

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

    /// <summary>A new profile from what runs now.</summary>
    public static TaskProfile FromRunning(string name, IEnumerable<ServerNow> servers, IEnumerable<TaskProfile> existing) => new()
    {
        Id = NewId(name, existing),
        Name = name.Trim(),
        Servers = servers.Where(s => s.Running).Select(s => s.Id).ToList(),
    };

    /// <summary>"Coding", else "Coding 2", "Coding 3"...: a name no other profile has.</summary>
    public static string UniqueName(string name, IEnumerable<TaskProfile> profiles)
    {
        var names = profiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(name)) return name;
        for (int i = 2; ; i++) if (!names.Contains($"{name} {i}")) return $"{name} {i}";
    }

    /// <summary>"coding", "coding-2"...: lower-case letters and digits from the name.</summary>
    public static string NewId(string name, IEnumerable<TaskProfile> existing)
    {
        var slug = new string(name.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        if (slug.Length == 0) slug = "profile";
        var taken = existing.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        if (!taken.Contains(slug)) return slug;
        for (int i = 2; ; i++) if (!taken.Contains($"{slug}-{i}")) return $"{slug}-{i}";
    }

    /// <summary>Profiles lose a server that's removed; empty names are refused by the caller.</summary>
    public static void Forget(IEnumerable<TaskProfile> profiles, string serverId)
    {
        foreach (var p in profiles)
        {
            p.Servers.RemoveAll(id => id == serverId);
        }
    }
}
