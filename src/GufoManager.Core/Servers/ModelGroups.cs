using GufoManager.Core.Util;

namespace GufoManager.Core.Servers;

/// <summary>
/// A group: the models an agent, an app or the user may use together ("Coding", "Voice"). A model can be in several
/// groups and several groups can run at once. Starting a group leaves everything else running; only "switch to this
/// group" stops what isn't in it. A group never changes a model's settings.
/// </summary>
public sealed class ModelGroup
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Ids of the model settings (<see cref="ServerProfile.Id"/>) in this group.</summary>
    public List<string> Models { get; set; } = new();
    /// <summary>What happens when an app or agent asks for one of its models that isn't running.</summary>
    public GroupRules Rules { get; set; } = new();
}

/// <summary>How much of a group runs now.</summary>
public enum GroupState { Empty, Stopped, Partly, Running }

/// <summary>What Start, Stop all and Switch do for a group. Plans only: nothing here starts or stops anything.</summary>
public static class ModelGroups
{
    public const int MaxName = 40;

    /// <summary>The group's models that still exist, in the group's order.</summary>
    public static List<ServerNow> Members(ModelGroup group, IEnumerable<ServerNow> servers)
    {
        var byId = servers.GroupBy(s => s.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return group.Models.Distinct(StringComparer.Ordinal).Select(id => byId.GetValueOrDefault(id)).OfType<ServerNow>().ToList();
    }

    public static GroupState State(ModelGroup group, IEnumerable<ServerNow> servers)
    {
        var members = Members(group, servers);
        if (members.Count == 0) return GroupState.Empty;
        int running = members.Count(m => m.Running);
        return running == 0 ? GroupState.Stopped : running == members.Count ? GroupState.Running : GroupState.Partly;
    }

    /// <summary>
    /// The groups in use: those whose models all run, and those started here (<paramref name="started"/>) while any of
    /// their models still runs. With none, the one last started, so its models can start on demand again.
    /// </summary>
    public static List<ModelGroup> InUse(IReadOnlyList<ModelGroup> groups, IEnumerable<ServerNow> servers, IReadOnlySet<string> started, string? last)
    {
        var list = servers.ToList();
        var used = groups.Where(g => State(g, list) is var s && (s == GroupState.Running || (s == GroupState.Partly && started.Contains(g.Id)))).ToList();
        if (used.Count == 0 && groups.FirstOrDefault(g => g.Id == last) is { } l) used.Add(l);
        return used;
    }

    /// <summary>
    /// The group whose rules a start follows, and whose other models may stop for it: the first one in use that has the
    /// model, else the first that has it, in the user's order. Only among <paramref name="allowed"/> (a connection's own).
    /// </summary>
    public static ModelGroup? ForStart(string modelId, IEnumerable<ModelGroup> inUse, IReadOnlyCollection<ModelGroup> allowed) =>
        inUse.FirstOrDefault(g => allowed.Contains(g) && g.Models.Contains(modelId)) ?? allowed.FirstOrDefault(g => g.Models.Contains(modelId));

    /// <summary>Start: the group's stopped models. Stops nothing.</summary>
    public static SwitchPlan Start(ModelGroup group, IEnumerable<ServerNow> servers)
    {
        var members = Members(group, servers);
        return new SwitchPlan(Array.Empty<ServerNow>(), members.Where(m => !m.Running).ToList(), members.Where(m => m.Running).ToList());
    }

    /// <summary>
    /// Stop all: the group's running models, except ones another running group also uses (<see cref="SharedWith"/> names
    /// those). A group counts as running when all its models run.
    /// </summary>
    /// <param name="started">Groups the user or an app started, by id.</param>
    public static SwitchPlan Stop(ModelGroup group, IEnumerable<ServerNow> servers, IEnumerable<ModelGroup> groups, IReadOnlySet<string>? started = null)
    {
        var list = servers.ToList();
        var running = Members(group, list).Where(m => m.Running).ToList();
        var shared = running.Where(m => SharedWith(m.Id, group, list, groups, started).Count > 0).ToList();
        return new SwitchPlan(running.Except(shared).ToList(), Array.Empty<ServerNow>(), shared);
    }

    /// <summary>
    /// The other groups in use that need this model: those that were started, even while only some of their models run (one
    /// may still be loading, or have crashed), and those that run in full, unless made only of this group's models.
    /// </summary>
    public static List<ModelGroup> SharedWith(string modelId, ModelGroup group, IReadOnlyList<ServerNow> servers, IEnumerable<ModelGroup> groups, IReadOnlySet<string>? started = null)
    {
        var mine = group.Models.ToHashSet(StringComparer.Ordinal);
        return groups.Where(g => g != group && g.Models.Contains(modelId) && (started?.Contains(g.Id) == true
                                 || (State(g, servers) == GroupState.Running && Members(g, servers).Any(m => !mine.Contains(m.Id))))).ToList();
    }

    /// <summary>Switch: stops every running model that isn't in the group, then starts the group's stopped ones.</summary>
    public static SwitchPlan Switch(ModelGroup group, IEnumerable<ServerNow> servers)
    {
        var list = servers.ToList();
        var start = Start(group, list);
        var mine = group.Models.ToHashSet(StringComparer.Ordinal);
        return start with { Stop = list.Where(s => s.Running && !mine.Contains(s.Id)).ToList() };
    }

    /// <summary>"Runs 2 of 3", "Running", "Stopped" or "No models yet": the card's state in words.</summary>
    public static string StateText(ModelGroup group, IEnumerable<ServerNow> servers)
    {
        var members = Members(group, servers);
        return State(group, members) switch
        {
            GroupState.Empty => "No models yet",
            GroupState.Running => "Running",
            GroupState.Partly => $"{members.Count(m => m.Running)} of {members.Count} running",
            _ => "Stopped",
        };
    }

    /// <summary>GPU memory all of the group's models take together, and whether every size is known.</summary>
    public static (long Bytes, bool Known) Memory(ModelGroup group, IEnumerable<ServerNow> servers)
    {
        long bytes = 0; bool known = true;
        foreach (var m in Members(group, servers))
        {
            if (m.Running && m.GpuBytes > 0) bytes += m.GpuBytes;
            else if (m.Estimate is { } e) bytes += e.Bytes;
            else known = false;
        }
        return (bytes, known);
    }

    /// <summary>Whether starting these models would pass what's free. Null when a size or the GPU's total isn't known.</summary>
    public static bool? Fits(SwitchPlan plan, MemoryPlan? memory)
    {
        if (memory is not { Total: > 0 } m) return null;
        long need = plan.Start.Sum(s => s.Estimate?.Bytes ?? 0) - plan.Stop.Sum(s => s.GpuBytes);
        if (need > m.Free) return false;
        return plan.Start.Any(s => s.Estimate is null) ? null : true;
    }

    /// <summary>Why a name can't be used, or null.</summary>
    public static string? NameProblem(string? name, IEnumerable<ModelGroup> groups, ModelGroup? except = null)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) return "A group needs a name.";
        if (n.Length > MaxName) return $"Use at most {MaxName} characters.";
        if (n.Any(char.IsControl)) return "Use a name on one line.";
        return groups.Any(g => g != except && string.Equals(g.Name, n, StringComparison.OrdinalIgnoreCase)) ? $"There's already a group called \"{n}\"." : null;
    }

    /// <summary>"coding", "coding-2"...: an id no other group has. It stays the same when the group is renamed.</summary>
    public static string NewId(string name, IEnumerable<ModelGroup> groups)
    {
        var slug = new string(name.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        if (slug.Length == 0) slug = "group";
        var taken = groups.Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
        if (!taken.Contains(slug)) return slug;
        for (int i = 2; ; i++) if (!taken.Contains($"{slug}-{i}")) return $"{slug}-{i}";
    }

    /// <summary>Every group loses a model's settings that were deleted. Returns the groups that had them, with the place (for Undo).</summary>
    public static List<(ModelGroup Group, int At)> Forget(IEnumerable<ModelGroup> groups, string modelId)
    {
        var had = new List<(ModelGroup, int)>();
        foreach (var g in groups)
        {
            int at = g.Models.IndexOf(modelId);
            if (at < 0) continue;
            had.Add((g, at));
            g.Models.RemoveAll(id => id == modelId);
        }
        return had;
    }

    /// <summary>Undo of <see cref="Forget"/>: the model is back in the groups that still exist, where it was.</summary>
    public static void PutBack(IEnumerable<(ModelGroup Group, int At)> had, string modelId)
    {
        foreach (var (g, at) in had)
            if (!g.Models.Contains(modelId)) g.Models.Insert(Math.Clamp(at, 0, g.Models.Count), modelId);
    }
}
