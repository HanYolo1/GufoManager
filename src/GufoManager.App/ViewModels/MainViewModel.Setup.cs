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
    private RunnableModel? ModelOf(ServerProfile p) => Runnable().FirstOrDefault(m => Setups.Runs(p, m));

    private void SetupsChanged(ServerViewModel? open = null)
    {
        _host.Save();
        OtherServers.Rebuild();
        _chipsKey = ""; RefreshGroupChips();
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
        _host.Activity.Record($"Default settings for {modelName}: {p.DisplayName}{how}");
        UndoBar.Instance.Offer($"Apps asking for {modelName} now get \"{p.DisplayName}\".", () =>
        {
            if (before is not null && _host.Settings.Servers.Contains(before)) Setups.MakeDefault(_host.Settings, before);
            SetupsChanged();
            _host.Activity.Record($"Undid the default settings for {modelName}");
        });
    }

    /// <summary>Another setup of the same model, with the same settings, its own name and port; opens it.</summary>
    [RelayCommand]
    private void CopySetup(ServerViewModel? vm)
    {
        if (vm is null) return;
        if (ModelOf(vm.Profile) is not { } m) { Shell.Info($"{vm.FullModelName} isn't installed, so it can't have more settings."); return; }
        var copy = Setups.AddCopy(_host.Settings, vm.Profile, m, "2", OtherServers.Ports, ServerManager.PortInUse, Runnable());
        var page = ExtraServer(copy);
        SetupsChanged(page);
        _host.Activity.Record($"New model settings {copy.Nickname} of {m.Display} (port {copy.Port})");
        UndoBar.Instance.Offer($"Made the model settings \"{copy.Nickname}\".", () =>
        {
            if (page.IsRunning) { Shell.Info("Stop it first, then undo."); return false; }
            _host.Settings.Servers.Remove(copy);
            ModelGroups.Forget(_host.Settings.Groups, copy.Id);
            _extraServers.Remove(copy);
            if (SelectedServer == page) SelectedServer = vm;
            SetupsChanged();
            _host.Activity.Record($"Undid the new model settings {copy.Nickname}");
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
            Shell.Info(vm.IsRunning ? "Stop it first, then delete it." : "Every installed model keeps one set of settings, so these stay. Change them instead.");
            return;
        }
        if (!UndoBar.Instance.Proceed($"Delete the model settings \"{p.DisplayName}\"? Groups that use them lose them. Undo brings them back.", "Delete model settings")) return;
        DeleteSetupCore(p, "", navigate: true);
    }

    /// <summary>The delete itself (the caller has checked it may go), with Activity and Undo.</summary>
    private void DeleteSetupCore(ServerProfile p, string how, bool navigate)
    {
        var servers = _host.Settings.Servers;
        int at = servers.IndexOf(p);
        ServerProfile? newDefault = null;
        bool wasMain = _host.Settings.MainSetupId == p.Id;
        servers.Remove(p);
        Setups.Retire(_host.Settings, p.Port);
        if (wasMain) _host.Settings.MainSetupId = null;
        var had = ModelGroups.Forget(_host.Settings.Groups, p.Id);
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
        _host.Activity.Record($"Deleted the model settings {p.DisplayName}{how}" + (newDefault is null ? "" : $"; {newDefault.DisplayName} is now the default"));
        UndoBar.Instance.Offer($"Deleted the model settings \"{p.DisplayName}\".", () =>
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
            ModelGroups.PutBack(had, p.Id);
            SetupsChanged();
            _host.Activity.Record($"Undid deleting the model settings {p.DisplayName}");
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
