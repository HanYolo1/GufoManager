using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>The Server page's sub-pages.</summary>
public enum ServerPage { Overview, Settings, Log, Speed }

/// <summary>The sidebar pages, in their order in MainWindow.xaml.</summary>
public static class Pages
{
    public const int Server = 0, Models = 1, Connect = 2, Usage = 3, Updates = 4, Settings = 5, Help = 6;
}

/// <summary>An entry of the "Add a server" menu.</summary>
public sealed record AddServerChoice(ServerKind Kind, string Label, bool Enabled);

/// <summary>A coloured part of the GPU memory bar: who uses it, and its share of the total.</summary>
public sealed record MemorySegment(string Label, double Fraction, System.Windows.Media.Brush Fill);

/// <summary>A task profile button on the Server page; IsActive when what runs now is that profile.</summary>
public sealed record ProfileChip(TaskProfile Profile, string Name, bool IsActive, string Tip);

public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly DispatcherTimer _timer;
    private bool _polling;
    private bool _anyConnected;

    /// <summary>The window is open and not minimized (set by the window). Hidden and quiet, the poll slows down.</summary>
    public bool WindowShown
    {
        get => _windowShown;
        set
        {
            if (_windowShown == value) return;
            _windowShown = value;
            if (value && _timer.IsEnabled) { _timer.Interval = PollPace.Busy; _ = PollAsync(); }
        }
    }
    private bool _windowShown;

    public ServerViewModel TextServer { get; private set; }
    public ModelsViewModel Models { get; }
    public UpdatesViewModel Updates { get; }
    public SettingsViewModel Settings { get; }
    public OtherServersViewModel OtherServers { get; }
    /// <summary>Requests and tokens per program (Connect apps page).</summary>
    public UsageViewModel Usage { get; }
    public ConnectedAppsViewModel Apps { get; }
    private DateTime _lastGpuLook;

    [ObservableProperty] private int _selectedTab;

    // ---- Server page: sub-page, and the server picked on the Overview for Settings and Log
    [ObservableProperty] private ServerPage _serverPage = ServerPage.Overview;
    /// <summary>The managed server shown on Settings, Log and Speed (the text server until another card is picked).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SelectedServerItems))] private ServerViewModel _selectedServer = null!;
    /// <summary>
    /// The selected server as a one-item list. The sub-pages show it through an ItemsControl so each server gets
    /// its own controls: a ContentControl would reuse one set, and while switching, the model box would write the
    /// old server's (now missing) choice back as empty.
    /// </summary>
    public IReadOnlyList<ServerViewModel> SelectedServerItems => [SelectedServer];
    /// <summary>Set instead when the picked card is a server started elsewhere (no settings here).</summary>
    [ObservableProperty] private OtherServerRow? _selectedOutside;
    private readonly Dictionary<ServerProfile, ServerViewModel> _extraServers = new();

    /// <summary>"Text  ·  Qwen4 35B-A3B" or "Speech to text  ·  port 8081", above Settings and Log.</summary>
    public string SelectedTitle => SelectedOutside?.Title ?? SelectedServer.CardTitle;
    public bool OutsideSelected => SelectedOutside is not null;
    public bool ManagedSelected => SelectedOutside is null;
    /// <summary>The "started elsewhere" panel shows on Settings, Log and Speed when such a server is picked.</summary>
    public bool OutsidePanelVisible => SelectedOutside is not null && ServerPage != ServerPage.Overview;
    partial void OnServerPageChanged(ServerPage value)
    {
        OnPropertyChanged(nameof(OutsidePanelVisible));
        if (value == ServerPage.Speed) SelectedServer.LoadSpeedChart();
    }
    partial void OnSelectedServerChanged(ServerViewModel value)
    {
        OnPropertyChanged(nameof(SelectedTitle)); MarkSelection();
        if (value != TextServer) value.RefreshLog();
        if (ServerPage == ServerPage.Speed) value.LoadSpeedChart();
    }
    partial void OnSelectedOutsideChanged(OtherServerRow? value)
    {
        OnPropertyChanged(nameof(SelectedTitle)); OnPropertyChanged(nameof(OutsideSelected)); OnPropertyChanged(nameof(ManagedSelected)); OnPropertyChanged(nameof(OutsidePanelVisible));
        MarkSelection();
    }

    /// <summary>Picks a card: the text server, a managed extra server or one started elsewhere.</summary>
    [RelayCommand]
    private void SelectServer(object? card)
    {
        switch (card)
        {
            case ServerViewModel vm: SelectedOutside = null; SelectedServer = vm; break;
            case OtherServerRow { Profile: { } p }: SelectedOutside = null; SelectedServer = ExtraServer(p); break;
            case OtherServerRow r: SelectedOutside = r; break;
        }
    }

    [RelayCommand] private void OpenSettingsFor(object? card) { SelectServer(card); ServerPage = ServerPage.Settings; }
    [RelayCommand] private void OpenLogFor(object? card) { SelectServer(card); ServerPage = ServerPage.Log; }

    /// <summary>The settings view model of a managed extra server (made once, kept while it's managed).</summary>
    private ServerViewModel ExtraServer(ServerProfile p)
    {
        if (!_extraServers.TryGetValue(p, out var vm))
        {
            vm = new ServerViewModel(_host, p) { OtherPorts = () => _host.Settings.Servers.Where(x => x != p).Select(x => x.Port).Concat(OtherServers.Ports).Where(x => x != p.Port).ToList() };
            vm.FillModelChoices();
            _extraServers[p] = vm;
        }
        return vm;
    }

    /// <summary>Keeps the selection marks right after the rows are rebuilt; falls back to the text server when the pick is gone.</summary>
    private void MarkSelection()
    {
        if (SelectedServer is null) return;
        if (SelectedOutside is { } o && !OtherServers.Rows.Any(r => r.Outside?.Pid == o.Outside?.Pid && r.Outside is not null))
        {
            var managedNow = OtherServers.Rows.FirstOrDefault(r => r.Port == o.Port && r.Profile is not null);
            SelectedOutside = null;
            if (managedNow is not null) SelectedServer = ExtraServer(managedNow.Profile!);
            return;
        }
        if (SelectedServer != TextServer && !_host.Settings.Servers.Contains(SelectedServer.Profile)) { _extraServers.Remove(SelectedServer.Profile); SelectedServer = TextServer; return; }
        TextServer.IsSelected = SelectedOutside is null && SelectedServer == TextServer;
        foreach (var r in OtherServers.Rows)
            r.IsSelected = SelectedOutside is { } so ? r.Outside is not null && r.Outside.Pid == so.Outside?.Pid
                                                     : r.Profile is not null && r.Profile == SelectedServer.Profile;
    }

    /// <summary>The "Add a server" menu: one entry per kind, usable when a model of that kind is installed.</summary>
    public System.Collections.ObjectModel.ObservableCollection<AddServerChoice> AddChoices { get; } = new();

    public void RefreshAddChoices()
    {
        var man = InstalledManifest.Load(_host.Settings.ModelsDir);
        AddChoices.Clear();
        foreach (var kind in Enum.GetValues<ServerKind>())
        {
            int n = man?.ServableBy(kind).Count() ?? 0;
            AddChoices.Add(new AddServerChoice(kind, n == 0
                ? $"{kind.DisplayName()}  (no model installed)"
                : $"{kind.DisplayName()}  ({n} model{(n == 1 ? "" : "s")} installed)", n > 0));
        }
    }

    /// <summary>
    /// A new managed server of this kind: the first installed model it can serve, its kind's default port
    /// (or a free one from 8090), stopped. Its Settings page opens so the model and port can be changed before Start.
    /// </summary>
    [RelayCommand]
    private void AddServer(ServerKind kind)
    {
        var s = _host.Settings;
        var taken = s.Servers.Select(p => p.Port).Concat(OtherServers.Ports);
        var p = new ServerProfile
        {
            Id = ServerProfile.NewId(kind, s.Servers),
            Name = kind.DisplayName(),
            Kind = kind,
            Port = ServerPorts.Suggest(kind, taken, ServerManager.PortInUse),
        };
        s.Servers.Add(p);
        _host.Save();
        SelectedOutside = null;
        SelectedServer = ExtraServer(p);   // picks the first installed model and saves it
        ServerPage = ServerPage.Settings;
        // The kind's usual port held by a program that isn't a Gufo server: say who, so it isn't a mystery.
        var usual = ServerPorts.Default(kind);
        if (p.Port != usual && !taken.Contains(usual) && PortHolder.Who(usual) is { } who)
            Shell.Info($"Port {usual}, the usual one for {kind.DisplayName().ToLowerInvariant()}, is held by {who}, so the new server got port {p.Port}.");
    }

    [RelayCommand] private void CopyUrl(object? card)
    {
        if (card is OtherServerRow r) Shell.Copy(r.BaseUrl);
        else if (card is ServerViewModel vm) Shell.Copy(vm.BaseUrl);
    }

    /// <summary>
    /// Gufo Manager should run as a normal user: elevated and normal processes can't see or stop
    /// each other's servers, and anything it starts would run as administrator too.
    /// </summary>
    public static bool RunningElevated
    {
        get
        {
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
    }

    private static readonly string ElevatedWarning = RunningElevated
        ? "Gufo Manager is running as administrator. Close it and start it normally (not \"Run as administrator\"): " +
          "servers it starts now run as administrator, and a normal Gufo Manager or terminal can't see or stop them. Nothing it does needs admin rights."
        : "";

    /// <summary>The banner under the header: running as administrator, or a PC Gufo doesn't support.</summary>
    public string AppWarning => string.Join("\n\n", new[] { ElevatedWarning, _host.Settings.HardwareProblem ?? "" }.Where(w => w.Length > 0));
    public bool HasAppWarning => AppWarning.Length > 0;

    /// <summary>The result of the last hardware check, for the Help page.</summary>
    [ObservableProperty] private string _hardwareText = "";

    /// <summary>Which gufo.exe a hardware check is for: its path and file time (a new Gufo checks again).</summary>
    public static string? HardwareKey(string exe) =>
        File.Exists(exe) ? $"{exe}|{File.GetLastWriteTimeUtc(exe):O}" : null;

    /// <summary>
    /// Runs `gufo diagnose` once per Gufo version (or now, with force) and remembers whether Gufo
    /// supports this PC; servers don't start on one it doesn't. Returns the problem, or null.
    /// </summary>
    public async Task<string?> CheckHardwareAsync(bool force)
    {
        var s = _host.Settings;
        var key = HardwareKey(s.GufoExe);
        if (key is null) { HardwareText = "Install Gufo first: the check uses gufo diagnose."; return null; }
        if (!force && s.HardwareCheckedFor == key) { ShowHardwareResult(); return s.HardwareProblem; }
        HardwareText = "Checking this PC with gufo diagnose...";
        string output;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            output = (await _host.Cli.RunAsync(new[] { "diagnose" }, null, cts.Token)).Output;
        }
        catch (Exception e)
        {
            HardwareText = "Couldn't run gufo diagnose: " + Core.Util.ErrorHints.Explain(e);
            return null; // not remembered: tried again next start
        }
        s.HardwareProblem = HardwareCheck.ProblemFrom(output);
        s.HardwareCheckedFor = key;
        _host.Save();
        ShowHardwareResult();
        return s.HardwareProblem;
    }

    private void ShowHardwareResult()
    {
        HardwareText = _host.Settings.HardwareProblem is null
            ? "gufo diagnose says Gufo supports this PC."
            : "gufo diagnose says Gufo doesn't support this PC, so servers won't start. The details are at the top of the window.";
        OnPropertyChanged(nameof(AppWarning));
        OnPropertyChanged(nameof(HasAppWarning));
    }

    [RelayCommand]
    private async Task CheckHardware()
    {
        var problem = await CheckHardwareAsync(force: true);
        if (problem is not null) Shell.Error(problem);
    }

    /// <summary>The main window's last position and size (saved with the settings).</summary>
    public GufoManager.Core.Util.WindowBounds? SavedWindow
    {
        get => _host.Settings.Window;
        set
        {
            if (Equals(_host.Settings.Window, value)) return;
            _host.Settings.Window = value;
            _host.Save();
        }
    }

    public static string AppVersion => $"Gufo Manager {typeof(MainViewModel).Assembly.GetName().Version?.ToString(3)}";

    // ---- The status line under every page, and the tray menu's server list
    /// <summary>"2 of 3 servers running  ·  GPU 38.8 / 115.7 GB  ·  Gufo 0.40.0, up to date".</summary>
    [ObservableProperty] private string _statusLine = "";
    [ObservableProperty] private StatusTone _statusTone = StatusTone.Off;
    /// <summary>The servers part alone ("2 of 3 servers running"), for the tray icon's tooltip.</summary>
    public string ServersSummary { get; private set; } = "";

    private void UpdateStatusLine()
    {
        var managed = OtherServers.Rows.Where(r => r.IsManaged).ToList();
        int total = 1 + managed.Count;
        int running = (TextServer.IsManagedRunning ? 1 : 0) + managed.Count(r => r.IsRunning);
        int elsewhere = OtherServers.Rows.Count(r => !r.IsManaged);
        var servers = total == 1 ? $"Text server {TextServer.StateLabel.ToLowerInvariant()}"
            : running == total ? $"All {total} servers running"
            : running == 0 ? $"None of {total} servers running"
            : $"{running} of {total} servers running";
        if (elsewhere > 0) servers += $", {elsewhere} started elsewhere";
        ServersSummary = servers;
        var gpuPart = _memory is { } m ? $"GPU {MemoryPlan.Gb(Math.Max(m.Used, m.ServersBytes))} / {MemoryPlan.Gb(m.Total)}" : TextServer.GpuText;
        StatusLine = string.Join("  ·  ", new[] { servers, gpuPart, KeepingAwake ? "keeping the PC awake" : "", Updates.StatusShort }.Where(x => x.Length > 0));
        StatusTone = TextServer.StateTone == StatusTone.Bad ? StatusTone.Bad
            : TextServer.StateTone == StatusTone.Busy ? StatusTone.Busy
            : running > 0 ? StatusTone.Good : StatusTone.Off;
    }

    /// <summary>The tray menu's servers: the text server, then the others, each with Start/Stop where Gufo Manager can.</summary>
    public IReadOnlyList<TrayServer> TrayServers(Action showWindow)
    {
        var list = new List<TrayServer>();
        var t = TextServer;
        list.Add(new TrayServer($"Text  ·  {t.ModelName}", t.StateLabel, t.StateTone,
            t.Busy || t.State == ServerState.External ? null : t.ToggleText,
            () => _ = t.ToggleAsync(), t.BaseUrl, () => { showWindow(); SelectedTab = Pages.Server; ServerPage = ServerPage.Overview; SelectServer(t); }));
        foreach (var r in OtherServers.Rows.ToList())
        {
            var state = r.IsManaged ? (r.IsRunning ? "Running" : "Stopped") : "Started elsewhere";
            string? toggle = !r.IsManaged ? null : r.IsRunning ? "Stop" : "Start";
            var row = r;
            list.Add(new TrayServer($"{r.KindTitle}  ·  port {r.Port}", state, r.Tone, toggle,
                () => { if (row.IsRunning) OtherServers.StopCommand.Execute(row); else OtherServers.StartCommand.Execute(row); },
                r.BaseUrl, () => { showWindow(); SelectedTab = Pages.Server; ServerPage = ServerPage.Overview; SelectServer(row); }));
        }
        return list;
    }

    // ---- GPU memory planner (Server page) and the check before a start
    /// <summary>The bar's coloured parts: one per Gufo server using GPU memory, then other programs.</summary>
    public System.Collections.ObjectModel.ObservableCollection<MemorySegment> MemorySegments { get; } = new();
    [ObservableProperty] private bool _hasMemory;
    /// <summary>"GPU memory 42.5 of 115.7 GB (37%)".</summary>
    [ObservableProperty] private string _memoryText = "";
    /// <summary>The free part and the warning ("73.2 GB free  ·  warning at 90%"), or why there's no bar.</summary>
    [ObservableProperty] private string _memoryNote = "";
    [ObservableProperty] private double _memoryWarnFraction = 0.9;
    [ObservableProperty] private bool _memoryOverWarning;
    private MemoryPlan? _memory;
    private DateTime _memoryAt;

    private static readonly System.Windows.Media.Brush[] ServerFills = new[] { "#3B82F6", "#8B5CF6", "#14B8A6", "#F59E0B", "#EC4899", "#22C55E" }
        .Select(c => { var b = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(c)); b.Freeze(); return (System.Windows.Media.Brush)b; }).ToArray();
    private static readonly System.Windows.Media.Brush OtherFill = Frozen("#9CA3AF");
    private static System.Windows.Media.Brush Frozen(string c) { var b = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }

    private async Task RefreshMemoryAsync()
    {
        var (used, byPid) = await Task.Run(() => (GpuMemory.AdapterUsed(), GpuMemory.ByProcess()));
        ApplyMemory(used, byPid);
    }

    private void ApplyMemory(long? used, Dictionary<int, long> byPid)
    {
        _lastGpu = byPid;
        _memoryAt = DateTime.Now;
        var s = _host.Settings;
        var servers = new List<(MemoryUse Use, ServerProfile? Profile, bool Running)>();
        if (TextServer.Pid is { } tp && byPid.TryGetValue(tp, out var tb))
            servers.Add((new MemoryUse("Text server", tb), TextServer.Profile, TextServer.State == ServerState.Running));
        foreach (var r in OtherServers.Rows.ToList())
            if (r.Pid is { } pid && byPid.TryGetValue(pid, out var b))
                servers.Add((new MemoryUse($"{r.KindTitle} ({r.Port})", b), r.Profile, r.IsRunning));
        RecordMeasured(servers.Where(x => x.Profile is not null && x.Running).Select(x => (x.Profile!, x.Use.Bytes)));

        if (used is null || s.GpuTotalBytes <= 0)
        {
            _memory = null; HasMemory = false; MemorySegments.Clear();
            MemoryNote = used is null ? "" : "The GPU memory bar appears once the text server has loaded a model (Gufo's log says how much the GPU has).";
            return;
        }
        var plan = _memory = new MemoryPlan(s.GpuTotalBytes, used.Value, servers.Select(x => x.Use), s.GpuWarnPercent);
        MemorySegments.Clear();
        int i = 0;
        foreach (var u in plan.Servers)
            MemorySegments.Add(new MemorySegment($"{u.Name}  {MemoryPlan.Gb(u.Bytes)}", plan.Fraction(u.Bytes), GufoManager.App.Services.Accessible.Series(ServerFills[i % ServerFills.Length], i++)));
        if (plan.Other >= 100_000_000)
            MemorySegments.Add(new MemorySegment($"Other programs  {MemoryPlan.Gb(plan.Other)}", plan.Fraction(plan.Other), GufoManager.App.Services.Accessible.IsOn ? System.Windows.SystemColors.GrayTextBrush : OtherFill));
        MemoryText = plan.Summary;
        MemoryWarnFraction = plan.WarnFraction;
        MemoryOverWarning = plan.OverWarning;
        MemoryNote = $"{MemoryPlan.Gb(plan.Free)} free  ·  " + (plan.OverWarning
            ? $"past your {plan.WarnPercent}% warning: starting another server may fail or slow Windows down"
            : $"Gufo Manager asks before a start would pass {plan.WarnPercent}% (Settings)");
        HasMemory = true;
    }

    /// <summary>
    /// Remembers what each model used when it last ran here, for the check before a start. Kept apart from
    /// Gufo's own numbers; saved only when it moves by more than 5%.
    /// </summary>
    private void RecordMeasured(IEnumerable<(ServerProfile Profile, long Bytes)> running)
    {
        var m = _host.Settings.MeasuredGpuBytes;
        bool changed = false;
        foreach (var (p, bytes) in running)
        {
            var key = p.Model.Trim();
            if (key.Length == 0 || bytes < 50_000_000) continue;
            if (m.TryGetValue(key, out var old) && Math.Abs(old - bytes) <= old * 0.05) continue;
            m[key] = bytes; changed = true;
        }
        if (changed) _host.Save();
    }

    /// <summary>Before a start by hand: asks when it would take GPU memory past the warning.</summary>
    private bool ConfirmStart(ServerProfile p)
    {
        if (_host.Settings.GpuTotalBytes <= 0) return true;
        if (_memory is null || DateTime.Now - _memoryAt > TimeSpan.FromSeconds(15))
            ApplyMemory(GpuMemory.AdapterUsed(), GpuMemory.ByProcess());
        if (_memory is not { } plan) return true;
        var estimate = MemoryPlan.Estimate(p.Model, _host.Settings.MeasuredGpuBytes, Models.FileBytes(p.Model));
        var what = p == TextServer.Profile ? $"the text server ({TextServer.ModelName})" : $"the {p.Kind.DisplayName()} server ({p.Model})";
        var question = plan.StartWarning(what, estimate);
        return question is null || Shell.ConfirmRisky(question, "Start server: GPU memory");
    }

    // ---- Task profiles: named sets of servers, switched in one go (Server page and tray menu)
    public System.Collections.ObjectModel.ObservableCollection<ProfileChip> ProfileChips { get; } = new();
    public bool HasProfiles => ProfileChips.Count > 0;
    /// <summary>"Switching to Coding: stopping the text server..." while a switch runs.</summary>
    [ObservableProperty] private string _switchText = "";
    private bool _switching;
    private string _chipsKey = "";
    private DateTime _chipsAt;
    private Dictionary<int, long> _lastGpu = new();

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
        MemoryEstimate? Estimate(ServerProfile p) => !details ? null : MemoryPlan.Estimate(p.Model, s.MeasuredGpuBytes, Models.FileBytes(p.Model));
        var list = new List<ServerNow>();
        var t = TextServer;
        bool textRunning = t.IsManagedRunning;
        list.Add(new ServerNow(t.Profile.Id, $"Text server ({t.ModelName})", textRunning,
            textRunning ? Busy(t.LogFile, t.Profile.Port) : null,
            t.Pid is { } tp ? _lastGpu.GetValueOrDefault(tp) : 0, Estimate(t.Profile)));
        foreach (var r in OtherServers.Rows.Where(r => r.Profile is not null).ToList())
            list.Add(new ServerNow(r.Profile!.Id, $"{r.KindTitle} ({r.Model}, port {r.Port})", r.IsRunning,
                r.IsRunning ? Busy(s.LogFileFor(r.Profile), r.Port) : null,
                r.Pid is { } pid ? _lastGpu.GetValueOrDefault(pid) : 0, Estimate(r.Profile)));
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
    }

    [RelayCommand]
    private async Task SwitchProfile(object? arg)
    {
        var profile = arg switch { ProfileChip c => c.Profile, TaskProfile p => p, _ => null };
        if (profile is null || _switching) return;
        if (_memory is null || DateTime.Now - _memoryAt > TimeSpan.FromSeconds(15))
            ApplyMemory(GpuMemory.AdapterUsed(), GpuMemory.ByProcess());
        var plan = ProfileSwitch.Plan(profile, ServersNow());
        if (plan.NothingToDo) { Shell.Info($"What runs now is already \"{profile.Name}\"."); return; }
        var question = ProfileSwitch.Preview(profile.Name, plan, _memory);
        bool risky = plan.CutsSomethingOff || (_memory is { Total: > 0 } m && ProfileSwitch.UsedAfter(plan, Math.Max(m.Used, m.ServersBytes)) * 100.0 / m.Total >= m.WarnPercent);
        if (!(risky ? Shell.ConfirmRisky(question, "Switch profile") : Shell.Confirm(question, "Switch profile"))) return;

        var errors = await RunSwitchAsync(profile, plan);
        if (errors.Count > 0) Shell.Error($"Switched to \"{profile.Name}\", but some servers didn't start:\n\n{string.Join("\n", errors)}");
        await PollAsync();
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

    /// <summary>Stops and starts what a switch plan says (already agreed to); returns the servers that didn't start.</summary>
    private async Task<List<string>> RunSwitchAsync(TaskProfile profile, SwitchPlan plan)
    {
        _switching = true;
        var errors = new List<string>();
        try
        {
            foreach (var s in plan.Stop)
            {
                SwitchText = $"Switching to {profile.Name}: stopping {s.Name}...";
                if (s.Id == TextServer.Profile.Id) await TextServer.StopForSwitchAsync();
                else if (OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == s.Id) is { } row) await OtherServers.StopForSwitchAsync(row);
            }
            foreach (var s in plan.Start)
            {
                SwitchText = $"Switching to {profile.Name}: starting {s.Name}...";
                if (s.Id == TextServer.Profile.Id) await TextServer.StartForSwitchAsync();
                else if (OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == s.Id) is { } row &&
                         await Task.Run(() => OtherServers.StartForSwitch(row)) is { } err)
                    errors.Add($"{s.Name}: {err}");
            }
        }
        finally { _switching = false; SwitchText = ""; _chipsKey = ""; }
        return errors;
    }

    [RelayCommand]
    private void SaveProfile()
    {
        var now = ServersNow();
        var running = now.Where(x => x.Running).ToList();
        var what = running.Count == 0 ? "no servers (switching to it stops them all)" : string.Join(", ", running.Select(x => x.Name));
        var name = Shell.AskText("Save as a profile", $"A name for a profile that runs what runs now: {what}.\n\nFor example Coding, Writing, Voice or Art.");
        if (name is null) return;
        var profiles = _host.Settings.Profiles;
        if (profiles.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } same)
        {
            if (!Shell.Confirm($"There's already a profile called \"{same.Name}\". Change it to run what runs now ({what})?", "Save profile")) return;
            same.Servers = running.Select(x => x.Id).ToList();
        }
        else profiles.Add(ProfileSwitch.FromRunning(name, now, profiles));
        _host.Save();
        _chipsKey = "";
        RefreshProfileChips();
    }

    [RelayCommand]
    private void UpdateProfile(ProfileChip? chip)
    {
        if (chip is null) return;
        var running = ServersNow().Where(x => x.Running).ToList();
        if (!Shell.Confirm($"Change \"{chip.Name}\" to run what runs now: {(running.Count == 0 ? "no servers" : string.Join(", ", running.Select(x => x.Name)))}?", "Update profile")) return;
        chip.Profile.Servers = running.Select(x => x.Id).ToList();
        _host.Save(); _chipsKey = ""; RefreshProfileChips();
    }

    [RelayCommand]
    private void RenameProfile(ProfileChip? chip)
    {
        if (chip is null || Shell.AskText("Rename profile", "New name:", chip.Name) is not { } name) return;
        if (_host.Settings.Profiles.Any(p => p != chip.Profile && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        { Shell.Info($"There's already a profile called \"{name}\"."); return; }
        chip.Profile.Name = name;
        _host.Save(); _chipsKey = ""; RefreshProfileChips();
    }

    [RelayCommand]
    private void DeleteProfile(ProfileChip? chip)
    {
        if (chip is null || !Shell.Confirm($"Delete the profile \"{chip.Name}\"? Its servers and their settings stay as they are.", "Delete profile")) return;
        _host.Settings.Profiles.Remove(chip.Profile);
        _host.Save(); _chipsKey = ""; RefreshProfileChips();
    }

    /// <summary>The tray menu's Profiles submenu.</summary>
    public IReadOnlyList<TrayProfile> TrayProfiles()
    {
        RefreshProfileChips();
        return ProfileChips.Select(c => new TrayProfile(c.Name, c.IsActive, () => _ = SwitchProfile(c))).ToList();
    }

    // ---- A Gufo update scheduled for tonight: tried about once a minute
    private DateTime _scheduleLook;

    private async Task MaybeRunScheduledUpdateAsync(DateTime now)
    {
        if (_host.Settings.ScheduledUpdate is null || now - _scheduleLook < TimeSpan.FromMinutes(1)) return;
        _scheduleLook = now;
        if (now < _host.Settings.ScheduledUpdate.NotBefore) return;
        var running = OtherServers.Rows.Where(r => r.IsRunning).ToList();
        var logs = running.Select(r => r.LogPath).OfType<string>().ToList();
        if (TextServer.IsManagedRunning) logs.Add(TextServer.LogFile);
        bool open = logs.Distinct(StringComparer.OrdinalIgnoreCase).Any(l => GufoLog.OpenRequestsIn(l).Count > 0);
        var ports = running.Select(r => r.Port).Append(TextServer.Profile.Port);
        bool connected = ports.Any(p => _host.Users.Current(p) is not null);
        await Updates.RunScheduledIfDueAsync(open, connected);
    }

    // ---- Keeping the PC awake
    [ObservableProperty] private bool _keepingAwake;
    private DateTime _awakeLook;

    /// <summary>Every 10 seconds: should the PC stay awake (by the Settings choice), from server state and their logs.</summary>
    private void UpdateKeepAwake(DateTime now)
    {
        var mode = _host.Settings.KeepAwake;
        if (mode == KeepAwakeMode.Off) { KeepingAwake = false; Services.KeepAwake.Set(false); return; }
        if (now - _awakeLook < TimeSpan.FromSeconds(10)) return;
        _awakeLook = now;
        var running = OtherServers.Rows.Where(r => r.IsRunning).ToList();
        bool anyRunning = TextServer.IsManagedRunning || TextServer.State == ServerState.External || running.Count > 0;
        bool anyOpen = false;
        if (mode == KeepAwakeMode.WhileWorking)
        {
            var logs = running.Select(r => r.LogPath).OfType<string>().ToList();
            if (TextServer.IsManagedRunning) logs.Add(TextServer.LogFile);
            anyOpen = logs.Distinct(StringComparer.OrdinalIgnoreCase).Any(l => GufoLog.OpenRequestsIn(l).Count > 0);
        }
        KeepingAwake = KeepAwakePolicy.ShouldStayAwake(mode, anyRunning, anyOpen);
        Services.KeepAwake.Set(KeepingAwake);
    }

    /// <summary>Raised after every status poll (for the tray icon).</summary>
    public event Action? StatusUpdated;

    public MainViewModel(AppHost host)
    {
        _host = host;
        TextServer = new ServerViewModel(host, host.Settings.Servers[0]);
        OtherServers = new OtherServersViewModel(host, () => TextServer.Profile);
        TextServer.OtherPorts = () => OtherServers.Ports;
        _selectedServer = TextServer;
        TextServer.IsSelected = true;
        Models = new ModelsViewModel(host);
        Updates = new UpdatesViewModel(host);
        Usage = new UsageViewModel(host);
        Apps = new ConnectedAppsViewModel(host);
        Settings = new SettingsViewModel(host);

        Models.ModelsChanged += () => { TextServer.FillModelChoices(); RefreshAddChoices(); };
        TextServer.AddPartRequested += (id, role) => Models.AddPartById(id, role);
        TextServer.CheckModelRequested += id => Models.CheckModel(id);
        Models.CatalogChanged += () => TextServer.CatalogChanged();
        Updates.GufoChanged += async () => { await Models.RefreshAsync(); TextServer.ReloadFromProfile(); TextServer.FillModelChoices(); };
        Settings.Saved += async () => { await Updates.LoadInstalledAsync(); await Models.RefreshAsync(); TextServer.ReloadFromProfile(); TextServer.FillModelChoices(); };

        Settings.McpChanged += StartMcp;
        host.ConfirmStart = ConfirmStart;
        Models.GpuRoom = () => _memory is { } m ? (m.Total, m.Free) : _host.Settings.GpuTotalBytes > 0 ? (_host.Settings.GpuTotalBytes, Math.Max(0, _host.Settings.GpuTotalBytes - (GpuMemory.AdapterUsed() ?? 0))) : null;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += async (_, _) => await PollAsync();
    }

    public async Task StartAsync()
    {
        TextServer.FillModelChoices();
        RefreshAddChoices();
        await PollAsync();
        _timer.Start();
        StartMcp();
        await Updates.LoadInstalledAsync();
        await Models.RefreshAsync();
        _ = Updates.CheckOptionsAsync(notify: false);
    }

    partial void OnSelectedTabChanged(int value)
    {
        if (value == Pages.Models && !Models.Jobs.IsBusy) _ = Models.RefreshAsync();
        if (value == Pages.Connect) { Apps.Refresh(); RefreshSetupSources(); }
        if (value == Pages.Usage) Usage.Refresh();
        if (value == Pages.Help) Settings.RefreshEnvironment();
    }

    private readonly DateTime _startedAt = DateTime.Now;
    private DateTime _lastCheckLook;
    public static readonly TimeSpan FullCheckEvery = TimeSpan.FromDays(30);

    /// <summary>
    /// The monthly check of every installed model's files: at a quiet moment (no task or download
    /// running, the app open for 10 minutes), looked at every 10 minutes. The first time, the clock
    /// starts now; "Check all installed models" on the Models page runs it any time.
    /// </summary>
    private void MaybeRunMonthlyCheck(IReadOnlyList<GufoProcess> procs)
    {
        var now = DateTime.Now;
        if (now - _lastCheckLook < TimeSpan.FromMinutes(10)) return;
        _lastCheckLook = now;
        var checks = _host.Checks;
        if (checks.LastFullCheck is null) { checks.LastFullCheck = now; checks.Save(); return; }
        if (!checks.FullCheckDue(now, FullCheckEvery) || now - _startedAt < TimeSpan.FromMinutes(10)) return;
        if (Models.Jobs.IsBusy || procs.Any(p => Core.Models.DownloadMonitor.ParseInstallTarget(p.CommandLine) is not null)) return;
        Models.CheckAllInstalled("monthly check");
    }

    /// <summary>Every two seconds: server state, download progress, the log.</summary>
    private async Task PollAsync()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            var procs = await Task.Run(GufoProcesses.List);
            var st = await _host.Servers.GetStatusAsync(TextServer.Profile, procs);
            TextServer.ApplyStatus(st);
            if (SelectedTab == Pages.Server) TextServer.RefreshLog();
            if (SelectedTab == Pages.Server && SelectedServer != TextServer) SelectedServer.RefreshLog();
            // GPU memory per process is a slower query: every 10 seconds, and only while the Server page shows.
            Dictionary<int, long>? gpu = null;
            long? adapterUsed = null;
            if (SelectedTab == Pages.Server && DateTime.Now - _lastGpuLook > TimeSpan.FromSeconds(10))
            {
                _lastGpuLook = DateTime.Now;
                (adapterUsed, gpu) = await Task.Run(() => (GpuMemory.AdapterUsed(), GpuMemory.ByProcess()));
            }
            await TrackStartersAndUsersAsync(procs);
            OtherServers.Update(procs, gpu);
            if (gpu is not null) ApplyMemory(adapterUsed, gpu);
            OtherServers.StopIdle(procs, DateTime.Now);
            var now = DateTime.Now;
            if (SelectedTab == Pages.Server)
            {
                await OtherServers.CheckHealthAsync(now);
                OtherServers.UpdateActivity(now);
                TextServer.UpdateActivity(now);
            }
            TextServer.ExpireUndo(now);
            UpdateKeepAwake(now);
            if (SelectedTab == Pages.Server || _host.Settings.Profiles.Count > 0 && now - _chipsAt > TimeSpan.FromSeconds(10)) { _chipsAt = now; RefreshProfileChips(); }
            MarkSelection();
            WriteServerDirectory();
            TextServer.UsedByText = _host.Users.Text(TextServer.Profile.Port, now);
            UpdateStatusLine();
            await Models.PollDownloadsAsync(procs);
            MaybeRunMonthlyCheck(procs);
            var pace = PollPace.Next(WindowShown, Models.Jobs.IsBusy || _anyConnected || TextServer.State == ServerState.Starting ||
                procs.Any(p => Core.Models.DownloadMonitor.ParseInstallTarget(p.CommandLine) is not null));
            if (_timer.Interval != pace) _timer.Interval = pace;   // setting it restarts the wait
            await MaybeRunScheduledUpdateAsync(DateTime.Now);
            StatusUpdated?.Invoke();
        }
        catch (Exception) { /* a failed poll is retried on the next tick */ }
        finally { _polling = false; }
    }

    /// <summary>
    /// "Started by": a server started elsewhere has its starter looked up the first time it's seen
    /// (the starter often exits soon after). "Used by": the programs connected to each server's port.
    /// </summary>
    private async Task TrackStartersAndUsersAsync(IReadOnlyList<GufoProcess> procs)
    {
        var s = _host.Settings;
        var outside = OutsideServers.Find(GufoProcesses.InFolder(procs, s.GufoDir), s.Servers).Select(o => o.Pid).ToHashSet();
        var outsideProcs = procs.Where(p => outside.Contains(p.Pid)).ToList();
        await Task.Run(() => _host.Origins.Update(outsideProcs, GufoProcesses.Info, DateTime.Now));

        var tcp = await Task.Run(Core.Util.TcpTable.Read);
        var now = DateTime.Now;
        var ports = s.Servers.Select(p => p.Port)
            .Concat(procs.Select(p => ServerArgs.ParseServe(p.CommandLine)?.Port).OfType<int>())
            .Distinct();
        var uses = new Dictionary<int, ServerUse>();
        foreach (var port in ports)
            _host.Users.Record(port, uses[port] = ServerUsers.Find(tcp, port, Environment.ProcessId), _host.ProgramName, now);
        _host.Apps.Record(uses, _host.ProgramName, now);
        _anyConnected = uses.Values.Any(u => u.Any);
        if (SelectedTab == Pages.Connect) Apps.Refresh();
        await CountUsageAsync(uses, now);
    }

    private readonly Dictionary<string, (long Length, DateTime Written, IReadOnlyList<GufoLogLine> Lines)> _usageLogs = new();

    /// <summary>
    /// Requests and tokens per program, for the servers Gufo Manager runs (their logs are its own): each finished
    /// request goes to the program connected while it ran. A log is only read again when it has grown.
    /// </summary>
    private async Task CountUsageAsync(IReadOnlyDictionary<int, ServerUse> uses, DateTime now)
    {
        var s = _host.Settings;
        bool added = false;
        foreach (var p in s.Servers)
        {
            var log = s.LogFileFor(p);
            var info = new FileInfo(log);
            if (!info.Exists) continue;
            if (!_usageLogs.TryGetValue(log, out var cached) || cached.Length != info.Length || cached.Written != info.LastWriteTimeUtc)
            {
                var lines = await Task.Run(() => GufoLog.Tail(log));
                _usageLogs[log] = cached = (info.Length, info.LastWriteTimeUtc, lines);
            }
            var names = uses.TryGetValue(p.Port, out var use) ? UsageTracker.Names(use, _host.ProgramName) : new HashSet<string>();
            foreach (var r in _host.Usage.Check(p.Port, cached.Lines, names, now))
            {
                _host.UsageBook.Add(now, UsageServerName(p), r);
                added = true;
            }
        }
        if (added) { _host.UsageBook.Save(now); Usage.Refresh(); }
    }

    /// <summary>What Gufo Manager found, for the summary window.</summary>
    public async Task<IReadOnlyList<SummarySection>> SummaryAsync()
    {
        var s = _host.Settings;
        var version = (await _host.Cli.GetVersionAsync())?.Version;
        var installed = Models.Rows.Where(r => r.Installed).ToList();
        var running = new List<string>();
        if (TextServer.State == ServerState.Running || TextServer.State == ServerState.External)
            running.Add($"Text server, port {TextServer.Profile.Port}: {(TextServer.ServedModel.Length > 0 ? TextServer.ServedModel : TextServer.Profile.Model)}");
        foreach (var r in OtherServers.Rows.Where(r => r.IsRunning))
            running.Add($"{r.KindTitle}, port {r.Port}: {r.Model}{(r.IsManaged ? "" : $" ({r.StartedBy})")}");
        var p = TextServer.Profile;
        var setup = $"{(p.Model.Length > 0 ? p.Model : "no model chosen yet")} on port {p.Port}: " +
                    $"{(p.Context > 0 ? $"{p.Context:N0} tokens of context" : "the model's own context")}, " +
                    $"{(p.Sessions > 0 ? $"{p.Sessions} sessions" : "Gufo's default sessions")}, " +
                    $"speed-up {(p.Mtp is null ? "as Gufo recommends" : p.Mtp.Value ? "on" : "off")}.";
        return SetupSummary.Sections(new SummaryFacts(version, s.GufoDir, s.GpuTotalBytes, installed.Count,
            installed.Sum(r => r.OnDiskBytes ?? 0), s.ModelsDir, running, setup,
            TextServer.State == ServerState.Running, _host.Store.FilePath, s.LogDir));
    }

    [RelayCommand]
    private async Task ShowSummaryAsync() => ShowSummary("What Gufo Manager found", await SummaryAsync());

    /// <summary>Set by the app: shows the summary window over the main window.</summary>
    public Action<string, IReadOnlyList<SummarySection>> ShowSummary { get; set; } = (_, _) => { };

    /// <summary>"Text: Qwen4-35B-A3B": the server's kind and model, as the usage table shows it.</summary>
    private static string UsageServerName(ServerProfile p) =>
        $"{(p.Kind == ServerKind.Llm ? "Text" : p.Kind.DisplayName())}: {(p.Model.Contains('\\') || p.Model.Contains('/') ? Path.GetFileNameWithoutExtension(p.Model) : p.Model)}";

    public void StopPolling() => _timer.Stop();

    // ---- servers.json: the read-only server list for agent harnesses
    private string? _directoryJson;
    /// <summary>servers.json beside settings.json.</summary>
    public string ServerDirectoryPath => Path.Combine(Path.GetDirectoryName(_host.Store.FilePath)!, ServerDirectory.FileName);

    [RelayCommand] private void CopyServerDirectoryPath() { Shell.Copy(ServerDirectoryPath); TextServer.CopiedText = "Copied the path of servers.json."; }
    [RelayCommand] private void OpenServerDirectory() => Shell.OpenFile(ServerDirectoryPath);

    /// <summary>Every server Gufo Manager knows about, as servers.json lists them (the text server first).</summary>
    private List<DirectoryServer> DirectoryServers()
    {
        var t = TextServer;
        var servers = new List<DirectoryServer>
        {
            new(t.State == ServerState.External ? null : t.Profile.Id, t.Profile.Name, t.Profile.Kind.Subcommand(), t.Profile.Kind.DisplayName(),
                t.Profile.Port, ServerDirectory.BaseUrl(t.Profile.Port), t.ServedModel.Length > 0 ? t.ServedModel : t.Profile.Model,
                t.State is ServerState.Running or ServerState.Starting or ServerState.External, t.State == ServerState.External),
        };
        foreach (var r in OtherServers.Rows.ToList())
            servers.Add(new DirectoryServer(r.Profile?.Id, r.Profile?.Name ?? $"{r.KindTitle} (started elsewhere)", r.Kind.Subcommand(), r.KindTitle,
                r.Port, ServerDirectory.BaseUrl(r.Port), r.Model.Length > 0 ? r.Model : r.Profile?.Model ?? "", r.IsRunning, !r.IsManaged));
        return servers;
    }

    // ---- Per-harness setup (Connect apps): role-to-model settings from the running servers or a task profile
    public const string RunningNow = "Servers running now";
    /// <summary>"Servers running now", then each task profile's name.</summary>
    public System.Collections.ObjectModel.ObservableCollection<string> SetupSources { get; } = new() { RunningNow };
    [ObservableProperty] private string _setupSource = RunningNow;

    private void RefreshSetupSources()
    {
        var names = new[] { RunningNow }.Concat(_host.Settings.Profiles.Select(p => p.Name)).ToList();
        if (names.SequenceEqual(SetupSources)) return;
        var keep = SetupSource;
        SetupSources.Clear();
        foreach (var n in names) SetupSources.Add(n);
        SetupSource = names.Contains(keep) ? keep : RunningNow;
    }

    private (HarnessRoles Roles, string Source) SetupRoles()
    {
        var all = DirectoryServers();
        var profile = _host.Settings.Profiles.FirstOrDefault(p => p.Name == SetupSource);
        var chosen = profile is null ? all.Where(s => s.Running) : all.Where(s => s.Id is not null && profile.Servers.Contains(s.Id));
        return (HarnessRoles.Pick(chosen, TextServer.Profile.Id), profile is null ? "servers running now" : $"task profile \"{profile.Name}\"");
    }

    private void CopySetup(string app, Func<HarnessRoles, string, string> build, Func<HarnessRoles, bool> fits, string roleNames)
    {
        var (roles, source) = SetupRoles();
        if (roles.IsEmpty) { TextServer.CopiedText = $"No Gufo servers in {source}: start one, or pick a task profile."; return; }
        if (!fits(roles)) { TextServer.CopiedText = $"None of the servers in {source} has a {app} role ({roleNames}). Nothing copied."; return; }
        Shell.Copy(build(roles, source));
        var parts = new[] { roles.Main is null ? null : "main model", roles.Second is null ? null : "second text model",
            roles.Embed is null ? null : "embeddings", roles.Rerank is null ? null : "reranker", roles.Asr is null ? null : "speech to text" }.OfType<string>();
        TextServer.CopiedText = $"Copied {app} settings from {source}: {string.Join(", ", parts)}.";
    }

    [RelayCommand] private void CopyHermesRoles() => CopySetup("Hermes", HarnessSetup.Hermes, r => r.Main is not null || r.Asr is not null, "text or speech to text");
    [RelayCommand] private void CopyContinueRoles() => CopySetup("Continue", HarnessSetup.Continue, r => r.Main is not null || r.Embed is not null || r.Rerank is not null, "text, embeddings or reranker");

    /// <summary>servers.json's contents as of now (also MCP's list_servers).</summary>
    private string BuildServerDirectory(bool managerRunning)
    {
        var servers = DirectoryServers();
        var profiles = _host.Settings.Profiles;
        var now = profiles.Count == 0 ? new List<ServerNow>() : ServersNow(details: false);
        var active = profiles.FirstOrDefault(p => p.Servers.Count > 0 && ProfileSwitch.Matches(p, now));
        return ServerDirectory.Build(servers, profiles.Select(p => new DirectoryProfile(p.Id, p.Name, p.Servers.ToList())),
            active?.Id, managerRunning, AppVersion, DateTimeOffset.Now);
    }

    /// <summary>Writes servers.json when something in it changed (every 2 s while running, and once on exit with managerRunning false).</summary>
    public void WriteServerDirectory(bool managerRunning = true)
    {
        try
        {
            var json = BuildServerDirectory(managerRunning);
            if (ServerDirectory.SameExceptTime(json, _directoryJson)) return;
            ServerDirectory.Write(ServerDirectoryPath, json);
            _directoryJson = json;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* tried again in 2 s */ }
    }

    [ObservableProperty] private string _diagnosticsText = "";

    /// <summary>
    /// Puts a report for asking for help on the clipboard: versions, the text server's state and
    /// command line, disk space, settings, `gufo diagnose` and the ends of the logs. The user's
    /// name and anything that looks like a token are replaced.
    /// </summary>
    [RelayCommand]
    private async Task CopyDiagnosticsAsync()
    {
        DiagnosticsText = "Collecting (gufo diagnose takes a few seconds)...";
        try
        {
            var s = _host.Settings;
            var version = await _host.Cli.GetVersionAsync();
            string? diagnose = null;
            if (_host.Cli.Exists)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                try { diagnose = (await _host.Cli.RunAsync(new[] { "diagnose" }, null, cts.Token)).Output; }
                catch (OperationCanceledException) { diagnose = "(gufo diagnose didn't finish within 60 seconds)"; }
            }
            static IReadOnlyList<string> Tail(string path, int n) =>
                Core.Util.FileTail.Read(path).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).TakeLast(n).ToList();
            string Disk(string label, string dir) =>
                $"{label}: {dir} ({Core.Util.DiskSpace.DriveOf(dir)} {(Core.Util.DiskSpace.FreeBytes(dir) is { } f ? Core.Util.Format.Size(f) + " free" : "free space unknown")})";
            var input = new Core.Util.DiagnosticsInput(
                AppVersion,
                $"{Environment.OSVersion.VersionString} ({System.Runtime.InteropServices.RuntimeInformation.OSArchitecture})",
                version is null ? null : $"{version.Version}{(version.Commit is null ? "" : " (" + version.Commit + ")")}",
                $"{TextServer.StateLabel}{(TextServer.ServedModel.Length > 0 ? ", serving " + TextServer.ServedModel : "")}",
                TextServer.RunningCommandLine,
                Core.Settings.SettingsTransfer.Export(s),
                Disk("Gufo", s.GufoDir) + "\r\n" + Disk("Models", s.ModelsDir),
                diagnose,
                Tail(TextServer.LogFile, 60),
                Tail(App.ErrorLogPath, 30));
            var text = Core.Util.Diagnostics.Build(input,
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName);
            Shell.Copy(text);
            DiagnosticsText = $"Copied ({text.Split('\n').Length} lines). Your user name and anything that looks like a token are replaced; read it before posting it anywhere.";
        }
        catch (Exception e) { DiagnosticsText = "Couldn't collect diagnostics: " + Core.Util.ErrorHints.Explain(e); }
    }
}
