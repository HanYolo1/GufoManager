using GufoManager.Core.Servers;

namespace GufoManager.Core.Settings;

/// <summary>Everything Gufo Manager remembers between runs.</summary>
public sealed class AppSettings
{
    /// <summary>Where gufo.exe and its libraries live; updates replace this folder.</summary>
    public string GufoDir { get; set; } = @"C:\Gufo";

    /// <summary>GUFO_MODELS_DIR: models Gufo downloads and manages.</summary>
    public string ModelsDir { get; set; } = @"C:\llm\gufo";

    /// <summary>Hand-downloaded GGUF files offered in the model picker.</summary>
    public string GgufDir { get; set; } = @"C:\llm\gguf";

    /// <summary>HF_HOME: the shared Hugging Face cache.</summary>
    public string HfHome { get; set; } = @"C:\llm\hf-cache";

    /// <summary>One log file per server profile.</summary>
    public string LogDir { get; set; } = @"C:\llm\logs";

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
