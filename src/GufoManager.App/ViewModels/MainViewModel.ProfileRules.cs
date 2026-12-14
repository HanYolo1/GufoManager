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
    public bool HasRuleSuggestion => RuleSuggestion.Length > 0;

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
        DismissRuleSuggestion();
        if (p is not null) await SwitchProfile(p);   // the usual preview and question
    }

    [RelayCommand]
    private void DismissRuleSuggestion() { RuleSuggestion = ""; _suggested = null; }

    /// <summary>Called from the poll loop: every 30 seconds, whether a rule started to apply.</summary>
    private async Task CheckProfileRulesAsync(DateTime now)
    {
        var s = _host.Settings;
        if (s.ProfileRules.Count == 0 || now - _rulesAt < TimeSpan.FromSeconds(30)) return;
        _rulesAt = now;
        var power = PowerState.Current();
        bool? onBattery = power.StartsWith("on battery", StringComparison.Ordinal) ? true : power.StartsWith("plugged in", StringComparison.Ordinal) ? false : null;
        if (ProfileRules.Check(s.ProfileRules, s.Profiles, now, onBattery, _activeRules) is not { } due || _switching) return;

        var plan = ProfileSwitch.Plan(due.Profile, ServersNow());
        if (plan.NothingToDo) return;
        var when = char.ToUpperInvariant(due.Why[0]) + due.Why[1..];
        bool overMemory = _memory is { Total: > 0 } m && ProfileSwitch.UsedAfter(plan, Math.Max(m.Used, m.ServersBytes)) * 100.0 / m.Total >= m.WarnPercent;
        if (due.Rule.SwitchOnItsOwn && !plan.CutsSomethingOff && !overMemory)
        {
            var before = ServersNow(details: false).Where(x => x.Running).Select(x => x.Id).ToList();
            var errors = await RunSwitchAsync(due.Profile, plan);
            _host.RaiseNotify("Switched profile", $"{when}: switched to \"{due.Profile.Name}\" on its own (a profile rule). Undo switches back." +
                (errors.Count > 0 ? " Some servers didn't start: " + string.Join("; ", errors) : ""), problem: errors.Count > 0);
            UndoBar.Instance.Offer($"Switched to \"{due.Profile.Name}\" ({due.Why}, a profile rule).", () => _ = SwitchBackAsync(before));
            await PollAsync();
            return;
        }
        var why = !due.Rule.SwitchOnItsOwn ? ""
            : plan.CutsSomethingOff ? " It didn't switch on its own: that would stop a server in use."
            : " It didn't switch on its own: GPU memory would pass your warning.";
        _suggested = due.Profile;
        RuleSuggestion = $"{when}: a profile rule suggests \"{due.Profile.Name}\".{why}";
        _host.RaiseNotify("Profile suggested", RuleSuggestion);
    }

    /// <summary>Undo of a rule's switch: runs again the servers that ran before (stopping the ones it started).</summary>
    private async Task SwitchBackAsync(List<string> ids)
    {
        var back = new TaskProfile { Id = "", Name = "what ran before", Servers = ids };
        var plan = ProfileSwitch.Plan(back, ServersNow());
        if (plan.NothingToDo || _switching) return;
        if (plan.CutsSomethingOff && !Shell.ConfirmRisky(ProfileSwitch.Preview(back.Name, plan, _memory), "Switch back")) return;
        await RunSwitchAsync(back, plan);
        await PollAsync();
    }
}
