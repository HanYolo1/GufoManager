using System.Collections.ObjectModel;
using System.Globalization;
using System.Net.Sockets;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gateway;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>A name apps can use now, and where it goes.</summary>
public sealed record GatewayNameRow(string Name, string GoesTo);

/// <summary>0.61.0: one more network allowed to use the Gateway, as saved ("100.64.0.0/10 NetBird").</summary>
public sealed record GatewayRangeRow(string Entry)
{
    public string Text => IpRange.FromEntry(Entry) is var (r, label) && label.Length > 0 ? $"{r?.ToString() ?? Entry} · {label}" : r?.ToString() ?? Entry;
}

/// <summary>0.61.0: an address other devices can use for this PC: "Wi-Fi 192.168.1.20" and its base URL.</summary>
public sealed record GatewayAddressRow(string Label, string Url, bool Dhcp);

/// <summary>
/// 0.65.0: another device seen using the Gateway since Gufo Manager started, or blocked. Its address is an IPv4 address
/// written as <see cref="NetworkAccess.BlockKey"/> gives it; <see cref="Invalid"/> marks a saved entry that blocks nothing.
/// </summary>
public sealed partial class GatewayDeviceRow(string address, bool invalid = false) : ObservableObject
{
    public string Address { get; } = address;
    public bool Invalid { get; } = invalid;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Text))] private int _requests;
    /// <summary>Ideas: the network it comes from ("NetBird"), shown after its address.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Text))] private string _network = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Text))] private DateTime? _lastSeen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Text), nameof(ActionText), nameof(ActionName))] private bool _blocked;
    public string Text => Address + (Network.Length > 0 ? $" ({Network})" : "") + (Invalid ? "  ·  not a valid address (blocks nothing; Unblock removes it)" : Blocked ? "  ·  blocked" : "") +
        (Requests > 0 ? $"  ·  {Requests} request{(Requests == 1 ? "" : "s")}" : "") +
        (LastSeen is { } t ? $", last at {t.ToString("HH:mm", CultureInfo.CurrentCulture)}" : "");
    public string ActionText => Blocked ? "Unblock" : "Block";
    public string ActionName => $"{ActionText} {Address}";
}

/// <summary>One recent request (no content).</summary>
public sealed record GatewayRequestRow(string Time, string App, string Asked, string Answer, string Took, bool Failed);

public sealed record GatewayWait(int Seconds, string Text) { public override string ToString() => Text; }
public sealed record GatewayIdle(int Minutes, string Text) { public override string ToString() => Text; }

/// <summary>
/// 0.45.0: Connect > Other devices. Off: one card that says what it is, with "Turn on". On: the address, the names apps can
/// use now, and the last requests (in memory only, no content).
/// </summary>
public sealed partial class GatewayViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly Func<GatewaySnapshot> _snapshot;
    private readonly Func<GatewayServer, int, CancellationToken, Task<string?>> _start;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private GatewayHost? _gateway;
    private readonly Dictionary<int, string> _apps = new();

    [ObservableProperty] private bool _isOn;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _address = "";
    [ObservableProperty] private string _activeText = "";
    [ObservableProperty] private string _portText = "";
    [ObservableProperty] private string _copiedText = "";

    public ObservableCollection<GatewayNameRow> Names { get; } = new();
    public ObservableCollection<GatewayRequestRow> Recent { get; } = new();
    public bool HasRecent => Recent.Count > 0;
    /// <summary>Review fix: no names yet (no server running): the page says what to do instead of an empty list.</summary>
    public bool NoNames => Names.Count == 0;

    public GatewayViewModel(AppHost host, Func<GatewaySnapshot> snapshot, Func<GatewayServer, int, CancellationToken, Task<string?>> start)
    {
        _host = host; _snapshot = snapshot; _start = start;
        _timer.Tick += (_, _) => { RefreshNames(); RefreshNetworkStatus(); };
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += (_, _) => _ui.BeginInvoke(NetworkChanged);
        PortText = host.Settings.GatewayPort.ToString(CultureInfo.InvariantCulture);
        _startOnDemand = host.Settings.GatewayStartOnDemand;
        _startScope = host.Settings.GatewayStartAny ? StartScopes[1] : StartScopes[0];
        _waitChoice = WaitChoices.FirstOrDefault(c => c.Seconds == host.Settings.GatewayWaitSeconds) ?? WaitChoices[1];
        _idleChoice = IdleChoices.FirstOrDefault(c => c.Minutes == host.Settings.GatewayIdleMinutes) ?? IdleChoices[1];
        _setting = true;
        NetworkOn = host.Settings.GatewayNetwork; OwnNetwork = host.Settings.GatewayOwnNetwork; RequireKey = host.Settings.GatewayRequireKey;
        _mcpForDevices = host.Settings.GatewayMcp;
        _mcpControlForDevices = host.Settings.GatewayMcpControl;
        _restForDevices = host.Settings.GatewayRest;
        _manageForDevices = host.Settings.GatewayManage;
        _setting = false;
        foreach (var r in host.Settings.GatewayRanges) Ranges.Add(new GatewayRangeRow(r));
        foreach (var b in host.Settings.GatewayBlocked.Distinct())
        {
            var key = NetworkAccess.BlockKey(b);
            if (key is not null && Devices.Any(d => d.Address == key)) continue;
            Devices.Add(new GatewayDeviceRow(key ?? b, invalid: key is null) { Blocked = true });
        }
        // Ideas: the first time (after an upgrade), the devices already known count as seen: no notification for them
        if (host.Settings.GatewayKnownDevices is null)
        {
            host.Settings.GatewayKnownDevices = KnownDevices.Seed(host.Settings.GatewayBlocked, host.Activity.Recent(ActivityLog.Keep).Select(e => e.Text));
            host.Save();
        }
    }

    // ---- 0.61.0: other devices (through the Gateway only; servers stay on this PC)

    private bool _setting;
    [ObservableProperty] private bool _networkOn;
    [ObservableProperty] private bool _ownNetwork;
    [ObservableProperty] private bool _requireKey;
    [ObservableProperty] private string _newRange = "";
    [ObservableProperty] private string _newRangeLabel = "";
    [ObservableProperty] private string _ownNetworkLabel = "This PC's network";
    [ObservableProperty] private string _networkStatus = "";
    /// <summary>Security review (0.61.0): networks this PC is on that aren't trusted on their own (Public, or too wide), and why.</summary>
    [ObservableProperty] private string _untrustedText = "";
    public ObservableCollection<GatewayAddressRow> DeviceUrls { get; } = new();
    public bool HasDeviceUrls => DeviceUrls.Count > 0;
    public bool AnyDhcp => DeviceUrls.Any(u => u.Dhcp);
    /// <summary>The sidebar's dot while other devices may use the Gateway.</summary>
    public string NavBadge => IsOn && NetworkOn ? "•" : "";
    public string NavBadgeTip => IsOn && NetworkOn ? "Other devices can use your models through the Gateway" : "";
    private int _refused;
    private readonly HashSet<string> _refusedFrom = new();
    private DispatcherTimer? _refusedTimer;
    [ObservableProperty] private string _rangeMessage = "";
    [ObservableProperty] private string _ownNetworksText = "";
    [ObservableProperty] private string _keyText = "";
    public ObservableCollection<GatewayRangeRow> Ranges { get; } = new();
    /// <summary>0.65.0: devices seen since Gufo Manager started, and blocked ones.</summary>
    public ObservableCollection<GatewayDeviceRow> Devices { get; } = new();
    public bool HasDevices => Devices.Count > 0;
    private const int MaxDevices = 50;
    private HashSet<string> _ownKeys = new();
    private DateTime _ownKeysAt;

    /// <summary>Whether a block key is one of this PC's own addresses (looked up again at most once a minute).</summary>
    private bool IsThisPc(string key)
    {
        if (DateTime.UtcNow - _ownKeysAt > TimeSpan.FromMinutes(1))
        {
            _ownKeysAt = DateTime.UtcNow;
            try
            {
                _ownKeys = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(u => NetworkAccess.BlockKey(u.Address.ToString().Split('%')[0]))
                    .OfType<string>().ToHashSet();
            }
            catch (System.Net.NetworkInformation.NetworkInformationException) { }
        }
        return _ownKeys.Contains(key);
    }

    /// <summary>
    /// 0.65.0: blocks one address (exactly that address) or unblocks it. Saved, applied at once, and written to
    /// Activity. A device can come back with another address, so changing the key is the sure way to cut one off.
    /// </summary>
    [RelayCommand]
    private void ToggleBlock(GatewayDeviceRow? row)
    {
        if (row is null) return;
        if (!row.Blocked && IsThisPc(row.Address))
        {
            Shell.Info($"{row.Address} is this PC's own address, so it isn't blocked (programs on this PC would be refused).", "Block a device");
            return;
        }
        if (!row.Blocked && !Shell.Confirm($"Block {row.Address}? Requests from this address are refused from now on, whatever key they send. " +
                                           "A device can come back with another address (a new Wi-Fi or VPN address); to cut a device off for sure, make a new key. Unblock undoes it.", "Block a device")) return;
        row.Blocked = !row.Blocked;
        var list = _host.Settings.GatewayBlocked;
        list.RemoveAll(a => a == row.Address || NetworkAccess.BlockKey(a) == row.Address);
        if (row.Blocked) list.Add(row.Address);
        _host.Save();
        AccessChanged();
        _host.Activity.Record(row.Blocked ? $"Gateway: blocked {row.Address}" : $"Gateway: unblocked {row.Address}");
        if (!row.Blocked && row.Requests == 0) { Devices.Remove(row); OnPropertyChanged(nameof(HasDevices)); }
    }

    /// <summary>0.65.0: empties Recent requests (kept in memory only); written to Activity.</summary>
    [RelayCommand]
    private void ClearRecent()
    {
        Recent.Clear();
        OnPropertyChanged(nameof(HasRecent));
        _host.Activity.Record("Gateway: recent requests cleared");
    }
    public bool HasRanges => Ranges.Count > 0;
    public bool ShowKey => NetworkOn && RequireKey;

    /// <summary>Who may come in from other devices, as Settings say; the key only when it's asked for.</summary>
    public static NetworkAccess Access(Core.Settings.AppSettings s) => new()
    {
        OwnNetwork = s.GatewayOwnNetwork,
        Ranges = s.GatewayRanges.Select(e => IpRange.FromEntry(e).Range).OfType<IpRange>().ToList(),
        Blocked = s.GatewayBlocked.Select(NetworkAccess.BlockKey).OfType<string>().ToHashSet(),
        Key = s.GatewayKey,
        RequireKey = s.GatewayRequireKey,
        Mcp = s.GatewayMcp && s.McpEnabled,
        McpControl = s.GatewayMcpControl && s.McpControl,
        Rest = s.GatewayRest,
        Manage = s.GatewayManage && s.McpManage,
    };

    /// <summary>0.62.0: answers MCP requests from other devices (set by the main view model).</summary>
    public Func<string, string, bool, string, CancellationToken, Task<string?>>? McpForOthers { get; set; }

    /// <summary>Redesign: the same tools as a REST API at /gufo/v1 (always with the key).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RestNote))] private bool _restForDevices;

    /// <summary>Why the REST API isn't in effect though ticked; empty when it is.</summary>
    public string RestNote => !McpForDevices || !RestForDevices || RequireKey ? "" : "Not in effect: it needs Require a key on.";

    /// <summary>Redesign: with control, allowed devices may also create, edit and delete profiles and setups.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ManageNote))] private bool _manageForDevices;

    /// <summary>Why it isn't in effect though ticked; empty when it is.</summary>
    public string ManageNote => !McpForDevices || !McpControlForDevices || !ManageForDevices ? ""
        : McpControlNote.Length > 0 ? "Not in effect: starting and stopping isn't in effect (see above)."
        : !_host.Settings.McpManage ? "Not in effect: turn on creating, editing and deleting for agent tools in Settings."
        : "";

    partial void OnManageForDevicesChanged(bool value)
    {
        if (_setting) return;
        if (value && !Shell.ConfirmRisky("Devices with the Gateway's key will be able to create, edit and delete your profiles and setups through MCP" +
                (RestForDevices ? " and the REST API" : "") + ": names, context and a few run settings, never engines, options, paths or ports. " +
                "Each change is written to Activity and can be undone. Allow it?", "Gateway: other devices"))
        {
            _setting = true; ManageForDevices = false; _setting = false;
            return;
        }
        _host.Settings.GatewayManage = value;
        _host.Save();
        AccessChanged();
        _host.Activity.Record(value ? "Gateway: other devices with the key can create, edit and delete profiles and setups" : "Gateway: other devices can no longer create, edit or delete profiles and setups");
    }

    partial void OnRestForDevicesChanged(bool value)
    {
        if (_setting) return;
        if (value && McpControlForDevices && !Shell.ConfirmRisky("Devices with the Gateway's key will also be able to start and stop your servers and switch profiles " +
                "through the REST API, as they can through MCP. Each action is written to Activity. Allow it?", "Gateway: other devices"))
        {
            _setting = true; RestForDevices = false; _setting = false;
            return;
        }
        _host.Settings.GatewayRest = value;
        _host.Save();
        AccessChanged();
        _host.Activity.Record((value ? "Gateway: other devices with the key can use the REST API (/gufo/v1)" : "Gateway: other devices can no longer use the REST API") +
            (NetworkOn ? "" : " (other devices aren't allowed right now)"));
    }

    /// <summary>0.62.0: allowed devices may also start, stop and switch through MCP.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(McpControlNote)), NotifyPropertyChangedFor(nameof(ManageNote))] private bool _mcpControlForDevices;

    /// <summary>Why control isn't in effect though ticked (key off, or MCP control off in Settings); empty when it is.</summary>
    public string McpControlNote => !McpForDevices || !McpControlForDevices ? ""
        : !RequireKey ? "Not in effect: it needs Require a key on."
        : !_host.Settings.McpControl ? "Not in effect: turn on starting and stopping for agent tools in Settings."
        : "";

    partial void OnMcpControlForDevicesChanged(bool value)
    {
        if (_setting) return;
        if (value && !Shell.ConfirmRisky("Devices with the Gateway's key will be able to start and stop your servers and switch profiles through MCP" +
                (RestForDevices ? " and the REST API" : "") + ". " +
                "Gufo Manager's memory check and busy checks still apply, and each action is written to Activity. Allow it?", "Gateway: other devices"))
        {
            _setting = true; McpControlForDevices = false; _setting = false;
            return;
        }
        _host.Settings.GatewayMcpControl = value;
        _host.Save();
        AccessChanged();
        _host.Activity.Record(value ? "Gateway: other devices with the key can start, stop and switch through MCP" : "Gateway: other devices can no longer start, stop or switch through MCP");
    }

    /// <summary>0.62.0: allowed devices may read Gufo Manager's MCP tools through the Gateway.</summary>
    [ObservableProperty] private bool _mcpForDevices;

    partial void OnMcpForDevicesChanged(bool value)
    {
        OnPropertyChanged(nameof(McpControlNote)); OnPropertyChanged(nameof(RestNote)); OnPropertyChanged(nameof(ManageNote));
        if (_setting) return;
        _host.Settings.GatewayMcp = value;
        _host.Save();
        AccessChanged();
        // 0.62.0 review: logged whether or not other devices are allowed right now, like the control setting.
        _host.Activity.Record((value ? "Gateway: other devices can read the MCP tools" : "Gateway: other devices can no longer use the MCP tools") +
            (NetworkOn ? "" : " (other devices aren't allowed right now)"));
    }

    partial void OnIsOnChanged(bool value) { OnPropertyChanged(nameof(NavBadge)); OnPropertyChanged(nameof(NavBadgeTip)); }

    partial void OnNetworkOnChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowKey)); OnPropertyChanged(nameof(NavBadge)); OnPropertyChanged(nameof(NavBadgeTip));
        if (_setting) return;
        if (value && !Shell.ConfirmRisky(
                "Devices on the networks you allow can then use the models running here, through the Gateway's port " +
                $"({_host.Settings.GatewayPort}). Your servers themselves stay on this PC only." +
                (StartOnDemand ? (_host.Settings.GatewayStartAny ? " They can also start any of your stopped servers, because \"Start it when an app asks for it\" is on."
                    : " They can also start a stopped server of the task profile, because \"Start it when an app asks for it\" is on.") : "") +
                " Networks Windows calls Public are never trusted on their own.\n\n" +
                (RequireKey ? "They need the Gateway's key, which you give them." : "No key is asked for: anyone on those networks can use your models and GPU.") +
                "\n\nWindows may ask whether Gufo Manager may use the network: allow it for the networks you mean (Private, and your VPN's). Let other devices in?",
                "Gateway: other devices"))
        {
            _setting = true; NetworkOn = false; _setting = false;
            return;
        }
        // Switching listens again (on the network, or on this PC only): answers in progress would end.
        if (InFlight > 0 && !Shell.ConfirmRisky($"{InFlight} request(s) are being answered through the Gateway. Change it now anyway? Those apps lose their answers.", "Gateway: other devices"))
        {
            _setting = true; NetworkOn = !value; _setting = false;
            return;
        }
        if (value && RequireKey) EnsureKey();
        _host.Settings.GatewayNetwork = value;
        _host.Save();
        Apply();
        _host.Activity.Record(value ? $"Gateway: other devices allowed ({Access(_host.Settings).Describe()}{(RequireKey ? ", with the key" : ", no key")})" : "Gateway: other devices no longer allowed");
    }

    partial void OnOwnNetworkChanged(bool value)
    {
        if (_setting) return;
        _host.Settings.GatewayOwnNetwork = value;
        _host.Save();
        AccessChanged();
    }

    partial void OnRequireKeyChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowKey)); OnPropertyChanged(nameof(RestNote)); OnPropertyChanged(nameof(McpControlNote)); OnPropertyChanged(nameof(ManageNote));
        if (_setting) return;
        if (!value && NetworkOn && !Shell.ConfirmRisky("Without the key, any device on the allowed networks can use your models. Stop asking for it?", "Gateway: other devices"))
        {
            _setting = true; RequireKey = true; _setting = false;
            return;
        }
        if (value) EnsureKey();
        _host.Settings.GatewayRequireKey = value;
        _host.Save();
        AccessChanged();
        if (NetworkOn) _host.Activity.Record(value ? "Gateway: other devices need the key" : "Gateway: other devices no longer need a key");
    }

    private void EnsureKey()
    {
        if (string.IsNullOrEmpty(_host.Settings.GatewayKey)) { _host.Settings.GatewayKey = "gm-" + Core.Settings.AppSettings.NewMcpToken(); _host.Save(); }
    }

    /// <summary>Who's allowed changed: the running Gateway uses it from the next request, and the page's lines follow.</summary>
    /// <summary>0.62.0: agent tools or their control changed in Settings: other devices' MCP access follows at once.</summary>
    public void McpSettingsChanged()
    {
        OnPropertyChanged(nameof(McpControlNote));
        AccessChanged();
    }

    private void AccessChanged()
    {
        if (_gateway is { OnNetwork: true }) _gateway.Network = Access(_host.Settings);
        RefreshNetworkText();
    }

    private void RefreshNetworkText()
    {
        var local = LocalNetworks.Read();
        var v4 = local.Where(n => n.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).ToList();
        var ranges = v4.Where(n => n.Trusted).Select(n => n.Range.ToString()).Distinct().ToList();
        OwnNetworkLabel = ranges.Count == 0 ? "This PC's network (none trusted right now)"
            : ranges.Count == 1 ? $"This PC's network ({ranges[0]})" : $"This PC's networks ({string.Join(", ", ranges)})";
        OwnNetworksText = v4.Count == 0 ? "" : string.Join(", ", v4.Where(n => n.Trusted).Select(n => $"{n.Name} {n.Range}").Distinct());
        var untrusted = v4.Where(n => !n.Trusted).Select(n => $"{n.Name} {n.Range} ({n.WhyNot})").Distinct().ToList();
        UntrustedText = untrusted.Count == 0 ? ""
            : $"Not trusted on {(untrusted.Count == 1 ? "its" : "their")} own: {string.Join(", ", untrusted)}. Add it below if you mean it.";

        // Only addresses the allow-list accepts: another device using one that's refused would only get an error.
        var port = _host.Settings.GatewayPort;
        var access = Access(_host.Settings);
        var rows = new List<GatewayAddressRow>();
        if (NetworkOn)
        {
            foreach (var n in v4.Where(n => access.Allows(n.Address)))
                rows.Add(new GatewayAddressRow($"{n.Name} {n.Address}", $"http://{n.Address}:{port}/v1", n.Dhcp));
            if (rows.Count > 0)
            {
                rows.Add(new GatewayAddressRow("This PC's name", $"http://{Environment.MachineName}:{port}/v1", false));
                // 0.62.0: the MCP address, for an app on the other device that speaks MCP.
                if (access.Mcp)
                    rows.Add(new GatewayAddressRow(access.McpControlInEffect ? "MCP" : "MCP (reading tools)", rows[0].Url[..^3] + "/mcp", rows[0].Dhcp));
                if (access.RestInEffect)
                    rows.Add(new GatewayAddressRow(access.McpControlInEffect ? "REST API" : "REST API (reading)", rows[0].Url[..^3] + "/gufo/v1", rows[0].Dhcp));
            }
        }
        if (!rows.SequenceEqual(DeviceUrls))
        {
            DeviceUrls.Clear(); foreach (var r in rows) DeviceUrls.Add(r);
            OnPropertyChanged(nameof(HasDeviceUrls)); OnPropertyChanged(nameof(AnyDhcp));
        }
        var key = _host.Settings.GatewayKey ?? "";
        KeyText = key.Length <= 10 ? key : key[..7] + new string('•', 12) + key[^4..];
    }

    [RelayCommand]
    private void AddRange()
    {
        if (!IpRange.TryParse(NewRange, out var r, out var error)) { RangeMessage = error!; return; }
        var text = r!.ToString();
        if (_host.Settings.GatewayRanges.Any(e => IpRange.FromEntry(e).Range?.ToString() == text)) { RangeMessage = $"{text} is already on the list."; return; }
        var label = new string(NewRangeLabel.Trim().Where(c => !char.IsControl(c)).Take(40).ToArray());
        var entry = label.Length == 0 ? text : $"{text} {label}";
        _host.Settings.GatewayRanges.Add(entry);
        _host.Save();
        Ranges.Add(new GatewayRangeRow(entry));
        OnPropertyChanged(nameof(HasRanges));
        NewRange = ""; NewRangeLabel = ""; RangeMessage = "";
        AccessChanged();
        if (NetworkOn) _host.Activity.Record($"Gateway: devices in {text}{(label.Length > 0 ? $" ({label})" : "")} allowed");
    }

    /// <summary>Ideas: Connect an app with a QR code: the address for the phone's camera (never the key).</summary>
    [RelayCommand] private void ShowDeviceQr(GatewayAddressRow? row)
    {
        if (row is null) return;
        var what = row.Url.EndsWith("/mcp", StringComparison.Ordinal) ? "the MCP server address" : row.Url.EndsWith("/gufo/v1", StringComparison.Ordinal) ? "the REST address" : "the base URL";
        Shell.ShowQr("Connect an app", row.Url,
            $"Scan it with the other device's camera and use it as {what} in the app" + (RequireKey ? ". Type the key there yourself: it isn't in the code." : "."));
    }

    [RelayCommand] private void CopyDeviceUrl(GatewayAddressRow? row)
    {
        if (row is null) return;
        Shell.Copy(row.Url);
        CopiedText = $"Copied {row.Url}. Use it as the base URL on the other device" + (RequireKey ? ", with the key as its API key." : ".");
    }

    /// <summary>The network changed (a VPN connected, a new Wi-Fi): read the adapters again.</summary>
    public void NetworkChanged()
    {
        LocalNetworks.Invalidate();
        RefreshNetworkText();
        if (_gateway is { OnNetwork: true }) _gateway.Network = Access(_host.Settings);
    }

    /// <summary>"Listening on your network · 2 devices connected now" (every 2 seconds while the page shows).</summary>
    private void RefreshNetworkStatus()
    {
        if (_gateway is not { OnNetwork: true }) { NetworkStatus = ""; return; }
        int n = 0;
        try
        {
            n = TcpTable.Read().Where(t => t.State == TcpState.Established && t.LocalPort == _host.Settings.GatewayPort && t.Remote is { } a && !PrivacyCheck.IsThisDevice(a))
                .Select(t => t.Remote!.ToString()).Distinct().Count();
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        NetworkStatus = "Listening on your network · " + (n == 0 ? "no other device connected now" : n == 1 ? "1 device connected now" : $"{n} devices connected now");
    }

    /// <summary>Ideas: the network a device comes from ("NetBird", "Ethernet", a range's label), or "".</summary>
    private string DeviceWhere(string address) =>
        System.Net.IPAddress.TryParse(address, out var a) ? VpnNames.Where(a, LocalNetworks.Cached(), _host.Settings.GatewayRanges) : "";

    /// <summary>
    /// Ideas: the first time a device is let in, a notification (no buttons; Block is on Connect > Other devices) and a
    /// line in Activity. Remembered by address on this PC only (not in exported settings), the newest 200.
    /// </summary>
    private void FirstVisit(string address, string network, string? servedBy)
    {
        var known = _host.Settings.GatewayKnownDevices ??= new();
        if (known.Contains(address)) return;
        known.Add(address);
        while (known.Count > 200) known.RemoveAt(0);
        _host.Save();
        var from = network.Length > 0 ? $"{address} ({network})" : address;
        _host.RaiseNotify("A new device used the Gateway", $"{from}, for the first time{(servedBy is { Length: > 0 } s ? $", with {s}" : "")}. You can block it on Connect.", page: Pages.Connect);
    }

    /// <summary>Refused requests from other devices go to Activity as one line a minute, not one each.</summary>
    private void CountRefused(GatewayRecord r)
    {
        _refused++;
        if (_refusedFrom.Count < 10) _refusedFrom.Add(r.From!);
        if (_refusedTimer is not null) return;
        _refusedTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _refusedTimer.Tick += (_, _) =>
        {
            _refusedTimer!.Stop(); _refusedTimer = null;
            _host.Activity.Record($"Gateway refused {_refused} request(s) from other devices ({string.Join(", ", _refusedFrom)}): not on an allowed network, no key or a wrong one, or from a web page");
            _refused = 0; _refusedFrom.Clear();
        };
        _refusedTimer.Start();
    }

    [RelayCommand]
    private void RemoveRange(GatewayRangeRow? row)
    {
        if (row is null) return;
        _host.Settings.GatewayRanges.Remove(row.Entry);
        _host.Save();
        Ranges.Remove(row);
        OnPropertyChanged(nameof(HasRanges));
        AccessChanged();
        if (NetworkOn) _host.Activity.Record($"Gateway: devices in {row.Text} no longer allowed");
    }

    [RelayCommand]
    private void CopyKey()
    {
        EnsureKey();
        Shell.Copy(_host.Settings.GatewayKey!);
        CopiedText = "Key copied. On the other device, paste it where the app asks for an API key.";
    }

    [RelayCommand]
    private void NewKey()
    {
        if (!string.IsNullOrEmpty(_host.Settings.GatewayKey) &&
            !Shell.ConfirmRisky("Devices using the current key stop getting answers until you give them the new one. Make a new key?", "Gateway: other devices"))
            return;
        _host.Settings.GatewayKey = "gm-" + Core.Settings.AppSettings.NewMcpToken();
        _host.Save();
        AccessChanged();
        _host.Activity.Record("Gateway: a new key for other devices; the old one no longer works");
        CopiedText = "New key made. Copy it to the devices you allow.";
    }

    /// <summary>After each request, on the UI thread.</summary>
    public event Action<GatewayRecord>? Served;

    // ---- 0.46.0: when a model isn't running
    public static GatewayWait[] WaitChoices { get; } = { new(60, "1 minute"), new(120, "2 minutes"), new(300, "5 minutes") };
    public static GatewayIdle[] IdleChoices { get; } = IdleStop.Choices.Select(m => new GatewayIdle(m, IdleStop.Describe(m))).ToArray();

    [ObservableProperty] private bool _startOnDemand;
    [ObservableProperty] private GatewayWait _waitChoice;
    [ObservableProperty] private GatewayIdle _idleChoice;

    partial void OnStartOnDemandChanged(bool value)
    {
        _host.Settings.GatewayStartOnDemand = value;
        _host.Save();
        if (_gateway is not null) _gateway.StartOnDemand = value ? _start : null;
    }
    /// <summary>0.62.0: which stopped servers a request may start.</summary>
    public static readonly string[] StartScopes = { "In the task profile", "Any of your servers" };
    public IReadOnlyList<string> StartScopeChoices => StartScopes;
    [ObservableProperty] private string _startScope = StartScopes[0];

    partial void OnStartScopeChanged(string value)
    {
        bool any = value == StartScopes[1];
        if (any == _host.Settings.GatewayStartAny) return;
        _host.Settings.GatewayStartAny = any;
        _host.Save();
        _host.Activity.Record(any ? "Gateway: apps may start any of your servers" : "Gateway: apps may start only the task profile's servers");
        RefreshNames();
    }

    partial void OnWaitChoiceChanged(GatewayWait value) { _host.Settings.GatewayWaitSeconds = value.Seconds; _host.Save(); }
    partial void OnIdleChoiceChanged(GatewayIdle value) { _host.Settings.GatewayIdleMinutes = value.Minutes; _host.Save(); }

    /// <summary>Starts or stops the Gateway as Settings say (on the UI thread).</summary>
    public void Apply()
    {
        _gateway?.Dispose();
        _gateway = null;
        var s = _host.Settings;
        Address = GatewayHost.Url(s.GatewayPort);
        if (!s.GatewayEnabled) { IsOn = false; Status = ""; return; }
        var gw = new GatewayHost(s.GatewayPort, ct => _ui.InvokeAsync(_snapshot, DispatcherPriority.Send, ct).Task);
        gw.Served += r => _ui.BeginInvoke(() => { Add(r); Served?.Invoke(r); });
        gw.StartOnDemand = s.GatewayStartOnDemand ? _start : null;
        gw.Mcp = McpForOthers;
        // Security review: a key asked for but none stored (a restored or hand-edited file) gets one; until then the
        // Gateway refuses every other device rather than letting them in without one.
        if (s.GatewayNetwork && s.GatewayRequireKey) EnsureKey();
        if (s.GatewayNetwork) gw.Network = Access(s);
        try
        {
            gw.Start();
            _gateway = gw;
            IsOn = true;
            Status = s.GatewayNetwork ? "On, for apps on this PC and the other devices you allow below." : "On, for apps on this PC only.";
        }
        catch (SocketException e)
        {
            gw.Dispose();
            IsOn = false;
            Status = $"Couldn't use port {s.GatewayPort}: {Core.Servers.ServerManager.PortProblem(s.GatewayPort, e)}. Pick another port below.";
        }
        RefreshNames();
        RefreshNetworkText();
        RefreshNetworkStatus();
    }

    public void Stop() { _gateway?.Dispose(); _gateway = null; }

    /// <summary>Requests being answered now (asked before Gufo Manager closes).</summary>
    public int InFlight => _gateway?.InFlight ?? 0;

    [RelayCommand]
    private void TurnOn()
    {
        _host.Settings.GatewayEnabled = true;
        _host.Save();
        Apply();
        _host.Activity.Record($"Gateway turned on at {Address}");
    }

    [RelayCommand]
    private void TurnOff()
    {
        if (InFlight > 0 && !Shell.ConfirmRisky($"{InFlight} request(s) are being answered through the Gateway. Turn it off anyway? Those apps lose their answers.", "Gateway"))
            return;
        _host.Settings.GatewayEnabled = false;
        _host.Save();
        Apply();
        _host.Activity.Record("Gateway turned off");
    }

    [RelayCommand]
    private void SavePort()
    {
        if (!int.TryParse(PortText, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1024 or > 65535)
        { Status = "The port must be a number from 1024 to 65535."; return; }
        if (port == _host.Settings.GatewayPort) return;
        // Moving restarts the Gateway: requests being answered would lose their answers, so ask first.
        if (InFlight > 0 && !Shell.ConfirmRisky($"{InFlight} request(s) are being answered through the Gateway. Move it to port {port} anyway? Those apps lose their answers.", "Gateway"))
            return;
        int old = _host.Settings.GatewayPort;
        _host.Settings.GatewayPort = port;
        _host.Save();
        Apply();
        _host.Activity.Record($"Gateway moved from port {old} to {port}; apps using the old address need the new one");
    }

    [RelayCommand] private void CopyAddress() { Shell.Copy(Address); CopiedText = "Copied. Use it as the base URL, and a name below as the model."; }

    /// <summary>The page shows: refresh what apps can use every 2 seconds until it's left.</summary>
    public void Shown(bool visible)
    {
        if (!visible) { _timer.Stop(); return; }
        RefreshNames();
        RefreshNetworkText();
        RefreshNetworkStatus();
        _timer.Start();
    }

    private void RefreshNames()
    {
        var now = _snapshot();
        ActiveText = now.ActiveProfile is { } p
            ? $"Profile: {p.Name}{(p.Id == _host.Settings.LastProfileId ? " (the one you last switched to)" : "")}."
            : "";
        var rows = GatewayRouter.Names(now).Select(n => new GatewayNameRow(n.Name, n.Server.Name)).ToList();
        if (!rows.SequenceEqual(Names)) { Names.Clear(); foreach (var r in rows) Names.Add(r); OnPropertyChanged(nameof(NoNames)); }
    }

    private void Add(GatewayRecord r)
    {
        var app = r.From is { } from ? "device " + from : AppName(r.ClientPort);
        if (r.From is { } who && NetworkAccess.BlockKey(who) is { } key && !IsThisPc(key))
        {
            var dev = Devices.FirstOrDefault(d => d.Address == key);
            if (dev is null)
            {
                dev = new GatewayDeviceRow(key) { Network = DeviceWhere(key) };
                Devices.Add(dev);
                // At most 50: the oldest not blocked go first (blocked ones always stay, so they can be unblocked).
                while (Devices.Count > MaxDevices && Devices.Where(d => !d.Blocked && d != dev).MinBy(d => d.LastSeen ?? DateTime.MinValue) is { } old) Devices.Remove(old);
                OnPropertyChanged(nameof(HasDevices));
            }
            dev.Requests++;
            dev.LastSeen = r.Time;
            if (r.Status is not (401 or 403)) FirstVisit(key, dev.Network, r.ServedBy);
        }
        if (r.From is not null && r.Status is 401 or 403) CountRefused(r);
        var answer = r.ServedBy is not null ? $"{r.ServedBy}{(r.Started ? ", started for it" : "")}{(r.Status == 200 ? "" : $" ({r.Status})")}" : $"refused ({r.Status})";
        var took = r.FirstByteMilliseconds is { } fb ? $"{r.Milliseconds / 1000.0:0.0} s (first part {fb / 1000.0:0.0} s)" : $"{r.Milliseconds / 1000.0:0.0} s";
        Recent.Insert(0, new GatewayRequestRow(r.Time.ToString("HH:mm:ss", CultureInfo.CurrentCulture), app,
            r.Asked.Length == 0 ? r.Path : r.Asked, r.Error is null ? answer : $"{answer}: {r.Error}", took, r.Status >= 400));
        while (Recent.Count > 30) Recent.RemoveAt(Recent.Count - 1);
        OnPropertyChanged(nameof(HasRecent));
    }

    /// <summary>The program that sent a request, from its TCP port (found once per port).</summary>
    public string AppName(int clientPort)
    {
        if (clientPort == 0) return "an app";
        if (_apps.TryGetValue(clientPort, out var n)) return n;
        try
        {
            var row = TcpTable.Read().FirstOrDefault(t => t.LocalPort == clientPort && t.RemotePort == _host.Settings.GatewayPort);
            n = row is null ? "an app" : _host.ProgramName(row.Pid);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { n = "an app"; }
        if (_apps.Count > 500) _apps.Clear();
        _apps[clientPort] = n;
        return n;
    }
}
