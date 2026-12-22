using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// 0.57.0, the Privacy page: the "Only allow requests from this device" switch, and the privacy check (servers'
/// addresses, other devices connected now, Windows Firewall, Gufo Manager's own addresses, what goes over the
/// internet). It reads only; its buttons restart a server or open a setting, each by the user's click.
/// </summary>
public sealed partial class PrivacyViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly Func<IReadOnlyList<PrivacyServer>> _servers;
    private readonly Action<int> _restart;
    private readonly Action<int> _goTo;
    private bool _setting;

    [ObservableProperty] private bool _onlyThisDevice;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _hasProblem;
    [ObservableProperty] private string _checkedAt = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RunCheckCommand))] private bool _checking;
    public ObservableCollection<PrivacyItem> Items { get; } = new();

    /// <param name="servers">The managed servers now (name, port, process, whether they ask for a network address).</param>
    /// <param name="restart">Restarts the server on a port (from its card's Restart).</param>
    /// <param name="goTo">Opens a sidebar page.</param>
    public PrivacyViewModel(AppHost host, Func<IReadOnlyList<PrivacyServer>> servers, Action<int> restart, Action<int> goTo)
    {
        _host = host; _servers = servers; _restart = restart; _goTo = goTo;
        _setting = true; OnlyThisDevice = host.Settings.OnlyThisDevice; _setting = false;
    }

    public string SwitchHint => OnlyThisDevice
        ? "Servers listen on 127.0.0.1, so only programs on this PC can use them, whatever a server's address or extra options say. " + GatewayNote
        : "Servers use the address in their own settings or extra options. With none, Gufo listens on this PC only. " + GatewayNote;

    /// <summary>0.61.0: the Gateway's Other devices is a separate setting.</summary>
    private string GatewayNote => _host.Settings.GatewayEnabled && _host.Settings.GatewayNetwork
        ? "Other devices can use your models through the Gateway (Connect page, Other devices)."
        : "The Gateway's Other devices setting, if you turn it on, lets other devices use them through the Gateway.";

    partial void OnOnlyThisDeviceChanged(bool value)
    {
        OnPropertyChanged(nameof(SwitchHint));
        if (_setting) return;
        if (!value && !Shell.ConfirmRisky(
                "Servers that ask for a network address (0.0.0.0 or this PC's network address, in their settings or extra options) will then " +
                "accept requests from other devices on your network after their next start. Gufo servers have no password: anyone on the " +
                "network could use your models and GPU.\n\nServers that don't ask for one stay on this PC only. Turn the switch off?",
                "Allow other devices"))
        {
            _setting = true; OnlyThisDevice = true; _setting = false;
            return;
        }
        _host.Settings.OnlyThisDevice = value;
        _host.Save();
        _host.RecordSettingsChanges();
        _ = RunCheckAsync();
    }

    /// <summary>The page shows: check again (cheap: the TCP table and the firewall's rules).</summary>
    public void Shown(bool visible) { if (visible) { OnPropertyChanged(nameof(SwitchHint)); _ = RunCheckAsync(); } }

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task RunCheckAsync()
    {
        if (Checking) return;
        Checking = true;
        try
        {
            var s = _host.Settings;
            var servers = _servers();
            var programs = new List<string> { s.GufoExe };
            programs.AddRange(s.Engines.Select(e => e.Exe).Where(x => !string.IsNullOrWhiteSpace(x)));
            var ports = servers.Select(x => x.Port).ToList();
            var (tcp, firewall) = await Task.Run(() => (TcpTable.Read(), Firewall.Read(programs, ports)));
            var settings = new PrivacySettings(s.OnlyThisDevice, s.CheckForAppUpdates, s.CheckForUpdatesOnStart, s.GatewayEnabled, s.GatewayPort,
                s.McpEnabled, s.McpPort, s.McpControl, s.McpTokenRequired,
                s.GatewayNetwork, GatewayViewModel.Access(s, _host.Connections.Data.ExistingKeyHash).Describe(), s.GatewayRequireKey,
                s.GatewayMcp && s.McpEnabled, GatewayViewModel.Access(s, _host.Connections.Data.ExistingKeyHash).McpControlInEffect && s.McpEnabled, GatewayViewModel.Access(s, _host.Connections.Data.ExistingKeyHash).RestInEffect && s.McpEnabled,
                s.McpControl && s.McpManage, GatewayViewModel.Access(s, _host.Connections.Data.ExistingKeyHash).ManageInEffect && s.McpEnabled);
            var items = PrivacyCheck.Run(servers, tcp, firewall, settings);
            Items.Clear();
            foreach (var i in items.OrderBy(i => i.Tone == PrivacyTone.Problem ? 0 : i.Tone == PrivacyTone.Note ? 1 : 2)) Items.Add(i);
            Summary = PrivacyCheck.Summary(items, s.GatewayEnabled && s.GatewayNetwork);
            HasProblem = items.Any(i => i.Tone == PrivacyTone.Problem);
            CheckedAt = $"Checked at {DateTime.Now:t}";
        }
        finally { Checking = false; }
    }
    private bool CanCheck() => !Checking;

    [RelayCommand]
    private void Act(PrivacyItem? item)
    {
        switch (item?.Action)
        {
            case PrivacyAction.RestartServer: _restart(item.Port); break;
            case PrivacyAction.TurnOnThisDevice: OnlyThisDevice = true; break;
            case PrivacyAction.OpenAgentTools or PrivacyAction.OpenUpdates: _goTo(Pages.Settings); break;
            case PrivacyAction.OpenGateway: _goTo(Pages.Gateway); break;
        }
    }
}
