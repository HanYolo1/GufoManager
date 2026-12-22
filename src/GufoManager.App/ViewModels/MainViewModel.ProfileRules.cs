using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// 0.53.0, profile rules: when a rule starts to apply, its profile is suggested (a line by the profile buttons and a
/// notification, no buttons in it). A rule with "Switch on its own" switches by itself, unless that would stop a
/// server in use or push GPU memory past the warning; then it's only suggested. Every switch goes to Activity with Undo.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Set by the app: edits the rules; returns the new list, or null when cancelled.</summary>
    public Func<IReadOnlyList<ProfileRule>, IReadOnlyList<TaskProfile>, List<ProfileRule>?> EditRules { get; set; } = (_, _) => null;

    private readonly HashSet<string> _activeRules = new();
    private DateTime _rulesAt;

    /// <summary>"From 9:00 to 18:00 on weekdays: the rule suggests Coding."</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasRuleSuggestion))] private string _ruleSuggestion = "";
    private TaskProfile? _suggested;
    /// <summary>After a rule switched on its own: the servers that ran before, for "Switch back" (lasts until dismissed).</summary>
    private List<string>? _switchBack;
    private bool _rulesStarted;
    public bool HasRuleSuggestion => RuleSuggestion.Length > 0;
    /// <summary>"Switch..." for a suggestion, "Switch back..." after a rule switched on its own.</summary>
    [ObservableProperty] private string _ruleAction = "Switch...";

    [RelayCommand]
    private void EditProfileRules()
    {
        var s = _host.Settings;
        if (s.Profiles.Count == 0) { Shell.Info("Save a profile first: rules choose between profiles."); return; }
        var before = s.ProfileRules.Select(Copy).ToList();
        if (EditRules(before.Select(Copy).ToList(), s.Profiles) is not { } after) return;
        s.ProfileRules = after;
        _host.Save();
        _activeRules.RemoveWhere(id => after.All(r => r.Id != id));
        UndoBar.Instance.Offer($"Profile rules saved ({after.Count} rule{(after.Count == 1 ? "" : "s")}, {after.Count(r => r.SwitchOnItsOwn && r.Enabled)} switching on their own).",
            () => { s.ProfileRules = before; _host.Save(); });
    }

    private static ProfileRule Copy(ProfileRule r) => new()
    {
        Id = r.Id, ProfileId = r.ProfileId, When = r.When, From = r.From, To = r.To, Days = r.Days.ToList(), SwitchOnItsOwn = r.SwitchOnItsOwn, Enabled = r.Enabled,
    };

    [RelayCommand]
    private async Task AcceptRuleSuggestion()
    {
        var p = _suggested;
        var back = _switchBack;
        DismissRuleSuggestion();
        if (back is not null) _host.Activity.Record(await SwitchBackAsync(back, ask: true) ? "Switched back to what ran before a profile rule's switch" : "Didn't switch back");
        else if (p is not null) await SwitchProfile(p);   // the usual preview and question
    }

    [RelayCommand]
    private void DismissRuleSuggestion() { RuleSuggestion = ""; _suggested = null; _switchBack = null; }

    /// <summary>Called from the poll loop: every 30 seconds, whether a rule started to apply.</summary>
    private async Task CheckProfileRulesAsync(DateTime now)
    {
        var s = _host.Settings;
        if (_host.Servers.StartsHeld) return;   // 0.65.4: a Gufo update is swapping versions: look again after it
        if (s.ProfileRules.Count == 0 || !Clock.Due(_rulesAt, now, TimeSpan.FromSeconds(30))) return;
        _rulesAt = now;
        bool? onBattery = PowerState.OnBattery();
        // The first check after start only suggests: a rule that already applies when Gufo Manager starts (with
        // Windows, say) never switches by itself over the servers that start with it.
        bool atStart = !_rulesStarted;
        _rulesStarted = true;
        if (ProfileRules.Check(s.ProfileRules, s.Profiles, now, onBattery, _activeRules) is not { } due || _switching) return;

        var plan = ProfileSwitch.Plan(due.Profile, ServersNow());
        if (plan.NothingToDo) return;
        var when = char.ToUpperInvariant(due.Why[0]) + due.Why[1..];
        bool overMemory = _memory is { Total: > 0 } m && ProfileSwitch.UsedAfter(plan, Math.Max(m.Used, m.ServersBytes)) * 100.0 / m.Total >= m.WarnPercent;
        if (due.Rule.SwitchOnItsOwn && !plan.CutsSomethingOff && !overMemory && !atStart)
        {
            var before = ServersNow(details: false).Where(x => x.Running).Select(x => x.Id).ToList();
            var errors = await RunSwitchAsync(due.Profile, plan);
            _host.RaiseNotify("Switched profile", (errors.Cancelled ? $"{when}: switching to \"{due.Profile.Name}\" (a profile rule) was cancelled {errors.CancelledNote}." :
                $"{when}: switched to \"{due.Profile.Name}\" on its own (a profile rule).") + " \"Switch back\" by the profile buttons undoes it." +
                (errors.Count > 0 ? " Some servers didn't start: " + string.Join("; ", errors) : ""), problem: errors.Count > 0);
            // A lasting way back by the profile buttons, and the Undo bar unless the user is waiting on another Undo.
            _suggested = null;
            _switchBack = before;
            RuleAction = "Switch back...";
            RuleSuggestion = $"{when}: a profile rule switched to \"{due.Profile.Name}\" on its own.";
            UndoBar.Instance.Offer($"Switched to \"{due.Profile.Name}\" ({due.Why}, a profile rule).", () => SwitchBackAsync(before, ask: false), automatic: true);
            await PollAsync();
            return;
        }
        var why = !due.Rule.SwitchOnItsOwn ? ""
            : atStart ? " It doesn't switch on its own right after Gufo Manager starts."
            : plan.CutsSomethingOff ? " It didn't switch on its own: that would stop a server in use."
            : " It didn't switch on its own: GPU memory would pass your warning.";
        _switchBack = null;
        RuleAction = "Switch...";
        _suggested = due.Profile;
        RuleSuggestion = $"{when}: a profile rule suggests \"{due.Profile.Name}\".{why}";
        _host.RaiseNotify("Profile suggested", RuleSuggestion);
    }

    /// <summary>Undo of a rule's switch: runs again the servers that ran before (stopping the ones it started).</summary>
    /// <summary>True once the servers that ran before run again (or already did); false when declined or busy.</summary>
    private async Task<bool> SwitchBackAsync(List<string> ids, bool ask)
    {
        var back = new TaskProfile { Id = "", Name = "what ran before", Servers = ids };
        var plan = ProfileSwitch.Plan(back, ServersNow());
        if (plan.NothingToDo) return true;
        if (_switching) { Shell.Info("Another switch is running; try again when it's done.", "Switch back"); return false; }
        if (plan.CutsSomethingOff ? !Shell.ConfirmRisky(ProfileSwitch.Preview(back.Name, plan, _memory), "Switch back")
            : ask && !Shell.Confirm(ProfileSwitch.Preview(back.Name, plan, _memory), "Switch back")) return false;
        var errors = await RunSwitchAsync(back, plan);
        await PollAsync();
        if (errors.Count == 0) return true;
        await OfferRetryAsync("Switched back, but some servers didn't start", errors);
        return false;
    }
}
