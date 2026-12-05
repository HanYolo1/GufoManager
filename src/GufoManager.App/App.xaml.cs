using System.ComponentModel;
using System.Windows;
using GufoManager.App.Services;
using GufoManager.App.ViewModels;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App;

public partial class App : Application
{
    private const string MutexName = @"Local\GufoManager.SingleInstance";
    private const string ShowEventName = @"Local\GufoManager.Show";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private AppHost? _host;
    private MainViewModel? _vm;
    private MainWindow? _window;
    private TrayIcon? _tray;
    private bool _quitting;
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

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
#pragma warning disable WPF0001 // ThemeMode is marked experimental
        // For checking the look: GUFOMANAGER_THEME=Light or Dark overrides following Windows.
        if (Environment.GetEnvironmentVariable("GUFOMANAGER_THEME") is "Light" or "Dark")
            ThemeMode = new ThemeMode(Environment.GetEnvironmentVariable("GUFOMANAGER_THEME")!);
#pragma warning restore WPF0001
        AddTouchTargets();
        bool background = e.Args.Contains(Autostart.BackgroundFlag, StringComparer.OrdinalIgnoreCase);

        // One Gufo Manager at a time: a second start just brings the first one's window up.
        _mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch (WaitHandleCannotBeOpenedException) { }
            Shutdown();
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, -1, false);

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

        _host = new AppHost();
        _vm = new MainViewModel(_host);
        var notWritable = WriteCheck.Describe(new[]
        {
            ("Settings folder", Path.GetDirectoryName(_host.Store.FilePath)!),
            ("Server log folder", _host.Settings.LogDir),
            ("Gufo Manager's own log folder", Path.GetDirectoryName(ErrorLogPath)!),
        });
        _tray = new TrayIcon();
        _tray.OpenRequested += ShowWindow;
        _tray.IconFailed += e => WriteErrorLog("Couldn't draw the tray icon's status dot (showing the plain owl):\r\n" + e);
        _tray.ToggleServerRequested += async () => await _vm.TextServer.ToggleAsync();
        _tray.CheckUpdatesRequested += async () => { ShowWindow(); _vm.SelectedTab = 2; await _vm.Updates.CheckForUpdatesAsync(quiet: false); };
        _tray.QuitRequested += async () => await QuitAsync();
        _host.Notify += (title, text) => _tray.ShowNotification(title, text);
        _vm.StatusUpdated += () => _tray.SetStatus($"Gufo Manager: {_vm.TextServer.StateLabel}", _vm.TextServer.IsRunning, _vm.TextServer.StateTone);

        if (!background) ShowWindow();
        if (notWritable is not null)
            Shell.Error("Gufo Manager can't save to these folders, so settings or logs may be lost:\n\n" + notWritable);
        await _vm.StartAsync();
        await StartAutomaticServersAsync();
        if (_host.Settings.CheckForUpdatesOnStart) await _vm.Updates.CheckForUpdatesAsync(quiet: true);
    }

    public static string ErrorLogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GufoManager", "errors.log");

    private static string WriteErrorLog(Exception e) => WriteErrorLog(e.ToString());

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
            if (err is not null) _host.RaiseNotify("Couldn't start a Gufo server", $"{p.Name}: {err}");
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
                _tray!.ShowNotification("Gufo Manager is still running", "It's in the notification area. Servers keep running; right-click the owl to quit.");
            }
            return;
        }
        e.Cancel = true;
        await QuitAsync();
    }

    private async Task QuitAsync()
    {
        if (_quitting) return;
        _quitting = true;
        _vm?.StopPolling();
        if (_host?.Settings.StopServersOnExit == true)
            foreach (var p in _host.Settings.Servers) await _host.Servers.StopAsync(p);
        _tray?.Dispose();
        _window?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _showEvent?.Dispose();
        _marker?.End();
        if (_mutex is not null) { try { _mutex.ReleaseMutex(); } catch (ApplicationException) { } _mutex.Dispose(); }
        base.OnExit(e);
    }
}