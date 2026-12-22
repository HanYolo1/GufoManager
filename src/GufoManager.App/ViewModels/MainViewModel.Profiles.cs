using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;
/// <summary>Task profiles and Stop all: switching sets of servers in one go.</summary>
public sealed partial class MainViewModel
{
    // ---- Task profiles: named sets of servers, switched in one go (Server page and tray menu)
    public System.Collections.ObjectModel.ObservableCollection<ProfileChip> ProfileChips { get; } = new();
    public bool HasProfiles => ProfileChips.Count > 0;
    /// <summary>"Switching to Coding: stopping the text server..." while a switch runs.</summary>
    [ObservableProperty] private string _switchText = "";
    private bool _switching;
    private string _chipsKey = "";
    private DateTime _chipsAt;
    private Dictionary<int, long> _lastGpu = new();
    /// <summary>The gufo processes at the last poll (0.56.0: for the context and sessions a measured server runs with).</summary>
    private IReadOnlyList<GufoProcess> _lastProcs = Array.Empty<GufoProcess>();

    /// <summary>Every managed server as it is now, for planning a switch and saving a profile.</summary>
    private List<ServerNow> ServersNow(bool details = true)
    {
        var s = _host.Settings;
        var now = DateTime.Now;
        string? Busy(string log, int port)
        {
            if (!details) return null;
            var parts = new List<string>();
            if (GufoLog.OpenRequestsIn(log) is { Count: > 0 } open) parts.Add(GufoLog.Describe(open));
            if (_host.Users.Current(port) is not null) parts.Add(_host.Users.Text(port, now));
            return parts.Count == 0 ? null : string.Join("; ", parts);
        }
        MemoryEstimate? Estimate(ServerProfile p) => !details ? null : MemoryPlan.Estimate(p.Model, s.MeasuredGpuBytes, Models.FileBytes(p.Model), Models.Streams(p.Model));
        // The context a running text setup uses now (0: not text, or the model's own).
        static int Ctx(ServerProfile p) => p.Kind == ServerKind.Llm && !p.IsOtherEngine ? p.StartContext : 0;
        var list = new List<ServerNow>();
        var t = TextServer;
        bool textRunning = t.IsManagedRunning;
        // Redesign: each setup by its own name (the model's, or "Qwen4 35B · long" for a second setup)
        list.Add(new ServerNow(t.Profile.Id, Name(t.Profile), textRunning,
            textRunning ? Busy(t.LogFile, t.Profile.Port) : null,
            t.Pid is { } tp ? _lastGpu.GetValueOrDefault(tp) : 0, Estimate(t.Profile), t.Profile.LoadSeconds, Ctx(t.Profile), t.Profile.Context));
        foreach (var r in OtherServers.Rows.Where(r => r.Profile is not null).ToList())
            list.Add(new ServerNow(r.Profile!.Id, Name(r.Profile), r.IsRunning,
                r.IsRunning ? Busy(s.LogFileFor(r.Profile), r.Port) : null,
                r.Pid is { } pid ? _lastGpu.GetValueOrDefault(pid) : 0, Estimate(r.Profile), r.Profile.LoadSeconds, Ctx(r.Profile), r.Profile.Context));
        return list;
    }

    /// <summary>The profile buttons, rebuilt when a profile or what runs changes (the one that matches is marked).</summary>
    private void RefreshProfileChips()
    {
        var profiles = _host.Settings.Profiles;
        var now = profiles.Count == 0 ? new List<ServerNow>() : ServersNow(details: false);
        var chips = profiles.Select(p => new ProfileChip(p, p.Name, ProfileSwitch.Matches(p, now),
            p.Servers.Count == 0 ? "Runs no Gufo Manager servers" : "Runs: " + string.Join(", ",
                p.Servers.Select(id => now.FirstOrDefault(x => x.Id == id)?.Name).OfType<string>().DefaultIfEmpty("(its servers were removed)")))).ToList();
        var key = string.Join("|", chips.Select(c => $"{c.Profile.Id}:{c.Name}:{c.IsActive}:{c.Tip}"));
        if (key == _chipsKey) return;
        _chipsKey = key;
        ProfileChips.Clear();
        foreach (var c in chips) ProfileChips.Add(c);
        OnPropertyChanged(nameof(HasProfiles));
        RefreshProfileCards(now);
    }

    [RelayCommand]
    private async Task SwitchProfile(object? arg)
    {
        var profile = arg switch { ProfileChip c => c.Profile, TaskProfile p => p, _ => null };
        if (profile is null || _switching) return;
        if (_host.Servers.StartsHeld) { Shell.Info(ServerManager.StartsHeldText); return; }
        if (_memory is null || Clock.Due(_memoryAt, DateTime.Now, TimeSpan.FromSeconds(15)))
            ApplyMemory(GpuMemory.AdapterUsed(), GpuMemory.ByProcess());
        var plan = ProfileSwitch.Plan(profile, ServersNow());
        if (plan.NothingToDo) { Shell.Info($"What runs now is already \"{profile.Name}\"."); return; }
        var question = ProfileSwitch.Preview(profile.Name, plan, _memory);
        bool risky = plan.CutsSomethingOff || (_memory is { Total: > 0 } m && ProfileSwitch.UsedAfter(plan, Math.Max(m.Used, m.ServersBytes)) * 100.0 / m.Total >= m.WarnPercent);
        // Redesign: the preview can be turned off; a switch that cuts something off or passes the memory warning still asks.
        if ((risky || _host.Settings.AskBeforeSwitch) && !(risky ? Shell.ConfirmRisky(question, "Switch profile") : Shell.Confirm(question, "Switch profile"))) return;
        if (!risky && !_host.Settings.AskBeforeSwitch) _host.Activity.Record($"Switching to {profile.Name} (without asking, as set on the Profiles page)");

        var errors = await RunSwitchAsync(profile, plan);
        await PollAsync();
        if (errors.Cancelled)
        {
            if (errors.Count > 0) await OfferRetryAsync($"Switching to \"{profile.Name}\" was cancelled {errors.CancelledNote}, and some servers didn't start", errors);
            else Shell.Info($"Switching to \"{profile.Name}\" was cancelled {errors.CancelledNote}. What already stopped or started stays so.", "Switch profile");
            return;
        }
        // One note for the whole switch: now, or once the servers it started have loaded.
        if (errors.Count == 0)
        {
            if (errors.StartedIds.Count == 0) _host.NotifyIfAway("Switched profile", $"Now running \"{profile.Name}\".", Pages.Server);
            else OtherServers.WatchSwitch(profile.Name, errors.StartedIds);
        }
        if (errors.Count > 0) await OfferRetryAsync($"Switched to \"{profile.Name}\", but some servers didn't start", errors);
    }

    /// <summary>
    /// "Stop all": one question for the servers Gufo Manager runs (what stops, what that cuts off), then, only if
    /// other apps' servers run, a second one for those (No keeps them). The same stops as a profile switch.
    /// </summary>
    [RelayCommand]
    private async Task StopAll()
    {
        if (_switching) return;
        var plan = ProfileSwitch.StopAll(ServersNow());
        var outside = OtherServers.OutsideRunning();
        var outsideNames = outside.Select(r => $"{r.KindTitle} on port {r.Port} ({r.Model}), {r.StartedBy}").ToList();
        if (plan.Stop.Count == 0 && outside.Count == 0) { Shell.Info("No servers are running."); return; }
        bool stopManaged = false;
        if (plan.Stop.Count > 0)
        {
            var question = ProfileSwitch.StopAllPreview(plan, outsideNames);
            stopManaged = plan.CutsSomethingOff ? Shell.ConfirmRisky(question, "Stop all") : Shell.Confirm(question, "Stop all");
            if (!stopManaged) return;
        }
        bool stopOutside = outside.Count > 0 && Shell.ConfirmRisky(ProfileSwitch.StopOutsidePreview(outsideNames), "Stop servers started elsewhere");

        _host.Activity.Record($"Stop all: {plan.Stop.Count} server(s) Gufo Manager runs" + (stopOutside ? $", {outside.Count} started elsewhere" : ""));
        _switching = true;
        try
        {
            if (stopManaged)
                foreach (var s in plan.Stop)
                {
                    SwitchText = $"Stopping {s.Name}...";
                    if (s.Id == TextServer.Profile.Id) await TextServer.StopForSwitchAsync();
                    else if (OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == s.Id) is { } row) await OtherServers.StopForSwitchAsync(row);
                }
            if (stopOutside)
                foreach (var r in outside)
                {
                    SwitchText = $"Stopping {r.KindTitle} on port {r.Port}...";
                    try { await OtherServers.StopOutsideForAllAsync(r); }
                    catch (Exception e) { Shell.Error($"Couldn't stop the {r.KindTitle} server on port {r.Port}: {ErrorHints.Explain(e)}"); }
                }
        }
        finally { _switching = false; SwitchText = ""; _chipsKey = ""; }
        await PollAsync();
    }

    /// <summary>0.65.0: a switch is running and Cancel can stop it before its next step.</summary>
    [ObservableProperty] private bool _switchCancellable;
    private bool _switchCancelled;

    /// <summary>0.65.0: stops a profile switch before its next step; what already stopped or started stays so.</summary>
    [RelayCommand] private void CancelSwitch() { _switchCancelled = true; SwitchText = "Cancelling after this step..."; }

    /// <summary>0.64.0: a switch's error lines, with the ids of the servers that didn't start (for Try again; kept per switch, not shared).</summary>
    private sealed class SwitchErrors : List<string>
    {
        public List<string> FailedIds { get; } = new();
        /// <summary>0.65.0: Cancel stopped the switch; what is left says after how many steps.</summary>
        public string? CancelledNote { get; set; }
        public bool Cancelled => CancelledNote is not null;
        /// <summary>Other servers this switch started (not the text server), for one "ready" note once they've loaded.</summary>
        public List<string> StartedIds { get; } = new();
    }

    /// <summary>
    /// 0.64.0: after servers didn't start: Try again (starts just those again), Open log (the first one's log) or Close.
    /// Each retry is written to Activity.
    /// </summary>
    private async Task OfferRetryAsync(string heading, SwitchErrors errors)
    {
        if (errors.Count == 0) return;
        if (errors.FailedIds.Count == 0) { Shell.Error($"{heading}:\n\n{string.Join("\n", errors)}"); return; }   // nothing to try again
        while (errors.Count > 0 && errors.FailedIds.Count > 0)
        {
            var ids = errors.FailedIds;
            OtherServerRow[] Rows() => ids.Select(id => OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == id)).OfType<OtherServerRow>().ToArray();
            var log = Rows().Select(r => r.Profile is { } p ? _host.Settings.LogFileFor(p) : null).FirstOrDefault(f => f is not null && File.Exists(f));
            var buttons = log is null ? new[] { "Try again", "Close" } : new[] { "Try again", "Open log", "Close" };
            var pick = Shell.AskButtons("Gufo Manager", $"{heading}:\n\n{string.Join("\n", errors)}", buttons);
            if (buttons[pick] == "Open log") { Shell.OpenFile(log!); continue; }
            if (buttons[pick] != "Try again") return;
            if (_switching) { Shell.Info("Another switch is running; try again when it's done."); return; }
            var next = new SwitchErrors();
            _switching = true;
            try
            {
                // The rows again, after the question: a poll may have rebuilt the list meanwhile.
                foreach (var r in Rows())
                {
                    if (r.IsRunning) continue;
                    SwitchText = $"Starting {r.KindTitle} again...";
                    var err = await Task.Run(() => OtherServers.StartForSwitch(r));
                    _host.Activity.Record($"Tried again to start {r.KindTitle} on port {r.Port}" + (err is null ? "" : $": {err}"), problem: err is not null);
                    if (err is not null) { next.FailedIds.Add(r.Profile!.Id); next.Add($"{r.KindTitle}: {err}"); }
                }
            }
            finally { _switching = false; SwitchText = ""; }
            errors = next;
            heading = "Still didn't start";
            await PollAsync();
        }
    }

    /// <summary>Stops and starts what a switch plan says (already agreed to); returns the servers that didn't start.</summary>
    private async Task<SwitchErrors> RunSwitchAsync(TaskProfile profile, SwitchPlan plan)
    {
        _host.Activity.Record(profile.Id.Length > 0 ? $"Switched to the profile {profile.Name}" : "Switched back to what ran before");
        var lastBefore = _host.Settings.LastProfileId;
        bool completed = false;
        if (profile.Id.Length > 0) _host.Settings.LastProfileId = profile.Id; // 0.46.0: the Gateway's profile while what runs matches none
        _switching = true;
        var errors = new SwitchErrors();
        int total = plan.Stop.Count + plan.Start.Count, step = 0;
        _switchCancelled = false;
        SwitchCancellable = total > 1;
        bool Cancelled()
        {
            if (!_switchCancelled) return false;
            _host.Activity.Record($"Switching to {profile.Name} cancelled after {step} of {total} steps; what already stopped or started stays so");
            errors.CancelledNote = $"after {step} of {total} steps";
            return true;
        }
        try
        {
            foreach (var s in plan.Stop)
            {
                if (Cancelled()) return errors;
                SwitchText = $"Switching to {profile.Name}, {++step} of {total}: stopping {s.Name}...";
                if (s.Id == TextServer.Profile.Id) await TextServer.StopForSwitchAsync();
                else if (OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == s.Id) is { } row) await OtherServers.StopForSwitchAsync(row);
            }
            foreach (var s in plan.Start)
            {
                if (Cancelled()) return errors;
                SwitchText = $"Switching to {profile.Name}, {++step} of {total}: starting {s.Name}...";
                // Redesign: the profile's own context for this setup, kept while it runs for the profile
                // (any later start, by hand, by an app or after a crash, uses the setup's own: ServerManager.Start)
                var sp = _host.Settings.FindServer(s.Id);
                if (sp is not null) { sp.RunContext = profile.Context.GetValueOrDefault(s.Id); sp.ProfileStart = true; }
                try
                {
                    if (s.Id == TextServer.Profile.Id) await TextServer.StartForSwitchAsync();
                    else if (OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == s.Id) is { } row &&
                             await Task.Run(() => OtherServers.StartForSwitch(row)) is { } err)
                    {
                        errors.Add($"{s.Name}: {err}");
                        errors.FailedIds.Add(s.Id);
                    }
                    else if (s.Id != TextServer.Profile.Id) errors.StartedIds.Add(s.Id);
                }
                finally { if (sp is not null) sp.ProfileStart = false; }
            }
            completed = true;
        }
        finally
        {
            // Cancelled, or a step threw: that profile never fully ran, so the Gateway doesn't take it as the current one.
            if (!completed) _host.Settings.LastProfileId = lastBefore;
            _switching = false; SwitchCancellable = false; SwitchText = ""; _chipsKey = "";
        }
        return errors;
    }

    [RelayCommand]
    private void RenameProfile(object? arg)
    {
        if (ChipFor(arg) is not { } chip) return;
        if (chip is null || Shell.AskText("Rename profile", "New name:", chip.Name) is not { } name) return;
        if (_host.Settings.Profiles.Any(p => p != chip.Profile && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        { Shell.Info($"There's already a profile called \"{name}\"."); return; }
        chip.Profile.Name = name;
        _host.Save(); _chipsKey = ""; RefreshProfileChips();
    }

    [RelayCommand]
    private void DeleteProfile(object? arg)
    {
        var chip = ChipFor(arg);
        if (chip is null || !UndoBar.Instance.Proceed($"Delete the profile \"{chip.Name}\"? The models and their setups stay.", "Delete profile")) return;
        DeleteProfileCore(chip.Profile, "");
    }

    /// <summary>The delete itself, with Activity (<paramref name="how"/>: who, for MCP) and Undo.</summary>
    private void DeleteProfileCore(TaskProfile profile, string how)
    {
        var profiles = _host.Settings.Profiles;
        int at = profiles.IndexOf(profile);
        bool wasStartup = _host.Settings.StartupProfileId == profile.Id;
        bool wasLast = _host.Settings.LastProfileId == profile.Id;
        var rules = _host.Settings.ProfileRules.Where(r => r.ProfileId == profile.Id).ToList();
        profiles.Remove(profile);
        if (wasStartup) _host.Settings.StartupProfileId = null;
        if (wasLast) _host.Settings.LastProfileId = null;
        _host.Settings.ProfileRules.RemoveAll(rules.Contains);   // its rules go with it (Undo brings them back)
        _host.Save(); _chipsKey = ""; RefreshProfileChips();
        _host.Activity.Record($"Deleted the profile {profile.Name}{how}" + (rules.Count > 0 ? $" and its {(rules.Count == 1 ? "rule" : rules.Count + " rules")}" : ""));
        UndoBar.Instance.Offer($"Deleted the profile \"{profile.Name}\". Its models are unchanged.", () =>
        {
            if (!profiles.Contains(profile)) profiles.Insert(Math.Clamp(at, 0, profiles.Count), profile);
            if (wasStartup) _host.Settings.StartupProfileId = profile.Id;
            if (wasLast) _host.Settings.LastProfileId = profile.Id;
            foreach (var r in rules) if (!_host.Settings.ProfileRules.Contains(r)) _host.Settings.ProfileRules.Add(r);
            _host.Save(); _chipsKey = ""; RefreshProfileChips();
            _host.Activity.Record($"Undid deleting the profile {profile.Name}");
        });
    }

    /// <summary>The tray menu's Profiles submenu.</summary>
    public IReadOnlyList<TrayProfile> TrayProfiles()
    {
        RefreshProfileChips();
        return ProfileChips.Select(c => new TrayProfile(c.Name, c.IsActive, () => _ = SwitchProfile(c))).ToList();
    }
}
