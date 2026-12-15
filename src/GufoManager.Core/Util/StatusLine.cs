namespace GufoManager.Core.Util;

/// <summary>What the Overview's status line looks at.</summary>
/// <param name="Running">Servers running now (managed and started elsewhere).</param>
/// <param name="FreeBytes">GPU memory free now (null: not known).</param>
/// <param name="OverWarning">GPU memory past the user's warning.</param>
/// <param name="GufoUpdate">A newer Gufo ("0.43.0"), or null.</param>
/// <param name="AppUpdate">A newer Gufo Manager, or null.</param>
/// <param name="AppProblems">Apps whose settings don't match the servers (app names).</param>
/// <param name="ModelProblems">Models whose files failed their check.</param>
/// <param name="LowDisk">The models drive is nearly full: its free space, else null.</param>
public sealed record StatusFacts(int Running, long? FreeBytes, bool OverWarning, int WarnPercent, string? GufoUpdate, string? AppUpdate,
    IReadOnlyList<string> AppProblems, IReadOnlyList<string> ModelProblems, long? LowDisk);

/// <summary>Something that needs the user, with where to fix it.</summary>
/// <param name="Page">The page the button opens (MainViewModel's Pages numbers).</param>
public sealed record StatusItem(string Text, string Button, string PageName);

/// <summary>The line, and the items under it (none when all is well: the line is enough).</summary>
public sealed record StatusSummary(bool AllGood, string Line, IReadOnlyList<StatusItem> Items);

/// <summary>
/// 0.48.0: one line at the top of the Overview ("All good: 2 servers running, 18 GB free, no updates"). It opens
/// into a short list only when something needs the user: GPU memory past the warning, apps whose settings no longer
/// match, models that failed their check, a nearly full drive. Updates are mentioned in the line, never as a problem.
/// </summary>
public static class StatusLine
{
    public static StatusSummary Build(StatusFacts f)
    {
        var items = new List<StatusItem>();
        if (f.OverWarning)
            items.Add(new("GPU memory is past your " + f.WarnPercent + "% warning: a server may fail to load or slow down.", "See memory", "Server"));
        if (f.AppProblems.Count > 0)
            items.Add(new($"{Names(f.AppProblems)} {(f.AppProblems.Count == 1 ? "has" : "have")} settings that no longer match your servers.", "Fix on Connect apps", "Connect apps"));
        if (f.ModelProblems.Count > 0)
            items.Add(new($"{Names(f.ModelProblems)} failed {(f.ModelProblems.Count == 1 ? "its" : "their")} file check.", "Repair on Models", "Models"));
        if (f.LowDisk is { } free)
            items.Add(new($"The models drive is nearly full ({MemoryPlan.Gb(free)} free).", "Free up space", "Models"));

        var parts = new List<string>
        {
            f.Running switch { 0 => "no servers running", 1 => "1 server running", var n => $"{n} servers running" },
        };
        if (f.FreeBytes is { } b) parts.Add($"{MemoryPlan.Gb(b)} free");
        var updates = new[] { f.GufoUpdate is null ? null : "Gufo " + f.GufoUpdate, f.AppUpdate is null ? null : "Gufo Manager " + f.AppUpdate }.OfType<string>().ToList();
        parts.Add(updates.Count == 0 ? "no updates" : string.Join(" and ", updates) + (updates.Count == 1 ? " is" : " are") + " available");

        var line = items.Count == 0
            ? "All good: " + string.Join(", ", parts) + "."
            : (items.Count == 1 ? "1 thing needs you" : $"{items.Count} things need you") + ": " + string.Join(", ", parts) + ".";
        return new StatusSummary(items.Count == 0, line, items);
    }

    private static string Names(IReadOnlyList<string> names) => names.Count switch
    {
        1 => names[0],
        2 => names[0] + " and " + names[1],
        _ => $"{names[0]}, {names[1]} and {names.Count - 2} more",
    };
}
