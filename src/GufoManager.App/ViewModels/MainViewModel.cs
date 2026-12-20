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
public enum ServerPage { Overview, Settings, Log, Benchmarks, Chat }

/// <summary>The sidebar pages, in their order in MainWindow.xaml.</summary>
public static class Pages
{
    public const int Server = 0, Profiles = 1, Models = 2, Connect = 3, Gateway = 4, Privacy = 5, Usage = 6, Hardware = 7, Updates = 8, Settings = 9, Help = 10;
}

/// <summary>An entry of the "Add a server" menu.</summary>
/// <param name="Engine">0.36.0: another engine's id, for a server it runs; null for a Gufo server.</param>
public sealed record AddServerChoice(ServerKind Kind, string Label, bool Enabled, string? Engine = null);

/// <summary>A coloured part of the GPU memory bar: who uses it, and its share of the total.</summary>
public sealed record MemorySegment(string Label, double Fraction, System.Windows.Media.Brush Fill);

/// <summary>A task profile button on the Server page; IsActive when what runs now is that profile.</summary>
public sealed record ProfileChip(TaskProfile Profile, string Name, bool IsActive, string Tip)
{
    public override string ToString() => IsActive ? $"Profile {Name}, running now" : $"Profile {Name}";
}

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
    /// <summary>0.43.0: the Hardware page (the GPU now, power modes).</summary>
    public HardwareViewModel Hardware { get; }
    public PrivacyViewModel Privacy { get; }

    /// <summary>0.57.0: the managed servers for the privacy check.</summary>
    private IReadOnlyList<PrivacyServer> PrivacyServers()
    {
        var rows = OtherServers.Rows.ToList();
        return _host.Settings.Servers.Select(p =>
        {
            int? pid = p == TextServer.Profile ? TextServer.Pid : rows.FirstOrDefault(r => r.Profile == p)?.Pid;
            return new PrivacyServer(p.Name, p.Port, pid, pid is not null, ServerArgs.AsksForNetwork(p));
        }).ToList();
    }

    /// <summary>0.57.0: the privacy check's "Restart it on this PC only": the same as Restart on the server's page.</summary>
    private void RestartOnPort(int port)
    {
        var p = _host.Settings.Servers.FirstOrDefault(x => x.Port == port);
        if (p is null) return;
        var vm = p == TextServer.Profile ? TextServer : ExtraServer(p);
        if (vm.RestartCommand.CanExecute(null)) vm.RestartCommand.Execute(null);
        else Shell.Info($"{p.Name} can't be restarted right now. Stop and start it on the Server page.");
    }
    /// <summary>0.45.0: the Gateway page.</summary>
    public GatewayViewModel Gateway { get; }
    public ConnectedAppsViewModel Apps { get; }
    private DateTime _lastGpuLook;

    [ObservableProperty] private int _selectedTab;
    /// <summary>0.41.1: the text server's status line shows above every page but the Server page, whose card says the same.</summary>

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
    public string SelectedTitle => SelectedOutside?.Title
        ?? (SelectedServer.ModelName.Length > 0 ? $"{SelectedServer.CardTitle}  ·  {SelectedServer.ModelName}" : SelectedServer.CardTitle);
    /// <summary>0.59.2: the Server page's large title: "Server" on the list, the server's name on its own page.</summary>
    public string? ServerPageTitle => ServerPage == ServerPage.Overview ? null : SelectedTitle;
    public bool ManagedSelected => SelectedOutside is null;
    /// <summary>The "started elsewhere" panel shows on Settings, Log and Speed when such a server is picked.</summary>
    public bool OutsidePanelVisible => SelectedOutside is not null && ServerPage != ServerPage.Overview;
    partial void OnServerPageChanged(ServerPage value)
    {
        OnPropertyChanged(nameof(ServerPageTitle));
        OnPropertyChanged(nameof(OutsidePanelVisible));
        if (value == ServerPage.Benchmarks) SelectedServer.LoadBenchmarks();
    }
    partial void OnSelectedServerChanged(ServerViewModel value)
    {
        OnPropertyChanged(nameof(SelectedTitle)); OnPropertyChanged(nameof(ServerPageTitle)); NotifySelectedStart(); MarkSelection();
        if (value != TextServer) value.RefreshLog();
        if (ServerPage == ServerPage.Benchmarks) value.LoadBenchmarks();
    }
    partial void OnSelectedOutsideChanged(OtherServerRow? value)
    {
        OnPropertyChanged(nameof(SelectedTitle)); OnPropertyChanged(nameof(ServerPageTitle)); OnPropertyChanged(nameof(ManagedSelected)); OnPropertyChanged(nameof(OutsidePanelVisible));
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

    /// <summary>The Server page's Overview (from an empty state elsewhere, such as the Gateway's names).</summary>
    [RelayCommand] private void OpenServers() { SelectedTab = Pages.Server; ServerPage = ServerPage.Overview; }
    [RelayCommand] private void OpenSettingsFor(object? card) { SelectServer(card); ServerPage = ServerPage.Settings; }
    /// <summary>0.59.0: from a server's own page back to the list of servers.</summary>
    [RelayCommand] private void BackToServers() => ServerPage = ServerPage.Overview;
    [RelayCommand] private void OpenLogFor(object? card) { SelectServer(card); ServerPage = ServerPage.Log; }

    /// <summary>The settings view model of a managed extra server (made once, kept while it's managed).</summary>
    private ServerViewModel ExtraServer(ServerProfile p)
    {
        if (!_extraServers.TryGetValue(p, out var vm))
        {
            vm = new ServerViewModel(_host, p) { WatchedElsewhere = true, CompareSources = RunningTextServers, OtherPorts = () => _host.Settings.Servers.Where(x => x != p).Select(x => x.Port).Concat(OtherServers.Ports).Where(x => x != p.Port).ToList() };
            vm.FillModelChoices();
            WireEngines(vm);
            _extraServers[p] = vm;
        }
        return vm;
    }

    /// <summary>Every running text server, managed or started elsewhere, for the test chat's "Compare with".</summary>
    private List<CompareTarget> RunningTextServers()
    {
        var list = new List<CompareTarget>();
        if (TextServer.IsText && TextServer.State == ServerState.Running)
            list.Add(new CompareTarget(TextServer.Profile.Name, TextServer.BaseUrl, TextServer.ServedModel, TextServer.Profile.Port));
        list.AddRange(OtherServers.Rows.Where(r => r.Kind == ServerKind.Llm && r.IsRunning)
            .Select(r => new CompareTarget(r.Profile?.Name ?? $"Port {r.Port}", r.BaseUrl, r.Model, r.Port)));
        return list;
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
            // 0.41.1: a model the Models page lists whose files are gone says so, rather than "no model installed".
            bool missing = n == 0 && Models.InstalledRows.Any(r => r.Missing.Count > 0 && ModelKinds.ServerKindOf(r.Model.Extension) == kind);
            AddChoices.Add(new AddServerChoice(kind, n == 0
                ? $"{kind.DisplayName()}  ({(missing ? "files missing: see Models" : "no model installed")})"
                : $"{kind.DisplayName()}  ({n} model{(n == 1 ? "" : "s")} installed)", n > 0));
        }
        // 0.36.0: a text server on each registered engine, and the way to register one.
        foreach (var e in _host.Settings.Engines)
            AddChoices.Add(new AddServerChoice(ServerKind.Llm, $"On {e.Name}  (other engine)", true, e.Id));
        AddChoices.Add(new AddServerChoice(ServerKind.Llm, "Other engine...  (Settings)", true, ""));
    }

    /// <summary>
    /// A new managed server of this kind: the first installed model it can serve, its kind's default port
    /// (or a free one from 8090), stopped. Its Settings page opens so the model and port can be changed before Start.
    /// </summary>
    [RelayCommand]
    private void AddServer(AddServerChoice choice)
    {
        if (choice.Engine is "") { SelectedTab = Pages.Settings; Settings.ShowEngines(); return; }
        if (choice.Engine is { } engine) { AddEngineServer(engine); return; }
        var kind = choice.Kind;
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
        SelectedServer = ExtraServer(p);   // picks the first installed model and saves it; GPU or NPU is the user's choice on its Settings page
        ServerPage = ServerPage.Settings;
        // The kind's usual port held by a program that isn't a Gufo server: say who, so it isn't a mystery.
        var usual = ServerPorts.Default(kind);
        if (p.Port != usual && !taken.Contains(usual) && PortHolder.Who(usual) is { } who)
            Shell.Info($"Port {usual}, the usual one for {kind.DisplayName().ToLowerInvariant()}, is held by {who}, so the new server got port {p.Port}.");
    }

    /// <summary>
    /// 0.40.1: the picked server is stopped, so its Settings page offers Start at the top (a new server opens on its
    /// Settings page; starting it shouldn't need a trip back to the Overview).
    /// </summary>
    public bool SelectedStopped => SelectedServer == TextServer
        ? TextServer.State == ServerState.Stopped
        : !OtherServers.IsRunning(SelectedServer.Profile);

    /// <summary>
    /// 0.41.1: why the picked server can't start yet: no model chosen, or its Gufo model isn't downloaded.
    /// Empty when it can start, and for GGUF files and other engines, whose files Gufo Manager doesn't track.
    /// </summary>
    public string SelectedStartBlock
    {
        get
        {
            var p = SelectedServer.Profile;
            if (p.IsOtherEngine || ServerArgs.IsGgufPath(p.Model)) return "";
            if (p.Model.Length == 0) return "Choose a model below first.";
            if (Models.Rows.Count == 0) return "";      // Gufo's list isn't read yet: don't guess
            var row = Models.Rows.FirstOrDefault(r => r.Id == p.Model);
            return row is { Installed: true } ? "" : $"{p.Model} isn't downloaded yet: download it first.";
        }
    }

    /// <summary>An installed Gufo model with files missing (often an optional part such as a drafter): a warning, Start stays.</summary>
    private ModelRowViewModel? SelectedMissingRow =>
        SelectedServer.Profile is { IsOtherEngine: false } p && Models.Rows.FirstOrDefault(r => r.Id == p.Model) is { Installed: true, Missing.Count: > 0 } row ? row : null;
    /// <summary>0.59.0: a short headline; the parts, one by one, are in SelectedMissingDetail (behind the info button).</summary>
    private string SelectedMissing => SelectedMissingRow is { } row
        ? (row.MissingBytes > 0 ? $"Needs {Format.Size(row.MissingBytes)} of downloads." : "Some of its files are missing.") : "";
    public string SelectedMissingDetail => SelectedMissingRow is { } row ? row.MissingText + ". It may not start until it's downloaded again." : "";
    public bool SelectedCanStart => SelectedStartBlock.Length == 0;
    public bool SelectedNeedsDownload => SelectedStartBlock.Length > 0 && SelectedServer.Profile.Model.Length > 0 || SelectedMissing.Length > 0;
    public string SelectedStartText => !SelectedCanStart ? SelectedStartBlock
        : SelectedMissing.Length > 0 ? "Stopped. " + SelectedMissing
        : "Stopped. Changes save as you make them; start it when it's set up.";

    private void NotifySelectedStart()
    {
        OnPropertyChanged(nameof(SelectedStopped)); OnPropertyChanged(nameof(SelectedStartBlock)); OnPropertyChanged(nameof(SelectedCanStart));
        OnPropertyChanged(nameof(SelectedNeedsDownload)); OnPropertyChanged(nameof(SelectedStartText)); OnPropertyChanged(nameof(SelectedMissingDetail));
    }

    /// <summary>The Start bar's Download: the model on the Models page (Installed to download lost files again, else Get models).</summary>
    [RelayCommand]
    private void GetSelectedModel()
    {
        var id = SelectedServer.Profile.Model;
        SelectedTab = Pages.Models;
        if (Models.Rows.FirstOrDefault(r => r.Id == id) is { Installed: true }) Models.View = ModelsView.Installed;
        else { Models.View = ModelsView.Catalog; Models.Search = id; }
    }

    /// <summary>Start on a server's Settings page: starts it with the saved settings and goes back to the Overview to watch it load.</summary>
    [RelayCommand]
    private async Task StartFromSettingsAsync()
    {
        if (SelectedServer == TextServer) { if (TextServer.State == ServerState.Stopped) await TextServer.ToggleAsync(); }
        else OtherServers.StartSaved(SelectedServer.Profile);
        ServerPage = ServerPage.Overview;
        NotifySelectedStart();
    }

    /// <summary>0.36.0: a server's "Add an engine..." opens Settings > Other engines; an engine switch updates the cards.</summary>
    private void WireEngines(ServerViewModel vm)
    {
        vm.OpenEngines = () => { SelectedTab = Pages.Settings; Settings.ShowEngines(); };
        vm.EngineSwitched += () => OtherServers.EnginesChanged();
    }

    /// <summary>
    /// 0.36.0: a new text server run by another engine, on a spare port, stopped. Its Settings page opens to pick the
    /// model (a GGUF file or folder, or the engine's own model name).
    /// </summary>
    private void AddEngineServer(string engineId)
    {
        var s = _host.Settings;
        if (s.Engines.FirstOrDefault(e => e.Id == engineId) is not { } engine) return;
        var taken = s.Servers.Select(p => p.Port).Concat(OtherServers.Ports).Append(ServerPorts.Default(ServerKind.Llm)).ToList();
        var id = Core.Servers.Engines.NewId(engine.Name, Array.Empty<Core.Servers.EngineDef>());
        for (int n = 2; s.Servers.Any(p => p.Id == id); n++) id = $"{Core.Servers.Engines.NewId(engine.Name, Array.Empty<Core.Servers.EngineDef>())}-{n}";
        var p = new ServerProfile
        {
            Id = id,
            Name = engine.Name,
            Kind = ServerKind.Llm,
            Engine = engine.Id,
            Port = ServerPorts.Suggest(ServerKind.Llm, taken, ServerManager.PortInUse),
        };
        s.Servers.Add(p);
        _host.Save();
        _host.Activity.Record($"Added the server {p.Name} on port {p.Port}, run by {engine.Name} (another engine)");
        SelectedTab = Pages.Server;
        SelectedOutside = null;
        SelectedServer = ExtraServer(p);
        ServerPage = ServerPage.Settings;
    }

    /// <summary>
    /// 0.41.0: a new text server for one of the user's own models (Bring your own model), on a spare port, stopped,
    /// on the model's engine. Its Settings page opens, with Start at the top.
    /// </summary>
    public void AddOwnServer(Core.Models.OwnModel m)
    {
        var s = _host.Settings;
        var taken = s.Servers.Select(p => p.Port).Concat(OtherServers.Ports).Append(ServerPorts.Default(ServerKind.Llm)).ToList();
        var engine = m.Engine is { } id ? s.Engines.FirstOrDefault(e => e.Id == id) : null;
        var p = new ServerProfile
        {
            Id = ServerProfile.NewId(ServerKind.Llm, s.Servers),
            Name = m.Name,
            Kind = ServerKind.Llm,
            Model = m.Path,
            Engine = engine?.Id,
            OwnModel = m.Id,
            Port = ServerPorts.Suggest(ServerKind.Llm, taken, ServerManager.PortInUse),
            // Another engine would otherwise take the model's whole trained context (a million tokens for Qwen4).
            Context = engine is not null ? 131072 : 0,
        };
        s.Servers.Add(p);
        _host.Save();
        _host.Activity.Record($"Added the server {p.Name} on port {p.Port} for your own model {m.Name}" + (engine is null ? "" : $", run by {engine.Name}"));
        SelectedTab = Pages.Server;
        SelectedOutside = null;
        SelectedServer = ExtraServer(p);
        ServerPage = ServerPage.Settings;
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
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SidebarTip))] private string _statusLine = "";
    /// <summary>0.60.1: the sidebar foot's tooltip: the status line, then Gufo Manager's version.</summary>
    public string SidebarTip => StatusLine.Length == 0 ? AppVersion : StatusLine + Environment.NewLine + AppVersion;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ServerNavBadge))] private StatusTone _statusTone = StatusTone.Off;
    /// <summary>0.59.0: a red "!" on Server in the sidebar while a server crashed or needs the user (the bottom bar that said so is gone).</summary>
    public string ServerNavBadge => StatusTone == StatusTone.Bad ? "!" : "";
    /// <summary>The servers part alone ("2 of 3 servers running"), for the tray icon's tooltip.</summary>
    public string ServersSummary { get; private set; } = "";
    /// <summary>0.41.1: any server runs (Gufo Manager's or another app's): "Stop all..." is greyed out otherwise.</summary>
    [ObservableProperty] private bool _anyRunning;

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
        AnyRunning = running + elsewhere > 0 || TextServer.State != ServerState.Stopped;
        var gpuPart = _memory is { } m ? $"GPU {MemoryPlan.Gb(Math.Max(m.Used, m.ServersBytes))} / {MemoryPlan.Gb(m.Total)}" : TextServer.GpuText;
        StatusLine = string.Join("  ·  ", new[] { servers, gpuPart, KeepingAwake ? "keeping the PC awake" : "", Updates.StatusShort }.Where(x => x.Length > 0));
        StatusTone = TextServer.StateTone == StatusTone.Bad || OtherServers.Rows.Any(r => r.Tone == StatusTone.Bad) ? StatusTone.Bad
            : TextServer.StateTone == StatusTone.Busy ? StatusTone.Busy
            : running > 0 ? StatusTone.Good : StatusTone.Off;
    }

    /// <summary>
    /// The tray menu's servers (redesign: what runs, and the main model even when stopped; <paramref name="all"/>, for
    /// Ctrl+K, every setup), each with Start/Stop where Gufo Manager can.
    /// </summary>
    public IReadOnlyList<TrayServer> TrayServers(Action showWindow, bool all = false)
    {
        var list = new List<TrayServer>();
        var t = TextServer;
        var main = Main.Profile;
        static string Title(ServerProfile? p, string fallback) => p is { Nickname.Length: > 0 } ? p.Nickname : fallback;
        if (all || t.State != ServerState.Stopped || t.Profile == main)
            list.Add(new TrayServer(Title(t.State == ServerState.External ? null : t.Profile, $"Text  ·  {t.ModelName}"), t.StateLabel, t.StateTone,
                t.Busy || t.State == ServerState.External ? null : t.ToggleText,
                () => _ = t.ToggleAsync(), t.BaseUrl, () => { showWindow(); SelectedTab = Pages.Server; ServerPage = ServerPage.Overview; SelectServer(t); }));
        foreach (var r in OtherServers.Rows.ToList())
        {
            if (!all && !r.IsRunning && r.Profile != main) continue;
            var state = r.IsManaged ? (r.IsRunning ? "Running" : "Stopped") : "Started elsewhere";
            string? toggle = !r.IsManaged ? null : r.IsRunning ? "Stop" : "Start";
            var row = r;
            list.Add(new TrayServer(Title(r.Profile, $"{r.KindTitle}  ·  port {r.Port}"), state, r.Tone, toggle,
                () => { if (row.IsRunning) OtherServers.StopCommand.Execute(row); else OtherServers.StartCommand.Execute(row); },
                r.BaseUrl, () => { showWindow(); SelectedTab = Pages.Server; ServerPage = ServerPage.Overview; SelectServer(row); }));
        }
        return list;
    }

    // ---- A Gufo update scheduled for tonight: tried about once a minute
    private DateTime _scheduleLook;

    private async Task MaybeRunScheduledUpdateAsync(DateTime now)
    {
        if (_host.Settings.ScheduledUpdate is null || !Clock.Due(_scheduleLook, now, TimeSpan.FromMinutes(1))) return;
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
        if (!Clock.Due(_awakeLook, now, TimeSpan.FromSeconds(10))) return;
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
        TextServer.CompareSources = RunningTextServers;
        TextServer.Connected = () => _ = RunAppCheckAsync(notify: false);
        WireEngines(TextServer);
        TextServer.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(ServerViewModel.State) or nameof(ServerViewModel.Model)) NotifySelectedStart(); };
        _selectedServer = TextServer;
        TextServer.IsSelected = true;
        Models = new ModelsViewModel(host);
        host.ModelFileBytes = Models.FileBytes;
        host.ModelStreams = Models.Streams;
        Updates = new UpdatesViewModel(host);
        Usage = new UsageViewModel(host);
        Hardware = new HardwareViewModel(host, () => TextServer);
        Privacy = new PrivacyViewModel(host, PrivacyServers, RestartOnPort, page => SelectedTab = page);
        Gateway = new GatewayViewModel(host, GatewayNow, GatewayStartAsync);
        WireGateway();
        Apps = new ConnectedAppsViewModel(host);
        // 0.49.0: Undo instead of a question for changes that can be taken back; both go to Activity.
        Services.UndoBar.Instance.Record = line => host.Activity.Record(line);
        Services.UndoBar.Instance.AskFirst = () => host.Settings.AskBeforeReversible;
        // A required MCP token that's missing (settings.json edited by hand) is made now; until then control is refused.
        if (host.Settings.EnsureMcpToken()) host.Save();
        Services.Backdrop.SetTheme(host.Settings.Theme);
        host.NicknamesChanged += () => { OnPropertyChanged(nameof(SelectedTitle)); OnPropertyChanged(nameof(ServerPageTitle)); };
        Settings = new SettingsViewModel(host);
        Settings.LoadEngines();
        // 0.37.0: once Gufo's help says which servers can run on the NPU, the switch shows on their Settings pages.
        ServerArgs.NpuHelpChanged += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            TextServer.NpuChanged();
            foreach (var x in _extraServers.Values) x.NpuChanged();
            OtherServers.EnginesChanged();
        });
        _ = LearnGpuSizeFromEnginesAsync();
        Settings.EnginesChanged += () =>
        {
            _ = LearnGpuSizeFromEnginesAsync();
            RefreshAddChoices();
            foreach (var vm in _extraServers.Values) vm.EnginesChanged();
            OtherServers.EnginesChanged();
        };

        Models.ModelsChanged += () => { EnsureSetups(); TextServer.FillModelChoices(); RefreshAddChoices(); NotifySelectedStart(); UpdateRunLists(); };
        TextServer.AddPartRequested += (id, role) => Models.AddPartById(id, role);
        TextServer.CheckModelRequested += id => Models.CheckModel(id);
        Models.CatalogChanged += () => TextServer.CatalogChanged();
        Updates.GufoInstalled += previous => _ = CheckSpeedAfterUpdateAsync(previous);
        _ = CheckDriverChangeAsync().ContinueWith(t => App.LogError("Checking for a driver change failed", t.Exception!), TaskContinuationOptions.OnlyOnFaulted);
        Updates.GufoChanged += async () => { await Models.RefreshAsync(); TextServer.ReloadFromProfile(); TextServer.FillModelChoices(); };
        Settings.Saved += async () => { await Updates.LoadInstalledAsync(); await Models.RefreshAsync(); TextServer.ReloadFromProfile(); TextServer.FillModelChoices(); };

        Settings.McpChanged += StartMcp;
        Settings.McpChanged += Gateway.McpSettingsChanged;   // 0.62.0: MCP on/off and control decide what other devices get
        Settings.GetModels = Models.GetMoved;
        Settings.MoveHere = () => new Core.Settings.MoveContext(CheckServers(), _host.Settings.McpPort,
            CheckFiles().Where(f => File.Exists(f.Path)).Select(f => { try { return (f.App, File.ReadAllText(f.Path)); } catch (IOException) { return (f.App, ""); } catch (UnauthorizedAccessException) { return (f.App, ""); } }).ToList());
        Models.FreeUpSpace = FreeUpSpaceCommand;
        Models.FindDuplicates = FindDuplicateModelsCommand;
        Models.AddOwnServerFor = AddOwnServer;
        // A server card's note (newer model files, Gufo's own build): the Models page shows it, and offers Update.
        host.ModelNoticeActed += n => { SelectedTab = Pages.Models; Models.ActOn(n); };
        // Entries can come from the poll's threads; the Help page updates while it shows.
        host.Activity.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { if (SelectedTab == Pages.Help) RefreshActivity(); });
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
        Gateway.Apply();
        await Updates.LoadInstalledAsync();
        await Models.RefreshAsync();
        if (_host.RedesignBackup is { } backup)
            _host.Activity.Record(backup.Length > 0
                ? $"New Server and Profiles layout: started fresh from the installed models; the old settings are kept in {backup}"
                : "New Server and Profiles layout: one setup per installed model");
        EnsureSetups();
        await RunStartupProfileAsync();
        _ = Updates.CheckOptionsAsync(notify: false);
        _ = AppCheckLoopAsync();
    }

    partial void OnSelectedTabChanged(int value)
    {
        if (value == Pages.Models && !Models.Jobs.IsBusy) _ = Models.RefreshAsync();
        if (value == Pages.Connect) { Apps.Refresh(); RefreshSetupSources(); Main.RefreshInstalledApps(); _ = RunAppCheckAsync(notify: false); }
        if (value == Pages.Usage) Usage.Refresh();
        Hardware.Shown(value == Pages.Hardware);
        Privacy.Shown(value == Pages.Privacy);
        Gateway.Shown(value == Pages.Gateway);
        if (value == Pages.Help) { Settings.RefreshEnvironment(); RefreshActivity(); }
    }

    /// <summary>The Help page's activity timeline (the latest 200 entries, newest first).</summary>
    [ObservableProperty] private string _activityText = "";

    private void RefreshActivity()
    {
        var lines = _host.Activity.Recent(200).Select(e => e.Line).ToList();
        ActivityText = lines.Count == 0 ? "Nothing yet." : string.Join("\n", lines);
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
        if (!Clock.Due(_lastCheckLook, now, TimeSpan.FromMinutes(10))) return;
        _lastCheckLook = now;
        var checks = _host.Checks;
        if (checks.LastFullCheck is null) { checks.LastFullCheck = now; checks.Save(); return; }
        if (!checks.FullCheckDue(now, FullCheckEvery) || now - _startedAt < TimeSpan.FromMinutes(10)) return;
        if (Models.Jobs.IsBusy || procs.Any(p => p.IsGufo && Core.Models.DownloadMonitor.ParseInstallTarget(p.CommandLine) is not null)) return;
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
            _lastProcs = procs;
            var st = await _host.Servers.GetStatusAsync(TextServer.Profile, procs);
            TextServer.ApplyStatus(st);
            if (SelectedTab == Pages.Server) TextServer.RefreshLog();
            if (SelectedTab == Pages.Server && SelectedServer != TextServer)
            {
                SelectedServer.RefreshLog();
                // 0.36.0: the picked text server's state, so its Test chat works (another engine's, or a second Gufo one)
                if (SelectedServer.IsText) SelectedServer.ApplyStatus(await _host.Servers.GetStatusAsync(SelectedServer.Profile, procs));
            }
            // GPU memory per process is a slower query: every 10 seconds, and only while the Server page shows.
            Dictionary<int, long>? gpu = null;
            Dictionary<int, double>? gpuUse = null;
            long? adapterUsed = null;
            if (SelectedTab == Pages.Server && Clock.Due(_lastGpuLook, DateTime.Now, TimeSpan.FromSeconds(10)))
            {
                _lastGpuLook = DateTime.Now;
                (adapterUsed, gpu, gpuUse) = await Task.Run(() => (GpuMemory.AdapterUsed(), GpuMemory.ByProcess(), GpuUse.ByProcess()));
            }
            await TrackStartersAndUsersAsync(procs);
            OtherServers.Update(procs, gpu);
            NotifySelectedStart();
            if (gpu is not null) ApplyMemory(adapterUsed, gpu);
            UpdateRunLists();
            await UpdateMainAsync(procs);
            if (gpu is not null && gpuUse is not null) await ApplyOtherGpuUsersAsync(gpuUse, gpu);
            OtherServers.StopIdle(procs, DateTime.Now);
            var now = DateTime.Now;
            if (SelectedTab == Pages.Server)
            {
                await OtherServers.CheckHealthAsync(now);
                OtherServers.UpdateActivity(now);
                TextServer.UpdateActivity(now);
                SelectedServer.RefreshCompareTargets();
            }
            TextServer.ExpireUndo(now);
            UpdateKeepAwake(now);
            if (SelectedTab == Pages.Server || _host.Settings.Profiles.Count > 0 && Clock.Due(_chipsAt, now, TimeSpan.FromSeconds(10))) { _chipsAt = now; RefreshProfileChips(); }
            await CheckProfileRulesAsync(now);
            MarkSelection();
            WriteServerDirectory();
            TextServer.UsedByText = _host.Users.Text(TextServer.Profile.Port, now);
            UpdateStatusLine();
            await Models.PollDownloadsAsync(procs);
            MaybeRunMonthlyCheck(procs);
            var pace = PollPace.Next(WindowShown, Models.Jobs.IsBusy || _anyConnected || TextServer.State == ServerState.Starting ||
                procs.Any(p => p.IsGufo && Core.Models.DownloadMonitor.ParseInstallTarget(p.CommandLine) is not null));
            if (_timer.Interval != pace) _timer.Interval = pace;   // setting it restarts the wait
            await MaybeRunScheduledUpdateAsync(DateTime.Now);
            StatusUpdated?.Invoke();
        }
        catch (Exception e)
        {
            // A failed poll is retried on the next tick. 0.34.1: it's written to errors.log too, once per kind of error
            // (the poll runs every 2 seconds), so a step that keeps failing leaves a trace.
            if (_pollErrorsLogged.Add(e.GetType().FullName + ":" + e.TargetSite?.Name)) App.LogError("A status update failed (later ones of this kind aren't logged)", e);
        }
        finally { _polling = false; if (SelectedTab == Pages.Server) RefreshStatusLine(); }
    }

    private readonly HashSet<string> _pollErrorsLogged = new();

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
            .Concat(procs.Select(p => p.Serve?.Port).OfType<int>())
            .Distinct();
        var uses = new Dictionary<int, ServerUse>();
        foreach (var port in ports)
            _host.Users.Record(port, uses[port] = ServerUsers.Find(tcp, port, GufoManagerPids(now)), _host.ProgramName, now);
        _host.Apps.Record(uses, _host.ProgramName, now);
        _anyConnected = uses.Values.Any(u => u.Any);
        if (SelectedTab == Pages.Connect) Apps.Refresh();
        await CountUsageAsync(uses, now);
    }

    private HashSet<int> _managerPids = new() { Environment.ProcessId };
    private DateTime _managerPidsAt;

    /// <summary>
    /// This Gufo Manager and any other running one (looked up every 15 seconds): another copy, such as a test copy beside
    /// the installed one, checks the same servers, and its checks aren't a program using them.
    /// </summary>
    private HashSet<int> GufoManagerPids(DateTime now)
    {
        if (!Clock.Due(_managerPidsAt, now, TimeSpan.FromSeconds(15))) return _managerPids;
        _managerPidsAt = now;
        var pids = new HashSet<int> { Environment.ProcessId };
        try
        {
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("GufoManager")) using (p) pids.Add(p.Id);
        }
        catch (InvalidOperationException) { }
        return _managerPids = pids;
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
                _host.UsageBook.Add(now, UsageServerName(p, _host.Settings), r);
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
    private static string UsageServerName(ServerProfile p, Core.Settings.AppSettings s) =>
        $"{(p.Kind == ServerKind.Llm ? "Text" : p.Kind.DisplayName())}: {Core.Settings.ModelNicknames.For(s, p.Model) ?? (p.Model.Contains('\\') || p.Model.Contains('/') ? Path.GetFileNameWithoutExtension(p.Model) : p.Model)}";

    public void StopPolling() => _timer.Stop();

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
                Core.Settings.SettingsTransfer.ExportGufoOnly(s),
                Disk("Gufo", s.GufoDir) + "\r\n" + Disk("Models", s.ModelsDir),
                diagnose,
                Tail(TextServer.LogFile, 60),
                Tail(App.ErrorLogPath, 30),
                _host.Activity.Recent(40).Select(e => e.Line)
                    // 0.36.0: other engines' starts and failures aren't Gufo's, so they stay out of reports for Gufo.
                    .Where(l => !s.Servers.Where(p => p.IsOtherEngine).Any(p => l.Contains(p.Name, StringComparison.Ordinal))
                                && !s.Engines.Any(e => l.Contains(e.Name, StringComparison.Ordinal)))
                    .ToList());
            var text = Core.Util.Diagnostics.Build(input,
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName);
            Shell.Copy(text);
            DiagnosticsText = $"Copied ({text.Split('\n').Length} lines). Your user name and anything that looks like a token are replaced; read it before posting it anywhere.";
        }
        catch (Exception e) { DiagnosticsText = "Couldn't collect diagnostics: " + Core.Util.ErrorHints.Explain(e); }
    }
}
