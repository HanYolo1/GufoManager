using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;
/// <summary>groups and Stop all: switching sets of servers in one go.</summary>
/// <summary>What a group's plan is for, for the texts shown and written to Activity.</summary>
public enum GroupAction { Start, Stop, Switch }

public sealed partial class MainViewModel
{
    // ---- Groups: named sets of servers, switched in one go (Run page and tray menu)
    public System.Collections.ObjectModel.ObservableCollection<GroupChip> GroupChips { get; } = new();
    /// <summary>"Switching to Coding: stopping the text server..." while a switch runs.</summary>
    [ObservableProperty] private string _switchText = "";
    private bool _switching;
    private string _chipsKey = "";
    private DateTime _chipsAt;
    private Dictionary<int, long> _lastGpu = new();
    /// <summary>The gufo processes at the last poll (0.56.0: for the context and sessions a measured server runs with).</summary>
    private IReadOnlyList<GufoProcess> _lastProcs = Array.Empty<GufoProcess>();

    /// <summary>Every managed server as it is now, for planning a switch and saving a group.</summary>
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
        MemoryEstimate? Estimate(ServerProfile p) => !details ? null : EstimateFor(p);
        var list = new List<ServerNow>();
        var t = TextServer;
        bool textRunning = t.IsManagedRunning;
        // Redesign: each setup by its own name (the model's, or "Qwen4 35B · long" for a second setup)
        list.Add(new ServerNow(t.Profile.Id, Name(t.Profile), textRunning,
            textRunning ? Busy(t.LogFile, t.Profile.Port) : null,
            t.Pid is { } tp ? _lastGpu.GetValueOrDefault(tp) : 0, Estimate(t.Profile), t.Profile.LoadSeconds));
        foreach (var r in OtherServers.Rows.Where(r => r.Profile is not null).ToList())
            list.Add(new ServerNow(r.Profile!.Id, Name(r.Profile), r.IsRunning,
                r.IsRunning ? Busy(s.LogFileFor(r.Profile), r.Port) : null,
                r.Pid is { } pid ? _lastGpu.GetValueOrDefault(pid) : 0, Estimate(r.Profile), r.Profile.LoadSeconds));
        return list;
    }

    /// <summary>The group buttons, rebuilt when a group or what runs changes (the one that matches is marked).</summary>
    private void RefreshGroupChips()
    {
        var groups = _host.Settings.Groups;
        var now = groups.Count == 0 ? new List<ServerNow>() : ServersNow(details: false);
        var chips = groups.Select(p => new GroupChip(p, p.Name, ModelGroups.State(p, now) == GroupState.Running,
            p.Models.Count == 0 ? "Runs no Gufo Manager servers" : "Runs: " + string.Join(", ",
                p.Models.Select(id => now.FirstOrDefault(x => x.Id == id)?.Name).OfType<string>().DefaultIfEmpty("(its servers were removed)")))).ToList();
        var key = string.Join("|", groups.Select(g => $"{g.Id}:{g.Name}:{ModelGroups.StateText(g, now)}:{string.Join(",", g.Models)}")) + "|" + string.Join(",", now.Where(x => x.Running).Select(x => x.Id))
                  + "|" + string.Join(",", _host.Settings.Servers.Select(x => x.DisplayName)) + $"|{_memory?.Total}|{_host.Settings.StartupGroupId}"
                  + "|" + string.Join(",", groups.SelectMany(g => g.Models).Distinct().Where(id => _host.Settings.FindServer(id) is { } p && MissingNow(p, now)));
        if (key == _chipsKey) return;
        _chipsKey = key;
        GroupChips.Clear();
        foreach (var c in chips) GroupChips.Add(c);
        RefreshGroupCards(now);
    }

    [RelayCommand]
    private async Task SwitchGroup(object? arg)
    {
        var group = GroupOf(arg);
        if (group is null || _switching) return;
        if (_host.Servers.StartsHeld) { Shell.Info(ServerManager.StartsHeldText); return; }
        await FreshMemoryAsync();
        if (_switching) return;
        var plan = ModelGroups.Switch(group, ServersNow());
        if (plan.NothingToDo) { Shell.Info($"What runs now is already \"{group.Name}\"."); return; }
        if (!OkWithoutMissing(group, plan)) return;
        // Redesign: the preview can be turned off; a switch that cuts something off or passes the memory warning still asks.
        bool Ask(SwitchPlan p)
        {
            bool risky = p.CutsSomethingOff || PastWarning(p);
            if (!risky && !_host.Settings.AskBeforeSwitch) { _host.Activity.Record($"Switching to {group.Name} (without asking, as set on the Run page)"); return true; }
            var question = GroupSwitch.Preview(group.Name, p, _memory);
            return risky ? Shell.ConfirmRisky(question, "Switch group") : Shell.Confirm(question, "Switch group");
        }
        if (!Ask(plan) || await TurnForAsync(plan, () => ModelGroups.Switch(group, ServersNow()), Ask) is not { } go) return;
        SwitchErrors errors;
        using (go.Turn) errors = await RunPlanAsync(group, go.Plan);
        await PollAsync();
        if (errors.Cancelled)
        {
            if (errors.Count > 0) await OfferRetryAsync($"Switching to \"{group.Name}\" was cancelled {errors.CancelledNote}, and some servers didn't start", errors);
            else Shell.Info($"Switching to \"{group.Name}\" was cancelled {errors.CancelledNote}. What already stopped or started stays so.", "Switch group");
            return;
        }
        // One note for the whole switch: now, or once the servers it started have loaded.
        if (errors.Count == 0)
        {
            if (errors.StartedIds.Count == 0) _host.NotifyIfAway("Switched group", $"Now running \"{group.Name}\".", Pages.Server);
            else OtherServers.WatchSwitch(group.Name, errors.StartedIds);
        }
        if (errors.Count > 0) await OfferRetryAsync($"Switched to \"{group.Name}\", but some servers didn't start", errors);
    }

    /// <summary>A group's Start: starts what isn't running yet and leaves everything else alone. Asks only past the memory warning.</summary>
    [RelayCommand]
    private async Task StartGroup(object? arg)
    {
        if (GroupOf(arg) is not { } group || _switching) return;
        if (_host.Servers.StartsHeld) { Shell.Info(ServerManager.StartsHeldText); return; }
        await FreshMemoryAsync();
        if (_switching) return;
        var plan = ModelGroups.Start(group, ServersNow());
        if (plan.NothingToDo) return;
        bool Ask(SwitchPlan p) => !PastWarning(p) || Shell.ConfirmRisky(GroupSwitch.StartPreview(group.Name, p, _memory), "Start group");
        if (!Ask(plan) || await TurnForAsync(plan, () => ModelGroups.Start(group, ServersNow()), Ask) is not { } go) return;
        SwitchErrors errors;
        using (go.Turn) errors = await RunPlanAsync(group, go.Plan, GroupAction.Start);
        await PollAsync();
        if (errors.Count > 0) await OfferRetryAsync($"Some of \"{group.Name}\" didn't start", errors);
        else if (errors.StartedIds.Count > 0 && !errors.Cancelled) OtherServers.WatchSwitch(group.Name, errors.StartedIds);
    }

    /// <summary>A group's Stop: its running models, except ones another running group also uses. Asks only when it cuts something off.</summary>
    [RelayCommand]
    private async Task StopGroup(object? arg)
    {
        if (GroupOf(arg) is not { } group || _switching) return;
        var plan = ModelGroups.Stop(group, ServersNow(), _host.Settings.Groups, StartedGroups());
        if (plan.Stop.Count == 0)
        {
            if (plan.Keep.Count > 0) Shell.Info($"Another running group also uses {GroupSwitch.Join(plan.Keep.Select(k => k.Name).ToList())}, so nothing was stopped. Stop it from its own row instead.", "Stop group");
            return;
        }
        bool Ask(SwitchPlan p) => !p.CutsSomethingOff || Shell.ConfirmRisky(GroupSwitch.StopPreview(group.Name, p), "Stop group");
        if (!Ask(plan) || await TurnForAsync(plan, () => ModelGroups.Stop(group, ServersNow(), _host.Settings.Groups, StartedGroups()), Ask) is not { } go) return;
        using (go.Turn) await RunPlanAsync(group, go.Plan, GroupAction.Stop);
        await PollAsync();
    }

    private static ModelGroup? GroupOf(object? arg) => arg switch { GroupCard c => c.Group, GroupChip c => c.Group, ModelGroup g => g, _ => null };

    /// <summary>The queue's turn for a plan the user agreed to, asked about again if waiting for it changed what it would do.</summary>
    private async Task<(IDisposable Turn, SwitchPlan Plan)?> TurnForAsync(SwitchPlan agreed, Func<SwitchPlan> plan, Func<SwitchPlan, bool> ask)
    {
        // Other clicks and agents wait meanwhile, but not the start that has the turn now.
        using var stop = new CancellationTokenSource();
        _waiting = stop;
        _switching = true; SwitchText = "Waiting for a start that's under way..."; SwitchCancellable = true;
        try
        {
            return await GroupSwitch.TurnForAsync(_starts, agreed, PastWarning(agreed), async () =>
            {
                await FreshMemoryAsync();
                var now = plan();
                return (now, PastWarning(now));
            }, ask, stop.Token);
        }
        finally { _waiting = null; _switching = false; SwitchText = ""; SwitchCancellable = false; }
    }

    private bool PastWarning(SwitchPlan plan) =>
        _memory is { } now && WithPending(now) is { Total: > 0 } m && GroupSwitch.UsedAfter(plan, Math.Max(m.Used, m.ServersBytes)) * 100.0 / m.Total >= m.WarnPercent;

    /// <summary>
    /// "Stop all": one question for the servers Gufo Manager runs (what stops, what that cuts off), then, only if
    /// other apps' servers run, a second one for those (No keeps them). The same stops as a group switch.
    /// </summary>
    [RelayCommand]
    private async Task StopAll()
    {
        if (_switching) return;
        var plan = GroupSwitch.StopAll(ServersNow());
        IDisposable? turn = null;
        var outside = OtherServers.OutsideRunning();
        var outsideNames = outside.Select(r => $"{r.KindTitle} on port {r.Port} ({r.Model}), {r.StartedBy}").ToList();
        if (plan.Stop.Count == 0 && outside.Count == 0) { Shell.Info("No servers are running."); return; }
        bool stopManaged = false;
        if (plan.Stop.Count > 0)
        {
            bool Ask(SwitchPlan p)
            {
                var question = GroupSwitch.StopAllPreview(p, outsideNames);
                return p.CutsSomethingOff ? Shell.ConfirmRisky(question, "Stop all") : Shell.Confirm(question, "Stop all");
            }
            stopManaged = Ask(plan);
            if (!stopManaged) return;
        }
        bool stopOutside = outside.Count > 0 && Shell.ConfirmRisky(GroupSwitch.StopOutsidePreview(outsideNames), "Stop servers started elsewhere");
        if (stopManaged)
        {
            bool AskAgain(SwitchPlan p) => Shell.ConfirmRisky(GroupSwitch.StopAllPreview(p, outsideNames), "Stop all");
            if (await TurnForAsync(plan, () => GroupSwitch.StopAll(ServersNow()), AskAgain) is not { } go) return;
            (turn, plan) = go;
        }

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
        finally { _switching = false; SwitchText = ""; _chipsKey = ""; turn?.Dispose(); }
        await PollAsync();
    }

    /// <summary>0.65.0: a switch is running and Cancel can stop it before its next step.</summary>
    [ObservableProperty] private bool _switchCancellable;
    private bool _switchCancelled;
    /// <summary>Set while a switch waits its turn: Cancel ends that wait.</summary>
    private CancellationTokenSource? _waiting;

    /// <summary>0.65.0: stops a group switch before its next step; what already stopped or started stays so.</summary>
    [RelayCommand]
    private void CancelSwitch()
    {
        if (_waiting is { } wait) { wait.Cancel(); return; }   // nothing was stopped or started yet
        _switchCancelled = true; SwitchText = "Cancelling after this step...";
    }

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
            IDisposable? turn = null;
            try
            {
                turn = await _starts.TurnAsync();
                // The rows again, after the question: a poll may have rebuilt the list meanwhile.
                foreach (var r in Rows())
                {
                    if (r.IsRunning) continue;
                    SwitchText = $"Starting {r.KindTitle} again...";
                    var err = await OtherServers.StartForSwitchAsync(r);
                    _host.Activity.Record($"Tried again to start {r.KindTitle} on port {r.Port}" + (err is null ? "" : $": {err}"), problem: err is not null);
                    if (err is not null) { next.FailedIds.Add(r.Profile!.Id); next.Add($"{r.KindTitle}: {err}"); }
                }
            }
            finally { _switching = false; SwitchText = ""; turn?.Dispose(); }
            errors = next;
            heading = "Still didn't start";
            await PollAsync();
        }
    }

    /// <summary>Stops and starts what a switch plan says (already agreed to; the caller has the queue's turn); returns the servers that didn't start.</summary>
    private async Task<SwitchErrors> RunPlanAsync(ModelGroup group, SwitchPlan plan, GroupAction action = GroupAction.Switch, bool auto = false, bool unattended = false)
    {
        var (doing, did) = action switch { GroupAction.Start => ("Starting", "Started"), GroupAction.Stop => ("Stopping", "Stopped"), _ => ("Switching to", "Switched to") };
        _host.Activity.Record($"{did} the group {group.Name}");
        var lastBefore = _host.Settings.LastGroupId;
        bool completed = false;
        // The group whose models apps may start while none runs. Never one the user stopped.
        if (action == GroupAction.Stop) { if (lastBefore == group.Id) _host.Settings.LastGroupId = null; }
        else if (group.Id.Length > 0) _host.Settings.LastGroupId = group.Id;
        if (action == GroupAction.Switch) _startedGroups.Clear();
        if (action == GroupAction.Stop) _startedGroups.Remove(group.Id); else _startedGroups.Add(group.Id);
        _switching = true;
        var errors = new SwitchErrors();
        int total = plan.Stop.Count + plan.Start.Count, step = 0;
        _switchCancelled = false;
        SwitchCancellable = total > 1;
        bool Cancelled()
        {
            if (!_switchCancelled) return false;
            _host.Activity.Record($"{doing} {group.Name} cancelled after {step} of {total} steps; what already stopped or started stays so");
            errors.CancelledNote = $"after {step} of {total} steps";
            return true;
        }
        try
        {
            foreach (var s in plan.Stop)
            {
                if (Cancelled()) return errors;
                SwitchText = $"{doing} {group.Name}, {++step} of {total}: stopping {s.Name}...";
                if (s.Id == TextServer.Profile.Id) await TextServer.StopForSwitchAsync();
                else if (OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == s.Id) is { } row) await OtherServers.StopForSwitchAsync(row);
            }
            foreach (var s in plan.Start)
            {
                if (Cancelled()) return errors;
                SwitchText = $"{doing} {group.Name}, {++step} of {total}: starting {s.Name}...";
                if (_host.Settings.FindServer(s.Id) is { } starting)
                {
                    // Gufo would exit at once, which reads as a crash: say what's missing instead.
                    if (!starting.IsOtherEngine && Models.Missing(starting.Model)) { errors.Add($"{s.Name}: it isn't downloaded. Get it on the Models page."); continue; }
                    NoteStart(starting, auto);
                }
                if (s.Id == TextServer.Profile.Id)
                {
                    // Said once, with whatever else didn't start; "" is the user's own No to damaged files.
                    if (await TextServer.StartForSwitchAsync(ask: !auto && !unattended) is { Length: > 0 } why) errors.Add($"{s.Name}: {why}");
                }
                else if (OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == s.Id) is { } row &&
                         await OtherServers.StartForSwitchAsync(row) is { } err)
                {
                    errors.Add($"{s.Name}: {err}");
                    errors.FailedIds.Add(s.Id);
                }
                else if (s.Id != TextServer.Profile.Id) errors.StartedIds.Add(s.Id);
            }
            completed = true;
        }
        finally
        {
            // Cancelled, or a step threw: that group never fully ran, so the Gateway doesn't take it as the current one.
            if (!completed) _host.Settings.LastGroupId = lastBefore;
            _switching = false; SwitchCancellable = false; SwitchText = ""; _chipsKey = "";
        }
        return errors;
    }

    [RelayCommand]
    private void RenameGroup(object? arg)
    {
        if (ChipFor(arg) is not { } chip) return;
        if (chip is null || Shell.AskText("Rename group", "New name:", chip.Name) is not { } name) return;
        if (_host.Settings.Groups.Any(p => p != chip.Group && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        { Shell.Info($"There's already a group called \"{name}\"."); return; }
        chip.Group.Name = name;
        _host.Save(); _chipsKey = ""; RefreshGroupChips();
    }

    [RelayCommand]
    private void DeleteGroup(object? arg)
    {
        var chip = ChipFor(arg);
        if (chip is null || !UndoBar.Instance.Proceed($"Delete the group \"{chip.Name}\"? The models and their settings stay.", "Delete group")) return;
        DeleteGroupCore(chip.Group, "");
    }

    /// <summary>The delete itself, with Activity (<paramref name="how"/>: who, for MCP) and Undo.</summary>
    private void DeleteGroupCore(ModelGroup group, string how)
    {
        var groups = _host.Settings.Groups;
        int at = groups.IndexOf(group);
        bool wasStartup = _host.Settings.StartupGroupId == group.Id;
        bool wasLast = _host.Settings.LastGroupId == group.Id;
        groups.Remove(group);
        if (wasStartup) _host.Settings.StartupGroupId = null;
        if (wasLast) _host.Settings.LastGroupId = null;
        _host.Save(); _chipsKey = ""; RefreshGroupChips();
        _host.Activity.Record($"Deleted the group {group.Name}{how}");
        UndoBar.Instance.Offer($"Deleted the group \"{group.Name}\". Its models are unchanged.", () =>
        {
            if (!groups.Contains(group)) groups.Insert(Math.Clamp(at, 0, groups.Count), group);
            if (wasStartup) _host.Settings.StartupGroupId = group.Id;
            if (wasLast) _host.Settings.LastGroupId = group.Id;
            _host.Save(); _chipsKey = ""; RefreshGroupChips();
            _host.Activity.Record($"Undid deleting the group {group.Name}");
        });
    }

    /// <summary>The tray menu's Groups submenu: a click starts a group, or stops it when it's ticked (running).</summary>
    public IReadOnlyList<TrayGroup> TrayGroups()
    {
        RefreshGroupChips();
        return GroupChips.Select(c => new TrayGroup(c.Name, c.IsActive, () => _ = c.IsActive ? StopGroup(c) : StartGroup(c))).ToList();
    }
}
