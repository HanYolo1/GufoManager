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
    public ModelCheckHistory Checks { get; } = new();

    /// <summary>Raised on the UI thread for things worth a tray notification.</summary>
    public event Action<string, string>? Notify;

    public AppHost()
    {
        Store = new SettingsStore();
        Settings = Store.Load();
        Cli = new GufoCli(() => Settings);
        Servers = new ServerManager(() => Settings, Cli);
        Updates = new UpdateService(() => Settings, Cli, Servers);
    }

    /// <summary>True while an update or rollback is stopping and restarting servers itself.</summary>
    public bool PauseAutoRestart { get; set; }

    public void Save() => Store.Save(Settings);

    public void RaiseNotify(string title, string text) => Notify?.Invoke(title, text);

    public static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "GufoManager.exe");
}
