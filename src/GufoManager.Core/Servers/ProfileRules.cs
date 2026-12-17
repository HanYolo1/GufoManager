using System.Globalization;

namespace GufoManager.Core.Servers;

public enum RuleWhen { Time, OnBattery, PluggedIn }

/// <summary>
/// 0.53.0: "Coding from 9:00 to 18:00 on weekdays", "Chat on battery". By default a rule only suggests its profile;
/// it switches by itself only when <see cref="SwitchOnItsOwn"/> is ticked for that rule.
/// </summary>
public sealed class ProfileRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string ProfileId { get; set; } = "";
    public RuleWhen When { get; set; } = RuleWhen.Time;
    /// <summary>For <see cref="RuleWhen.Time"/>: "09:00" to "18:00"; a window past midnight ("22:00" to "07:00") works too.</summary>
    public string From { get; set; } = "09:00";
    public string To { get; set; } = "18:00";
    /// <summary>For <see cref="RuleWhen.Time"/>: only on these days (empty: every day).</summary>
    public List<DayOfWeek> Days { get; set; } = new();
    public bool SwitchOnItsOwn { get; set; }
    public bool Enabled { get; set; } = true;
}

/// <summary>A rule that just started to apply.</summary>
public sealed record RuleDue(ProfileRule Rule, TaskProfile Profile, string Why);

public static class ProfileRules
{
    public static readonly DayOfWeek[] Weekdays = { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };

    public static bool TryTime(string text, out TimeSpan t) =>
        TimeSpan.TryParseExact(text.Trim(), new[] { @"h\:mm", @"hh\:mm" }, CultureInfo.InvariantCulture, out t) && t < TimeSpan.FromDays(1);

    /// <summary>Whether a rule applies at this moment (onBattery null: Windows doesn't say, so power rules don't apply).</summary>
    public static bool Applies(ProfileRule r, DateTime now, bool? onBattery)
    {
        if (!r.Enabled) return false;
        switch (r.When)
        {
            case RuleWhen.OnBattery: return onBattery == true;
            case RuleWhen.PluggedIn: return onBattery == false;
        }
        if (!TryTime(r.From, out var from) || !TryTime(r.To, out var to) || from == to) return false;
        var t = now.TimeOfDay;
        bool inside = from < to ? t >= from && t < to : t >= from || t < to;
        if (!inside || r.Days.Count == 0) return inside;
        // Past midnight, the early hours belong to the day the window started.
        var day = from > to && t < to ? now.AddDays(-1).DayOfWeek : now.DayOfWeek;
        return r.Days.Contains(day);
    }

    /// <summary>
    /// The rules that started to apply since the last check (a rule counts once, when it starts: staying in a window
    /// or on battery doesn't suggest again). <paramref name="active"/> holds the ids that applied last time and is updated.
    /// When two start at once, the first in the list wins. Rules whose profile was deleted are skipped.
    /// </summary>
    public static RuleDue? Check(IReadOnlyList<ProfileRule> rules, IReadOnlyList<TaskProfile> profiles, DateTime now, bool? onBattery, ISet<string> active)
    {
        RuleDue? due = null;
        foreach (var r in rules)
        {
            bool applies = Applies(r, now, onBattery);
            bool started = applies && !active.Contains(r.Id);
            if (applies) active.Add(r.Id); else active.Remove(r.Id);
            if (started && due is null && profiles.FirstOrDefault(p => p.Id == r.ProfileId) is { } p)
                due = new RuleDue(r, p, Describe(r));
        }
        return due;
    }

    /// <summary>"from 9:00 to 18:00 on weekdays", "on battery".</summary>
    public static string Describe(ProfileRule r) => r.When switch
    {
        RuleWhen.OnBattery => "on battery",
        RuleWhen.PluggedIn => "when plugged in",
        _ => $"from {r.From} to {r.To}" + DaysText(r.Days),
    };

    private static string DaysText(List<DayOfWeek> days) =>
        days.Count == 0 || days.Count == 7 ? ""
        : days.Count == 5 && Weekdays.All(days.Contains) ? " on weekdays"
        : days.Count == 2 && days.Contains(DayOfWeek.Saturday) && days.Contains(DayOfWeek.Sunday) ? " at weekends"
        : " on " + string.Join(", ", days.OrderBy(d => ((int)d + 6) % 7).Select(d => CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedDayName(d)));
}
