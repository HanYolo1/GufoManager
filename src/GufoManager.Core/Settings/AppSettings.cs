using GufoManager.Core.Servers;

namespace GufoManager.Core.Settings;

/// <summary>Everything Gufo Manager remembers between runs.</summary>
public sealed class AppSettings
{
    // The folders are filled in by SettingsStore.CreateDefaults from what's on this PC (where gufo.exe is,
    // GUFO_MODELS_DIR / HF_HOME or Gufo's own defaults, %LOCALAPPDATA%\GufoManager). A settings.json
    // that already has them keeps them.

    /// <summary>Where gufo.exe and its libraries live; updates replace this folder.</summary>
    public string GufoDir { get; set; } = "";

    /// <summary>GUFO_MODELS_DIR: models Gufo downloads and manages.</summary>
    public string ModelsDir { get; set; } = "";

    /// <summary>Hand-downloaded GGUF files offered in the model picker.</summary>
    public string GgufDir { get; set; } = "";

    /// <summary>HF_HOME: the shared Hugging Face cache.</summary>
    public string HfHome { get; set; } = "";

    /// <summary>One log file per server profile.</summary>
    public string LogDir { get; set; } = "";

    /// <summary>
    /// Prompt cache on disk, for servers that don't set their own folder. Null (settings from before
    /// this option): "cache" beside the models folder, as before.
    /// </summary>
    public string? CacheDir { get; set; }

    /// <summary>What `gufo diagnose` said this PC lacks (null: supported, or not checked yet).</summary>
    public string? HardwareProblem { get; set; }

    /// <summary>Which gufo.exe the hardware check ran with (path and file time), so a new Gufo checks again.</summary>
    public string? HardwareCheckedFor { get; set; }

    public List<ServerProfile> Servers { get; set; } = new();

    public bool StartWithWindows { get; set; }
    /// <summary>The main window's last position and size (null: centred, sized to the screen).</summary>
    public GufoManager.Core.Util.WindowBounds? Window { get; set; }

    public bool CloseToTray { get; set; } = true;
    public bool StopServersOnExit { get; set; }

    public bool CheckForUpdatesOnStart { get; set; } = true;
    public bool IncludePrereleases { get; set; }

    /// <summary>How many previous Gufo versions to keep for rollback.</summary>
    public int KeepBackups { get; set; } = 2;

    /// <summary>GitHub repository the Gufo releases come from (owner/name).</summary>
    public string ReleaseRepo { get; set; } = "gufo-org/gufo";

    public string GufoExe => Path.Combine(GufoDir, "gufo.exe");

    /// <summary>Previous versions are kept next to the Gufo folder, e.g. C:\Gufo.backups.</summary>
    public string BackupRoot => GufoDir.TrimEnd('\\', '/') + ".backups";

    public string LogFileFor(ServerProfile p) => Path.Combine(LogDir, p.Id + ".log");

    public ServerProfile? FindServer(string id) => Servers.FirstOrDefault(s => s.Id == id);
}
