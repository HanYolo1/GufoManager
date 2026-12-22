using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;

namespace GufoManager.App.ViewModels;

/// <summary>
/// Redesign: editing setups on a server's page: its name, which setup a model's name means (the default), another
/// setup of the same model, deleting one, and the automatic port. Each change is saved, logged to Activity and undoable.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Gateway aliases are gone (setup names are the only names apps use): old ones are dropped once, with a note.</summary>
    private void DropOldAliases()
    {
        var old = _host.Settings.Profiles.Where(t => t.OldAliases is { Count: > 0 })
            .Select(t => $"{t.Name}: {string.Join(", ", t.OldAliases!.Keys)}").ToList();
        foreach (var t in _host.Settings.Profiles) t.OldAliases = null;
        if (old.Count == 0) return;
        _host.Save();
        _host.Activity.Record($"Gateway aliases are no longer used; apps use setup names (rename a setup with Name... on its page). Dropped: {string.Join("; ", old)}");
    }

    private RunnableModel? ModelOf(ServerProfile p) => Runnable().FirstOrDefault(m => Setups.Runs(p, m));

    private void SetupsChanged(ServerViewModel? open = null)
    {
        _host.Save();
        OtherServers.Rebuild();
        _chipsKey = ""; RefreshProfileChips();
        UpdateRunLists();
        foreach (var vm in _extraServers.Values.Append(TextServer)) vm.SetupChanged();
        if (open is not null) { SelectedOutside = null; SelectedServer = open; ServerPage = ServerPage.Settings; }
        OnPropertyChanged(nameof(SelectedTitle)); OnPropertyChanged(nameof(ServerPageTitle));
    }

    /// <summary>Makes this setup the one an app gets when it asks for the model by its own name.</summary>
    [RelayCommand]
    private void MakeDefaultSetup(ServerViewModel? vm)
    {
        if (vm is null || vm.Profile.IsDefaultSetup) return;
        MakeDefaultCore(vm.Profile, vm.FullModelName, "");
    }

    /// <summary>The change itself, with Activity (<paramref name="how"/> says who, for MCP) and Undo.</summary>
    private void MakeDefaultCore(ServerProfile p, string modelName, string how)
    {
        var before = _host.Settings.Servers.FirstOrDefault(x => x != p && x.IsDefaultSetup && x.Model == p.Model && x.OwnModel == p.OwnModel && x.Kind == p.Kind);
        Setups.MakeDefault(_host.Settings, p);
        SetupsChanged();
        _host.Activity.Record($"Default setup for {modelName}: {p.DisplayName}{how}");
        UndoBar.Instance.Offer($"Apps asking for {modelName} now get \"{p.DisplayName}\".", () =>
        {
            if (before is not null && _host.Settings.Servers.Contains(before)) Setups.MakeDefault(_host.Settings, before);
            SetupsChanged();
            _host.Activity.Record($"Undid the default setup for {modelName}");
        });
    }

    /// <summary>Another setup of the same model, with the same settings, its own name and port; opens it.</summary>
    [RelayCommand]
    private void CopySetup(ServerViewModel? vm)
    {
        if (vm is null) return;
        if (ModelOf(vm.Profile) is not { } m) { Shell.Info($"{vm.FullModelName} isn't installed, so it can't have another setup."); return; }
        var copy = Setups.AddCopy(_host.Settings, vm.Profile, m, "2", OtherServers.Ports, ServerManager.PortInUse, Runnable());
        var page = ExtraServer(copy);
        SetupsChanged(page);
        _host.Activity.Record($"New setup {copy.Nickname} of {m.Display} (port {copy.Port})");
        UndoBar.Instance.Offer($"Made the setup \"{copy.Nickname}\".", () =>
        {
            if (page.IsRunning) { Shell.Info("Stop it first, then undo."); return false; }
            _host.Settings.Servers.Remove(copy);
            ProfileSwitch.Forget(_host.Settings.Profiles, copy.Id);
            _extraServers.Remove(copy);
            if (SelectedServer == page) SelectedServer = vm;
            SetupsChanged();
            _host.Activity.Record($"Undid the new setup {copy.Nickname}");
            return true;
        });
    }

    public bool CanDeleteSetup(ServerViewModel vm) => vm != TextServer && !vm.IsRunning && NotOnlySetup(vm.Profile);

    private bool NotOnlySetup(ServerProfile p) => _host.Settings.Servers.Count(x => x.Model == p.Model && x.OwnModel == p.OwnModel && x.Kind == p.Kind) > 1;

    /// <summary>Deletes a stopped setup that isn't the model's only one (every installed model keeps one). Undo puts it back.</summary>
    [RelayCommand]
    private void DeleteSetup(ServerViewModel? vm)
    {
        if (vm is null) return;
        var p = vm.Profile;
        if (!CanDeleteSetup(vm))
        {
            Shell.Info(vm.IsRunning ? "Stop it first, then delete it." : "Every installed model keeps one setup, so this one stays. Change its settings instead.");
            return;
        }
        if (!UndoBar.Instance.Proceed($"Delete the setup \"{p.DisplayName}\"? Profiles that use it lose it. Undo brings it back.", "Delete setup")) return;
        DeleteSetupCore(p, "", navigate: true);
    }

    /// <summary>The delete itself (the caller has checked it may go), with Activity and Undo.</summary>
    private void DeleteSetupCore(ServerProfile p, string how, bool navigate)
    {
        var servers = _host.Settings.Servers;
        int at = servers.IndexOf(p);
        var before = _host.Settings.Profiles.Select(t => (t, Servers: t.Servers.ToList(), Context: new Dictionary<string, int>(t.Context))).ToList();
        ServerProfile? newDefault = null;
        bool wasMain = _host.Settings.MainSetupId == p.Id;
        servers.Remove(p);
        Setups.Retire(_host.Settings, p.Port);
        if (wasMain) _host.Settings.MainSetupId = null;
        ProfileSwitch.Forget(_host.Settings.Profiles, p.Id);
        foreach (var t in _host.Settings.Profiles) t.Context.Remove(p.Id);
        if (p.IsDefaultSetup && servers.FirstOrDefault(x => x.Model == p.Model && x.OwnModel == p.OwnModel && x.Kind == p.Kind) is { } next)
        {
            Setups.MakeDefault(_host.Settings, next);
            newDefault = next;
        }
        bool wasOpen = _extraServers.TryGetValue(p, out var page) && SelectedServer == page;
        _extraServers.Remove(p);
        if (navigate) { SelectedServer = TextServer; SelectedTab = Pages.Server; }
        else if (wasOpen) SelectedServer = TextServer;
        SetupsChanged();
        _host.Activity.Record($"Deleted the setup {p.DisplayName}{how}" + (newDefault is null ? "" : $"; {newDefault.DisplayName} is now the default"));
        UndoBar.Instance.Offer($"Deleted the setup \"{p.DisplayName}\".", () =>
        {
            if (!servers.Contains(p)) servers.Insert(Math.Clamp(at, 0, servers.Count), p);
            _host.Settings.RetiredPorts.Remove(p.Port);
            // Its port was handed to another setup meanwhile: a free one, said in Activity.
            if (servers.Any(x => x != p && x.Port == p.Port))
            {
                int old = p.Port;
                p.Port = Setups.AutoPort(_host.Settings, p.Kind, OtherServers.Ports, ServerManager.PortInUse, p);
                p.AutoPort = true;
                _host.Activity.Record($"{p.DisplayName}: port {old} is taken now, so it uses {p.Port}");
            }
            if (wasMain) _host.Settings.MainSetupId = p.Id;
            if (p.IsDefaultSetup) Setups.MakeDefault(_host.Settings, p);
            foreach (var (t, s, c) in before)
            {
                t.Servers = s;
                t.Context.Clear(); foreach (var kv in c) t.Context[kv.Key] = kv.Value;
            }
            SetupsChanged();
            _host.Activity.Record($"Undid deleting the setup {p.DisplayName}");
        });
    }

    /// <summary>Gives the setup a free port again and keeps it free from then on (the port it had is kept for Undo).</summary>
    [RelayCommand]
    private void AutoPortSetup(ServerViewModel? vm)
    {
        if (vm is null || vm.Profile.AutoPort) return;
        var p = vm.Profile;
        int old = p.Port;
        p.Port = Setups.AutoPort(_host.Settings, p.Kind, OtherServers.Ports, ServerManager.PortInUse, p);
        p.AutoPort = true;
        vm.ReloadFromProfile();
        SetupsChanged();
        _host.Activity.Record($"Port for {p.DisplayName}: automatic ({p.Port}, was {old})" + (vm.IsRunning ? "; it applies from its next start" : ""));
        UndoBar.Instance.Offer($"\"{p.DisplayName}\" now uses port {p.Port}.", () =>
        {
            p.Port = old; p.AutoPort = false;
            vm.ReloadFromProfile();
            SetupsChanged();
            _host.Activity.Record($"Undid the automatic port for {p.DisplayName}");
        });
    }
}
