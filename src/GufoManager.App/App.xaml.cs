using System.ComponentModel;
using System.Windows;
using GufoManager.App.Services;
using GufoManager.App.ViewModels;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.App;

public partial class App : Application
{
    // A test copy (GUFOMANAGER_TEST_ROOT) is its own instance, so it runs next to the real Gufo Manager.
    private static readonly string InstanceTag = SettingsStore.TestRoot is { } testRoot
        ? ".Test" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(testRoot.ToUpperInvariant())))[..12]
        : "";
    private static readonly string MutexName = @"Local\GufoManager.SingleInstance" + InstanceTag;
    private static readonly string ShowEventName = @"Local\GufoManager.Show" + InstanceTag;
    private static readonly string QuitEventName = @"Local\GufoManager.Quit" + InstanceTag;
    public const string QuitFlag = "--quit";
    /// <summary>"--restore-backup &lt;folder&gt;": wait for the running Gufo Manager to close, put the backup back, then start.</summary>
    public const string RestoreFlag = "--restore-backup";
    public const string UninstallFlag = "--uninstall";
    /// <summary>With --uninstall: don't ask (a silent uninstall), keep the data.</summary>
    public const string KeepDataFlag = "--keep-data";

    /// <summary>
    /// Run by the uninstaller before it removes the program files: stops starting with Windows (if it points at this
    /// copy), then asks whether to remove Gufo Manager's own data; the answer defaults to keeping it.
    /// </summary>
    private static void Uninstall(bool keepData)
    {
        try
        {
            if (Autostart.PointsTo(AppHost.ExePath)) Autostart.Set(false, AppHost.ExePath);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
        if (keepData) return;
        var store = new SettingsStore();
        var settings = store.Load();
        var folders = OwnData.Folders(store, settings);
        var keep = OwnData.Protected(settings);
        var (files, bytes) = OwnData.Measure(folders, keep);
        if (files == 0) return;
        var dlg = new UninstallWindow(folders, bytes);
        if (dlg.ShowDialog() != true || !dlg.RemoveData) return;
        var failed = OwnData.Remove(folders, keep);
        if (failed.Count > 0)
            Shell.Info("Some of Gufo Manager's files couldn't be removed (they may be in use):\n\n" + string.Join("\n", failed.Take(10)));
    }

    /// <summary>
    /// Runs the stdio MCP server until the agent tool closes stdin: messages go to the running Gufo Manager's endpoint, or are
    /// answered from servers.json when it isn't running. Reads settings.json without changing it. Returns the exit code.
    /// </summary>
    private static int RunMcpBridge()
    {
        try
        {
            var store = new SettingsStore();
            var servers = store.ServersJsonPath;
            var key = Environment.GetEnvironmentVariable(GufoManager.Core.Mcp.McpBridge.KeyVariable) is { Length: > 0 } k ? k.Trim() : null;
            var fallback = new GufoManager.Core.Mcp.McpServer(key is null ? new GufoManager.Core.Mcp.DirectoryFileTools(servers) : new GufoManager.Core.Mcp.NoGatewayTools(),
                MainViewModel.AppVersion.Replace("Gufo Manager ", ""), MainViewModel.McpInstructions);
            using var http = new System.Net.Http.HttpClient(new System.Net.Http.SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(3), UseProxy = false })
                { Timeout = TimeSpan.FromMinutes(5) };
            var utf8 = new System.Text.UTF8Encoding(false);
            using var input = new StreamReader(Console.OpenStandardInput(), utf8);
            using var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { NewLine = "\n" };
            var bridge = key is null
                ? new GufoManager.Core.Mcp.McpBridge(GufoManager.Core.Mcp.McpBridge.EndpointFrom(store.FilePath), fallback, http, GufoManager.Core.Mcp.McpBridge.TokenFrom(store.FilePath))
                : new GufoManager.Core.Mcp.McpBridge(GufoManager.Core.Mcp.McpBridge.GatewayFrom(store.FilePath), fallback, http, key);
            Task.Run(() => bridge.RunAsync(input, output)).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception ex)
        {
            try { using var err = new StreamWriter(Console.OpenStandardError()); err.WriteLine("Gufo Manager MCP: " + ex.Message); } catch (IOException) { }
            return 1;
        }
    }

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private EventWaitHandle? _quitEvent;
    private AppHost? _host;
    private MainViewModel? _vm;
    private MainWindow? _window;
    private TrayIcon? _tray;
    /// <summary>The page the last notification is about (opened when it's clicked).</summary>
    private int? _notifyPage;
    private bool _quitting;
    private bool _quitAsking;
    private bool _toldAboutTray;
    private RunMarker? _marker;

    /// <summary>
    /// Touch targets at least 40 px tall (the Z13 is also a tablet), built on whatever style the
    /// theme gives each control (check boxes keep the theme's 32 px: a taller one puts the box above its label,
    /// and the label is part of the target anyway). Done here because the Fluent styles aren't there yet when App.xaml loads.
    /// </summary>
    private void AddTouchTargets()
    {
        foreach (var type in new[] { typeof(System.Windows.Controls.Button), typeof(System.Windows.Controls.ComboBox),
                                     typeof(System.Windows.Controls.TextBox) })
        {
            var style = new Style(type, TryFindResource(type) as Style);
            style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 40.0));
            style.Setters.Add(new Setter(System.Windows.Controls.Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            Resources[type] = style;
        }
    }

    /// <summary>
    /// Scrolling with a finger: WPF scroll areas ignore touch drags unless PanningMode is set. Every scroll area gets it
    /// (pages, lists, the Models table, multi-line output), except one-line text boxes: their own scroll area would
    /// take a vertical drag that starts on them and not pass it to the page. The window doesn't bounce at the ends.
    /// </summary>
    private void AddTouchScrolling()
    {
        var type = typeof(System.Windows.Controls.ScrollViewer);
        var style = new Style(type, TryFindResource(type) as Style);
        style.Setters.Add(new Setter(System.Windows.Controls.ScrollViewer.PanningModeProperty, System.Windows.Controls.PanningMode.VerticalFirst));
        var oneLineBox = new DataTrigger
        {
            Binding = new System.Windows.Data.Binding
            {
                RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent,
                Converter = new OneLineTextBox(),
            },
            Value = true,
        };
        oneLineBox.Setters.Add(new Setter(System.Windows.Controls.ScrollViewer.PanningModeProperty, System.Windows.Controls.PanningMode.None));
        style.Triggers.Add(oneLineBox);
        Resources[type] = style;
        EventManager.RegisterClassHandler(typeof(Window), UIElement.ManipulationBoundaryFeedbackEvent,
            new EventHandler<System.Windows.Input.ManipulationBoundaryFeedbackEventArgs>((_, a) => a.Handled = true));
    }

    private sealed class OneLineTextBox : System.Windows.Data.IValueConverter
    {
        public object Convert(object? value, Type t, object? p, System.Globalization.CultureInfo c) =>
            value is System.Windows.Controls.Primitives.TextBoxBase and not System.Windows.Controls.TextBox { AcceptsReturn: true };
        public object ConvertBack(object? value, Type t, object? p, System.Globalization.CultureInfo c) => System.Windows.Data.Binding.DoNothing;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // "GufoManager.exe --mcp": the MCP server on stdin/stdout for agent tools. No window, no single-instance check.
        if (e.Args.Contains(GufoManager.Core.Mcp.McpConnection.StdioFlag, StringComparer.OrdinalIgnoreCase)) { Shutdown(RunMcpBridge()); return; }
#pragma warning disable WPF0001 // ThemeMode is marked experimental
        // For checking the look: GUFOMANAGER_THEME=Light or Dark overrides following Windows.
        if (Environment.GetEnvironmentVariable("GUFOMANAGER_THEME") is "Light" or "Dark")
            ThemeMode = new ThemeMode(Environment.GetEnvironmentVariable("GUFOMANAGER_THEME")!);
#pragma warning restore WPF0001
        AddTouchTargets();
        AddTouchScrolling();
        Accessible.Watch(Resources);      // a Windows contrast theme: its colours instead of the app's own
        ThemeColors.Watch(Resources);     // light mode: light bars, darker secondary text
        Accessible.EscClosesDialogs();
        Accessible.NameExpanderToggles();
        bool background = e.Args.Contains(Autostart.BackgroundFlag, StringComparer.OrdinalIgnoreCase);

        // The uninstaller runs "GufoManager.exe --uninstall" (after --quit): ask whether to remove Gufo Manager's own data.
        if (e.Args.Contains(UninstallFlag, StringComparer.OrdinalIgnoreCase))
        {
            Uninstall(keepData: e.Args.Contains(KeepDataFlag, StringComparer.OrdinalIgnoreCase));
            Shutdown();
            return;
        }

        // One Gufo Manager at a time: a second start just brings the first one's window up.
        // "GufoManager.exe --quit" (used by the installer and scripts/reinstall.ps1) closes the running one and waits until
        // it has closed (up to 20 s), so its files can be replaced; servers keep running.
        bool quit = e.Args.Contains(QuitFlag, StringComparer.OrdinalIgnoreCase);
        int at = Array.FindIndex(e.Args, a => a.Equals(RestoreFlag, StringComparison.OrdinalIgnoreCase));
        string? restoreFrom = at >= 0 && at + 1 < e.Args.Length ? e.Args[at + 1] : null;
        _mutex = new Mutex(true, MutexName, out bool first);
        // A restore starts this copy just before the running one quits: wait for it to close (it may save on the way).
        if (!first && restoreFrom is not null && !quit)
            try { first = _mutex.WaitOne(TimeSpan.FromSeconds(30)); }
            catch (AbandonedMutexException) { first = true; }
        if (!first || quit)
        {
            var name = quit ? QuitEventName : ShowEventName;
            if (!first)
            {
                try { EventWaitHandle.OpenExisting(name).Set(); } catch (WaitHandleCannotBeOpenedException) { }
                if (quit)
                    try { if (_mutex.WaitOne(TimeSpan.FromSeconds(20))) _mutex.ReleaseMutex(); }
                    catch (AbandonedMutexException) { _mutex.ReleaseMutex(); }
            }
            Shutdown();
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, -1, false);
        _quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
        ThreadPool.RegisterWaitForSingleObject(_quitEvent, (_, _) => Dispatcher.BeginInvoke(async () => await QuitAsync(stopServers: false)), null, -1, true);

        // A note in errors.log when the app closes unexpectedly: a crash now, or a previous run
        // that never got to close normally (ended from Task Manager, power loss).
        AppDomain.CurrentDomain.UnhandledException += (_, a) =>
            WriteErrorLog($"Gufo Manager closed unexpectedly because of an error:\r\n{a.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, a) => { WriteErrorLog(a.Exception); a.SetObserved(); };
        _marker = new RunMarker(Path.Combine(Path.GetDirectoryName(ErrorLogPath)!, "running.marker"));
        if (_marker.Begin(DateTime.Now) is { } lastStart)
            WriteErrorLog($"The previous run (started {lastStart:yyyy-MM-dd HH:mm:ss}) didn't close normally: it was ended from Task Manager, crashed, or Windows stopped it (for example a power cut).");

        DispatcherUnhandledException += (_, a) =>
        {
            var log = WriteErrorLog(a.Exception);
            Shell.Error($"Something went wrong: {a.Exception.Message}\n\nDetails: {log}");
            a.Handled = true;
        };

        _host = new AppHost(restoreFrom);
        _vm = new MainViewModel(_host);
        // Sections the user opened or closed (Server settings, Connect apps, Settings) stay that way.
        Services.Remember.Get = key => _host.Settings.OpenSections.TryGetValue(key, out var open) ? open : null;
        Services.Remember.Set = (key, open) =>
        {
            if (_host.Settings.OpenSections.TryGetValue(key, out var was) && was == open) return;
            _host.Settings.OpenSections[key] = open;
            _host.Save();
        };
        var notWritable = WriteCheck.Describe(new[]
        {
            ("Settings folder", Path.GetDirectoryName(_host.Store.FilePath)!),
            ("Server log folder", _host.Settings.LogDir),
            ("Gufo Manager's own log folder", Path.GetDirectoryName(ErrorLogPath)!),
        });
        _tray = new TrayIcon();
        _tray.OpenRequested += ShowWindow;
        // 0.34.0: a click on a notification opens the page it's about (Windows shows one at a time, so the last one's page).
        _tray.NotificationClicked += () => { ShowWindow(); if (_notifyPage is int page) _vm.SelectedTab = page; };
        _tray.IconFailed += e => WriteErrorLog("Couldn't draw the tray icon's status dot (showing the plain owl):\r\n" + e);
        _tray.Servers = () => _vm.TrayServers(ShowWindow);
        _tray.Groups = () => _vm.TrayGroups();
        _tray.CheckUpdatesRequested += async () => { ShowWindow(); _vm.SelectedTab = Pages.Updates; await _vm.Updates.CheckForUpdatesAsync(quiet: false); };
        _tray.StopAllRequested += async () => { ShowWindow(); await _vm.StopAllCommand.ExecuteAsync(null); };
        _tray.QuitRequested += async () => await QuitAsync();
        _host.Notify += (title, text, page) => { _notifyPage = page; _tray.ShowNotification(title, text); };
        // The owl's dot follows the text server (as the header does); the tooltip counts all servers.
        _vm.StatusUpdated += () => _tray.SetStatus($"Gufo Manager: {_vm.ServersSummary}", _vm.Main.StateTone);

        if (!background) ShowWindow();
        if (notWritable is not null)
            Shell.Error("Gufo Manager can't save to these folders, so settings or logs may be lost:\n\n" + notWritable);
        if (_host.Store.ReadError is { } readError)
            Shell.Error($"Gufo Manager couldn't open its settings file, so it started with default settings and won't save any changes this time, " +
                        $"so the file is left as it is:\n\n{_host.Store.FilePath}\n{readError}\n\n" +
                        "Another program (a backup tool or antivirus) may be holding it. Close Gufo Manager and start it again; " +
                        "if it keeps happening, check that you can open the file, or restore a backup from Settings, Updates.");
        else if (_host.Store.CorruptCopy is { } corrupt)
            Shell.Error($"Gufo Manager couldn't read its settings file, so it started with default settings.\n\n" +
                        $"The unreadable file was kept as {corrupt}. Your folders and server settings are in it; " +
                        "fix it in a text editor and copy it back over settings.json (with Gufo Manager closed), or set things up again.");
        else if (_host.Store.CorruptCopy is null && _host.Store.CorruptCopyFailed)
            Shell.Error("Gufo Manager couldn't read its settings file and couldn't keep a copy of it either. It started with default settings; " +
                        $"the old file at {_host.Store.FilePath} is replaced the next time settings are saved.");
        if (_host.Restored is { } r)
            Shell.Info((Path.GetFileName(Path.GetDirectoryName(r.Restored.Folder)) == "known-good"
                           ? $"Put back the settings of the known-good setup from {r.Restored.Time:d MMM yyyy HH:mm}.\n\n"
                           : $"Restored the backup from {r.Restored.Label}.\n\n") +
                       $"The settings it replaced were saved as a backup too ({Path.GetFileName(r.Previous.Folder)}), so you can go back to them on the Settings page, under Updates.");
        else if (_host.RestoreError is { } why)
            Shell.Error($"Couldn't restore the backup ({why}). Gufo Manager started with the settings it had.");
        _vm.ShowSummary = (heading, sections) => new SummaryWindow(heading, sections) { Owner = _window }.ShowDialog();
        _vm.Settings.PickSections = PickSections;
        // Guide links follow the release the app was built from (local builds: main).
        if (typeof(App).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
                .OfType<System.Reflection.AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "ReleaseTag")?.Value is { Length: > 0 } tag)
            Core.Servers.StopReasons.GuideRef = tag;
        _vm.ShowSlow = (name, report, again, open) => new SlowWindow(name, report, again, open) { Owner = _window }.ShowDialog();
        _vm.Settings.ShowLoad = (imported, name, extra) =>
        {
            var w = new LoadSettingsWindow(_host.Settings, imported, name, _host.Servers.Catalog, extra) { Owner = _window };
            if (w.NothingToDo) return new LoadChoice(true, w.Imported, Array.Empty<Core.Settings.MoveModel>());
            return w.ShowDialog() == true ? new LoadChoice(false, w.Imported, w.ToDownload) : null;
        };
        _vm.ShowCleanup = items => { var w = new CleanupWindow(items) { Owner = _window }; return w.ShowDialog() == true ? w.Chosen : Array.Empty<Core.Util.CleanupItem>(); };
        await _vm.StartAsync();
        if (!background && !File.Exists(_host.Settings.GufoExe)) await SetUpGufoAsync();
        await CheckHardwareAsync();
        // Started with Windows: the servers wait (a delay, and mains power if asked) without holding up the rest.
        if (background) _ = StartAutomaticServersAtLoginAsync();
        else await StartAutomaticServersAsync();
        // The first start here: say what was found (Help, "Setup summary...", shows it again). Saving the
        // settings now means it's shown once.
        if (_host.Store.IsNew && !background)
        {
            _vm.ShowSummary("Welcome to Gufo Manager. Here's what it found", await _vm.SummaryAsync());
            if (File.Exists(_host.Settings.GufoExe)) _vm.PickFirstUse();
            _host.Save();
        }
        if (_host.Settings.CheckForUpdatesOnStart) await _vm.Updates.CheckForUpdatesAsync(quiet: true);
        // Gufo Manager's own updates: now, then every hour it asks whether today's check is still due (once a day).
        await _vm.Updates.CheckAppUpdateAsync();
        var appCheck = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        appCheck.Tick += async (_, _) => await _vm.Updates.CheckAppUpdateAsync();
        appCheck.Start();
    }

    /// <summary>No gufo.exe where Settings says: offer to install Gufo or to find an existing gufo.exe.</summary>
    private async Task SetUpGufoAsync()
    {
        var store = _host!.Store;
        string? chosen = null;
        bool install = false;
        // Gufo moved (or Settings point at an old folder) but there's one in the usual places: offer that one.
        if (GufoLocator.Find(store.Machine, store.PathVariable) is { } found &&
            Shell.Confirm($"There's no gufo.exe in {_host.Settings.GufoDir} any more, but there is one in {found}.\n\nUse the Gufo in {found}?"))
            chosen = found;
        else
        {
            var dlg = new FirstRunWindow(store.Machine, _host.Settings.GufoDir, store.PathVariable) { Owner = _window };
            if (dlg.ShowDialog() != true || dlg.GufoDir is null) return;
            chosen = dlg.GufoDir;
            install = dlg.Result == FirstRunWindow.Choice.Install;
        }

        _host.Settings.GufoDir = chosen;
        _host.Save();
        _vm!.Settings.Load();
        await _vm.Updates.LoadInstalledAsync();
        if (install)
        {
            _vm.SelectedTab = Pages.Updates;
            await _vm.Updates.CheckForUpdatesAsync(quiet: false);
            if (_vm.Updates.UpdateCommand.CanExecute(null)) await _vm.Updates.UpdateCommand.ExecuteAsync(null);
        }
        _vm.TextServer.FillModelChoices();
        await _vm.Models.RefreshAsync();
    }

    /// <summary>
    /// `gufo diagnose` once per Gufo version: on a PC Gufo doesn't support, say so once and keep
    /// servers from starting (the banner and Start say why) instead of letting them fail.
    /// </summary>
    private async Task CheckHardwareAsync()
    {
        var before = _host!.Settings.HardwareCheckedFor;
        var problem = await _vm!.CheckHardwareAsync(force: false);
        if (problem is not null && _host.Settings.HardwareCheckedFor != before) Shell.Error(problem);
    }

    /// <summary>errors.log (and running.marker beside it); a test copy (GUFOMANAGER_TEST_ROOT) keeps its own in its test folder.</summary>
    public static string ErrorLogPath => Path.Combine(
        SettingsStore.TestRoot is { } root ? Path.Combine(root, "Local") : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GufoManager", "errors.log");

    private static string WriteErrorLog(Exception e) => WriteErrorLog(e.ToString());
    /// <summary>For view models: records an error they recovered from in errors.log.</summary>
    internal static void LogError(string what, Exception e) => WriteErrorLog(what + ":\r\n" + e);

    private static string WriteErrorLog(string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ErrorLogPath)!);
            File.AppendAllText(ErrorLogPath, $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss}\r\n{text}\r\n\r\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return ErrorLogPath;
    }

    private async Task StartAutomaticServersAsync()
    {
        var procs = await Task.Run(GufoProcesses.List);
        foreach (var p in _host!.Settings.Servers.Where(p => p.StartAutomatically))
        {
            if (ServerManager.FindProcess(p, procs) is not null) continue;
            var err = await Task.Run(() => _host.Servers.Start(p));
            if (err is not null) _host.RaiseNotify("Couldn't start a Gufo server", $"{p.DisplayName}: {err}", problem: true, page: Pages.Server);
        }
    }

    /// <summary>The automatic servers after a start with Windows: after the delay, and on battery (if asked) once plugged in.</summary>
    private async Task StartAutomaticServersAtLoginAsync()
    {
        var s = _host!.Settings;
        if (!s.Servers.Any(p => p.StartAutomatically)) return;
        try
        {
            await Task.Delay(LoginStart.Delay(atLogin: true, s.LoginStartDelaySeconds));
            if (LoginStart.WaitForPower(true, s.LoginStartOnlyOnPower, LoginStart.OnMainsPower()))
            {
                _host.RaiseNotify("Servers wait for power", "The PC is on battery, so the servers that start automatically will start once it's plugged in.", page: Pages.Server);
                while (LoginStart.WaitForPower(true, _host.Settings.LoginStartOnlyOnPower, LoginStart.OnMainsPower()))
                    await Task.Delay(LoginStart.PowerCheckEvery);
            }
            await StartAutomaticServersAsync();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _host.RaiseNotify("Couldn't start a Gufo server", e.Message, problem: true, page: Pages.Server);
        }
    }

    private void ShowWindow()
    {
        if (_vm is null) return;
        if (_window is null)
        {
            _window = new MainWindow { DataContext = _vm };
            _window.Closing += OnWindowClosing;
            MainWindow = _window;
        }
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private async void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_quitting) return;
        if (_host!.Settings.CloseToTray)
        {
            e.Cancel = true;
            _window!.Hide();
            if (!_toldAboutTray)
            {
                _toldAboutTray = true;
                if (NotifyPolicy.Shows(_host!.Settings, problem: false)) _tray!.ShowNotification("Gufo Manager is still running", "It's in the notification area. Servers keep running; right-click the owl to quit.");
            }
            return;
        }
        e.Cancel = true;
        await QuitAsync();
    }

    /// <summary>
    /// Restores a backup: starts a new Gufo Manager that waits for this one to close and puts the backup back before it
    /// reads any settings, then closes this one. Servers keep running (the new copy finds them again).
    /// </summary>
    public async Task RestartToRestoreAsync(string backupFolder)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(AppHost.ExePath) { UseShellExecute = false };
        psi.ArgumentList.Add(RestoreFlag);
        psi.ArgumentList.Add(backupFolder);
        System.Diagnostics.Process.Start(psi)?.Dispose();
        await QuitAsync(stopServers: false);
    }

    /// <summary>
    /// 0.42.0: before saving settings to a file, which optional parts to include. The settings themselves always are.
    /// Null when cancelled.
    /// </summary>
    private IReadOnlyList<string>? PickSections(IReadOnlyList<(string Key, string Title, string Summary, bool Ticked)> sections)
    {
        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = "Your settings, servers and folders are always saved. Also include:", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        var boxes = new List<(string Key, System.Windows.Controls.CheckBox Box)>();
        foreach (var s in sections)
        {
            var box = new System.Windows.Controls.CheckBox { IsChecked = s.Ticked, Margin = new Thickness(0, 0, 0, 8) };
            var text = new System.Windows.Controls.TextBlock { TextWrapping = TextWrapping.Wrap };
            text.Inlines.Add(new System.Windows.Documents.Run(s.Title));
            text.Inlines.Add(new System.Windows.Documents.Run($"  ({s.Summary})") { Foreground = SystemColors.GrayTextBrush });
            box.Content = text;
            System.Windows.Automation.AutomationProperties.SetName(box, s.Title);
            boxes.Add((s.Key, box));
            panel.Children.Add(box);
        }
        var buttons = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var save = new System.Windows.Controls.Button { Content = "Save...", IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new System.Windows.Controls.Button { Content = "Cancel", IsCancel = true, MinWidth = 90 };
        buttons.Children.Add(save); buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        var w = new Window
        {
            Title = "Save settings to a file", Content = panel, Owner = _window, SizeToContent = SizeToContent.WidthAndHeight,
            MaxWidth = 560, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        save.Click += (_, _) => w.DialogResult = true;
        return w.ShowDialog() == true ? boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Key).ToList() : null;
    }

    private async Task QuitAsync(bool stopServers = true)
    {
        if (_quitting || _quitAsking) return;   // a second Quit (tray, window) while a question is open
        _quitAsking = true;
        bool stopThem;
        try
        {
            var asked = await AskBeforeQuitAsync(stopServers);
            if (asked is null) return;
            stopThem = asked.Value;
        }
        finally { _quitAsking = false; }
        _quitting = true;
        // A stuck gufo process mustn't keep Quit waiting for ever.
        if (_vm?.Models.Jobs.CancelCurrent() is { } ended)
        {
            try { await ended.WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (TimeoutException)
            {
                _host?.Activity.Record("Quit: the cancelled task didn't end within 10 s; quitting anyway (a stuck gufo download may keep running)", problem: true);
                App.LogError("Quit", new TimeoutException("The cancelled task didn't end within 10 s; quitting anyway."));
            }
        }
        _vm?.Settings.SaveNow();
        _vm?.StopPolling();
        _vm?.StopMcp();
        _vm?.Gateway.Stop();
        if (stopThem && _host is not null)
            foreach (var p in _host.Settings.Servers) await _host.Servers.StopAsync(p);
        _vm?.WriteServerDirectory(managerRunning: false);
        _tray?.Dispose();
        _window?.Close();
        Shutdown();
    }

    /// <summary>The questions before Quit; null = don't quit, else whether to stop the servers.</summary>
    private async Task<bool?> AskBeforeQuitAsync(bool stopServers)
    {
        // 0.45.0: apps waiting on the Gateway lose their answers when it closes; ask first (not when Windows or an update closes the app).
        if (stopServers && _vm?.Gateway.InFlight is > 0 and var n &&
            !Shell.ConfirmRisky($"{n} request(s) through the Gateway are still being answered. Quit anyway? Those apps lose their answers; " +
                                "apps using a server's own address keep working.", "Quit Gufo Manager"))
            return null;
        // 0.64.0: a running download or model task stops on Quit; say so first.
        if (stopServers && _vm?.Models.Jobs.Current is { } job &&
            !Shell.ConfirmRisky($"\"{job.Label}\" is still running. Quit anyway? It stops" +
                                (job.Args is ["model", "install" or "update", ..] ? "; downloading it again carries on from where it stopped." : "."),
                                "Quit Gufo Manager"))
            return null;
        // 0.64.0: with "Stop the servers when I quit" on, ask with the count, and offer to keep them running this time.
        // The count is what the stop below will actually stop: every saved server, the text server included.
        bool stopThem = stopServers && _host?.Settings.StopServersOnExit == true;
        int running = 0;
        if (stopThem && _host is not null)
        {
            var procs = await Task.Run(GufoManager.Core.Gufo.GufoProcesses.List);
            running = GufoManager.Core.Servers.ServerManager.WouldStop(_host.Settings.Servers, procs).Count;
        }
        if (running > 0)
        {
            var pick = Shell.AskChoice("Quit Gufo Manager", $"{running} server{(running == 1 ? " is" : "s are")} running.", new[]
            {
                ($"Quit and stop {(running == 1 ? "it" : $"all {running}")}", "Settings has \"Stop the servers when I quit\" on."),
                ("Quit, keep servers running", "Apps keep using them; the next Gufo Manager finds them again."),
            }, "Quit", "Don't quit");
            if (pick is null) return null;
            stopThem = pick == 0;
        }
        return stopThem;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            foreach (var t in _host.Tasks.Going) TaskRunner.Stop(t, "Gufo Manager closed");
            // Stopping takes a moment; an agent isn't left working with nobody to stop it.
            for (int i = 0; i < 30 && _host.Tasks.Going.Count > 0; i++) Thread.Sleep(100);
            _host.Work.Save(DateTime.Now, always: true);
        }
        _tray?.Dispose();
        _showEvent?.Dispose();
        _quitEvent?.Dispose();
        _host?.StartWatcher.Dispose();
        _host?.RecordSettingsChanges();
        _marker?.End();
        if (_mutex is not null) { try { _mutex.ReleaseMutex(); } catch (ApplicationException) { } _mutex.Dispose(); }
        base.OnExit(e);
    }
}