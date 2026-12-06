using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using GufoManager.Core.Updates;

namespace GufoManager.App.Services;

/// <summary>The app's shared services and settings.</summary>
public sealed class AppHost
{
    public SettingsStore Store { get; }
    public AppSettings Settings { get; private set; }
    public GufoCli Cli { get; }
    public ServerManager Servers { get; }
    public UpdateService Updates { get; }
    /// <summary>The last `gufo model verify` result per model.</summary>
    /// (In the app's data folder, so a test copy with GUFOMANAGER_TEST_ROOT keeps its own.)
    public ModelCheckHistory Checks { get; }
    /// <summary>"Started by" for servers started elsewhere (servers-seen.json).</summary>
    public ServerOrigins Origins { get; }
    /// <summary>"Used by": programs connected to each server's port, and who used it last.</summary>
    public ServerUsers Users { get; } = new();
    /// <summary>Programs connected to each server now and earlier today, for the Connect apps page.</summary>
    public AppConnections Apps { get; } = new();
    /// <summary>Hears about each new gufo.exe within a second, so its starter is read before it exits.</summary>
    public GufoStartWatcher StartWatcher { get; } = new();
    /// <summary>Credits finished requests to the programs connected at the time.</summary>
    public UsageTracker Usage { get; } = new();
    /// <summary>Requests and tokens per program and day (usage.json).</summary>
    public UsageBook UsageBook { get; }
    /// <summary>Speed measurements (speed-history.jsonl in the app's data folder).</summary>
    public SpeedTest Speed { get; }

    /// <summary>
    /// Asked before a server is started by hand (Start, Undo); false cancels. Set by the main view model to
    /// warn when the start would take GPU memory past the warning. Automatic starts and crash restarts don't ask.
    /// </summary>
    public Func<ServerProfile, bool>? ConfirmStart { get; set; }
    public bool OkToStart(ServerProfile p) => ConfirmStart?.Invoke(p) ?? true;

    /// <summary>Raised on the UI thread for things worth a tray notification.</summary>
    public event Action<string, string>? Notify;

    public AppHost()
    {
        Store = new SettingsStore();
        Settings = Store.Load();
        Cli = new GufoCli(() => Settings);
        Servers = new ServerManager(() => Settings, Cli);
        Updates = new UpdateService(() => Settings, Cli, Servers);
        Origins = new ServerOrigins(Path.Combine(Store.Machine.AppData, "servers-seen.json"));
        Checks = new ModelCheckHistory(Path.Combine(Store.Machine.AppData, "checks.json"));
        UsageBook = new UsageBook(Path.Combine(Store.Machine.AppData, "usage.json"));
        Speed = new SpeedTest(Path.Combine(Store.Machine.AppData, "speed-history.jsonl"));
        StartWatcher.Started += (p, parent, grand) => Origins.Seen(p, parent, grand, DateTime.Now);
        StartWatcher.Start();
    }

    private readonly Dictionary<int, string> _names = new();

    /// <summary>A program's friendly name ("Visual Studio Code"), else its file name without .exe.</summary>
    public string ProgramName(int pid)
    {
        if (_names.TryGetValue(pid, out var n)) return n;
        n = $"process {pid}";
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            n = p.ProcessName;
            try
            {
                var d = p.MainModule?.FileVersionInfo.FileDescription?.Trim();
                if (!string.IsNullOrEmpty(d) && d.Length <= 40) n = d;
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        if (_names.Count > 500) _names.Clear();
        return _names[pid] = n;
    }

    /// <summary>True while an update or rollback is stopping and restarting servers itself.</summary>
    public bool PauseAutoRestart { get; set; }

    public void Save() => Store.Save(Settings);

    /// <summary>A notification, if Settings allow it; <paramref name="problem"/> ones (a server stopping by itself...) show unless those are turned off too.</summary>
    public void RaiseNotify(string title, string text, bool problem = false)
    {
        if (NotifyPolicy.Shows(Settings, problem)) Notify?.Invoke(title, text);
    }

    public static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "GufoManager.exe");
}
