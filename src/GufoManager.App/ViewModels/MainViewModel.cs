using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;

namespace GufoManager.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly DispatcherTimer _timer;
    private bool _polling;

    public ServerViewModel TextServer { get; private set; }
    public ModelsViewModel Models { get; }
    public UpdatesViewModel Updates { get; }
    public SettingsViewModel Settings { get; }
    public OtherServersViewModel OtherServers { get; }
    private DateTime _lastGpuLook;

    [ObservableProperty] private int _selectedTab;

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

    /// <summary>The result of the last hardware check, for the Settings page.</summary>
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

    /// <summary>Raised after every status poll (for the tray icon).</summary>
    public event Action? StatusUpdated;

    public MainViewModel(AppHost host)
    {
        _host = host;
        TextServer = new ServerViewModel(host, host.Settings.Servers[0]);
        OtherServers = new OtherServersViewModel(host, () => TextServer.Profile);
        TextServer.OtherPorts = () => OtherServers.Ports;
        Models = new ModelsViewModel(host);
        Updates = new UpdatesViewModel(host);
        Settings = new SettingsViewModel(host);

        Models.ModelsChanged += () => TextServer.FillModelChoices();
        TextServer.AddPartRequested += (id, role) => Models.AddPartById(id, role);
        TextServer.CheckModelRequested += id => Models.CheckModel(id);
        Models.CatalogChanged += () => TextServer.CatalogChanged();
        Updates.GufoChanged += async () => { await Models.RefreshAsync(); TextServer.ReloadFromProfile(); TextServer.FillModelChoices(); };
        Settings.Saved += async () => { await Updates.LoadInstalledAsync(); await Models.RefreshAsync(); TextServer.ReloadFromProfile(); TextServer.FillModelChoices(); };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += async (_, _) => await PollAsync();
    }

    public async Task StartAsync()
    {
        TextServer.FillModelChoices();
        await PollAsync();
        _timer.Start();
        await Updates.LoadInstalledAsync();
        await Models.RefreshAsync();
    }

    partial void OnSelectedTabChanged(int value)
    {
        // Tabs: 0 Server, 1 Models, 2 Updates, 3 Connect apps, 4 Settings.
        if (value == 1 && !Models.Jobs.IsBusy) _ = Models.RefreshAsync();
        if (value == 4) Settings.RefreshEnvironment();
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
            if (SelectedTab == 0) TextServer.RefreshLog();
            // GPU memory per process is a slower query: every 10 seconds, and only while the Server page shows.
            Dictionary<int, long>? gpu = null;
            if (SelectedTab == 0 && DateTime.Now - _lastGpuLook > TimeSpan.FromSeconds(10))
            {
                _lastGpuLook = DateTime.Now;
                gpu = await Task.Run(Core.Util.GpuMemory.ByProcess);
            }
            await TrackStartersAndUsersAsync(procs);
            OtherServers.Update(procs, gpu);
            OtherServers.StopIdle(procs, DateTime.Now);
            TextServer.UsedByText = _host.Users.Text(TextServer.Profile.Port, DateTime.Now);
            await Models.PollDownloadsAsync(procs);
            MaybeRunMonthlyCheck(procs);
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
        foreach (var port in ports)
            _host.Users.Record(port, ServerUsers.Find(tcp, port, Environment.ProcessId), _host.ProgramName, now);
    }

    public void StopPolling() => _timer.Stop();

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
