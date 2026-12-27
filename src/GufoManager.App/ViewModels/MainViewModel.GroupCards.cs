using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>A group's card on the Run page: its models, how much of it runs, the memory it takes, and what can be done now.</summary>
/// <param name="CanSwitch">Something outside the group runs, so switching to it differs from starting it.</param>
public sealed record GroupCard(ModelGroup Group, GroupState State, string StateText, bool IsStartup, string ModelsText,
    string MemoryText, bool Fits, bool CanSwitch, bool CanMoveUp, bool CanMoveDown)
{
    public string Name => Group.Name;
    public bool IsRunning => State == GroupState.Running;
    public bool AnyRunning => State is GroupState.Running or GroupState.Partly;
    public bool CanStart => State is GroupState.Stopped or GroupState.Partly;
    public bool IsEmpty => State == GroupState.Empty;
    public string StartText => State == GroupState.Partly ? "Start the rest" : "Start";
    public string StartName => $"{StartText}: {Name}";
    public string StopName => $"Stop {Name}";
    public string EditName => $"Edit {Name}";
    public string MoreName => $"More for {Name}";
    public bool HasMemory => MemoryText.Length > 0;
    public override string ToString() => Name;
}

public sealed partial class MainViewModel
{
    /// <summary>Redesign: the Run page's cards, in the user's order.</summary>
    public ObservableCollection<GroupCard> GroupCards { get; } = new();
    public bool NoGroups => GroupCards.Count == 0;

    private GroupChip? ChipFor(object? arg) => arg switch
    {
        GroupChip c => c,
        GroupCard card => GroupChips.FirstOrDefault(x => x.Group == card.Group) ?? new GroupChip(card.Group, card.Name, card.IsRunning, ""),
        _ => null,
    };

    /// <summary>A stopped setup whose model isn't downloaded.</summary>
    private bool MissingNow(ServerProfile p, List<ServerNow> now) =>
        !p.IsOtherEngine && now.FirstOrDefault(x => x.Id == p.Id) is not { Running: true } && Models.Missing(p.Model);

    private void RefreshGroupCards(List<ServerNow> now)
    {
        var s = _host.Settings;
        long total = _memory?.Total ?? 0;
        var cards = new List<GroupCard>();
        for (int i = 0; i < s.Groups.Count; i++)
        {
            var g = s.Groups[i];
            var members = g.Models.Select(s.FindServer).OfType<ServerProfile>().ToList();
            long bytes = 0; bool known = true;
            foreach (var x in members)
                if (EstimateBytes(x) is { } b) bytes += b; else known = false;
            var mem = bytes == 0 ? "" : $"{(known ? "" : "At least ")}{MemoryPlan.Gb(bytes)}" + (total > 0 ? $" of {MemoryPlan.Gb(total)}" : "");
            int secs = members.Sum(x => x.LoadSeconds);
            if (secs > 0) mem = string.Join("  ·  ", new[] { mem, new ServerProfile { LoadSeconds = secs }.LoadText }.Where(x => x.Length > 0));
            bool fits = total == 0 || bytes <= total * (_memory?.WarnFraction ?? 1);
            if (!fits) mem += "  ·  too much to run all at once";
            var state = ModelGroups.State(g, now);
            int missing = members.Count(x => MissingNow(x, now));
            var stateText = ModelGroups.StateText(g, now) + (missing == 0 ? "" : missing == 1 ? "  ·  1 model not downloaded" : $"  ·  {missing} models not downloaded");
            cards.Add(new GroupCard(g, state, stateText, s.StartupGroupId == g.Id,
                members.Count == 0 ? "Edit it to choose its models." : string.Join(", ", members.Select(x => x.DisplayName)),
                mem, fits, state != GroupState.Empty && ModelGroups.Switch(g, now).Stop.Count > 0, i > 0, i < s.Groups.Count - 1));
        }
        Sync(GroupCards, cards);
        OnPropertyChanged(nameof(NoGroups));
    }

    [RelayCommand]
    private void DuplicateGroup(object? arg)
    {
        if (ChipFor(arg)?.Group is not { } p) return;
        var groups = _host.Settings.Groups;
        var copy = new ModelGroup
        {
            Name = GroupSwitch.UniqueName(p.Name + " copy", groups),
            Models = p.Models.ToList(),
            Rules = p.Rules.Copy(),
        };
        copy.Id = ModelGroups.NewId(copy.Name, groups);
        groups.Insert(groups.IndexOf(p) + 1, copy);
        _host.Save(); _chipsKey = ""; RefreshGroupChips();
        _host.Activity.Record($"Duplicated the group {p.Name} as {copy.Name}");
        UndoBar.Instance.Offer($"Made \"{copy.Name}\".", () =>
        {
            groups.Remove(copy);
            _host.Save(); _chipsKey = ""; RefreshGroupChips();
            _host.Activity.Record($"Undid duplicating the group {p.Name}");
        });
    }

    /// <summary>A group card's menu: the group and its setups as a file (no keys, addresses, ports or folders).</summary>
    [RelayCommand]
    private void ExportGroup(object? arg)
    {
        if (ChipFor(arg)?.Group is not { } p) return;
        var safe = new string(p.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c).ToArray());
        if (Shell.PickSaveFile("Export group", $"Gufo Manager group|*{GroupFiles.Extension}", safe + GroupFiles.Extension, null) is not { } file) return;
        try
        {
            File.WriteAllText(file, GroupFiles.Export(p, _host.Settings));
            _host.Activity.Record($"Exported the group {p.Name} to {file}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error($"Couldn't save the group: {e.Message}"); }
    }

    /// <summary>Run page: a group file. Setups are made only for models installed here; nothing starts.</summary>
    [RelayCommand]
    private void ImportGroup()
    {
        if (Shell.PickFile("Import a group", $"Gufo Manager group|*{GroupFiles.Extension}|All files|*.*", null) is not { } file) return;
        var s = _host.Settings;
        GroupImport r;
        try { r = GroupFiles.Import(GroupFiles.ReadFile(file), s, Runnable(), OtherServers.Ports, ServerManager.PortInUse); }
        catch (FormatException e) { Shell.Info(e.Message, "Import a group"); return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error($"Couldn't read the file: {e.Message}"); return; }
        _host.Save(); OtherServers.Rebuild(); _chipsKey = ""; RefreshGroupChips();
        _host.Activity.Record($"Imported the group {r.Group.Name} from {file}" + (r.Added.Count > 0 ? $"; new model settings: {string.Join(", ", r.Added.Select(a => a.Name))}" : "") +
                              (r.Skipped.Count > 0 ? $"; skipped (not installed here): {string.Join(", ", r.Skipped)}" : ""));
        if (r.Skipped.Count > 0)
            Shell.Info($"Imported \"{r.Group.Name}\". These models aren't installed here, so they were left out: {string.Join(", ", r.Skipped)}. Get them on the Models page, then edit the group.", "Import a group");
        UndoBar.Instance.Offer($"Imported \"{r.Group.Name}\".", () =>
        {
            s.Groups.Remove(r.Group);
            foreach (var a in r.Added) if (!OtherServers.IsRunning(a) && !s.Groups.Any(p => p.Models.Contains(a.Id))) s.Servers.Remove(a);
            _host.Save(); OtherServers.Rebuild(); _chipsKey = ""; RefreshGroupChips();
            _host.Activity.Record($"Undid importing the group {r.Group.Name}");
        });
    }

    /// <summary>Run page: ask before a switch (what stops and starts), or switch at once when nothing is at risk.</summary>
    public bool AskBeforeSwitch
    {
        get => _host.Settings.AskBeforeSwitch;
        set
        {
            if (_host.Settings.AskBeforeSwitch == value) return;
            _host.Settings.AskBeforeSwitch = value;
            _host.Save();
            _host.Activity.Record(value ? "Groups: ask before switching" : "Groups: switch without asking (still asks when a switch would cut something off or pass the memory warning)");
            OnPropertyChanged();
        }
    }

    /// <summary>A card's menu: this group starts when Gufo Manager opens (one at most), or no longer does.</summary>
    [RelayCommand]
    private void ToggleStartupGroup(object? arg)
    {
        if (GroupOf(arg) is not { } g) return;
        bool on = _host.Settings.StartupGroupId != g.Id;
        _host.Settings.StartupGroupId = on ? g.Id : null;
        _host.Save(); _chipsKey = ""; RefreshGroupChips();
        _host.Activity.Record(on ? $"{g.Name} starts with Gufo Manager" : "No group starts with Gufo Manager");
    }

    [RelayCommand] private void MoveGroupUp(object? arg) => MoveGroup(arg, -1);
    [RelayCommand] private void MoveGroupDown(object? arg) => MoveGroup(arg, +1);
    private void MoveGroup(object? arg, int by)
    {
        if (ChipFor(arg)?.Group is not { } p) return;
        var groups = _host.Settings.Groups;
        int at = groups.IndexOf(p), to = at + by;
        if (at < 0 || to < 0 || to >= groups.Count) return;
        groups.RemoveAt(at);
        groups.Insert(to, p);
        _host.Save(); _chipsKey = ""; RefreshGroupChips();
    }

    /// <summary>On start: start the startup group, without asking, when it fits; nothing else is stopped.</summary>
    private async Task RunStartupGroupAsync()
    {
        var s = _host.Settings;
        if (s.StartupGroupId is not { } id || s.Groups.FirstOrDefault(p => p.Id == id) is not { } group) return;
        using var turn = await _starts.TurnAsync();
        await FreshMemoryAsync();
        var plan = ModelGroups.Start(group, ServersNow());
        if (plan.NothingToDo) return;
        if (PastWarning(plan))
        {
            _host.RaiseNotify("Startup group not started", $"\"{group.Name}\" would take GPU memory past your warning, so it wasn't started. Start it on the Run page.", page: Pages.Server);
            return;
        }
        _host.Activity.Record($"Starting the startup group {group.Name}");
        var errors = await RunPlanAsync(group, plan, GroupAction.Start, unattended: true);
        await PollAsync();
        if (errors.Count > 0) _host.RaiseNotify("Startup group", $"Some of \"{group.Name}\" didn't start: {string.Join("; ", errors)}", problem: true, page: Pages.Server);
    }
}
