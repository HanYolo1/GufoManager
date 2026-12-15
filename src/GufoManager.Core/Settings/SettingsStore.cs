using System.Text.Json;
using System.Text.Json.Serialization;
using GufoManager.Core.Servers;

namespace GufoManager.Core.Settings;

/// <summary>Loads and saves <see cref="AppSettings"/> as JSON.</summary>
public sealed class SettingsStore
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>settings.json: in %LOCALAPPDATA%\GufoManager (0.55.0: it was in the roaming %APPDATA%, see <see cref="MoveFromRoaming"/>).</summary>
    public string FilePath { get; private set; }

    /// <summary>servers.json, for agent tools: it stays in %APPDATA%\GufoManager, where apps were told to read it.</summary>
    public string ServersJsonPath { get; }

    /// <summary>Where settings.json was before 0.55.0 (roaming AppData), when it still has to be moved; null otherwise.</summary>
    public string? RoamingFile { get; private set; }

    /// <summary>Set by <see cref="Load"/> when it moved settings.json out of roaming AppData: where it was.</summary>
    public string? MovedFrom { get; private set; }

    /// <summary>The old file keeps this name after the move, so a roaming profile doesn't carry it to another PC as settings.</summary>
    public const string MovedSuffix = ".moved-to-local";

    /// <summary>Where settings.json goes when it's moved out of roaming AppData.</summary>
    private string? _localTarget;

    /// <summary>The PowerShell launcher's settings, imported on first run.</summary>
    public string? LegacyLauncherConfig { get; init; }

    /// <summary>The PC the defaults are worked out for.</summary>
    public Machine Machine { get; init; }

    /// <summary>The PATH searched for gufo.exe.</summary>
    public string? PathVariable { get; init; }

    /// <summary>
    /// For trying a fresh install without touching the real settings: GUFOMANAGER_TEST_ROOT=folder puts
    /// settings.json in that folder, uses folder\Local as %LOCALAPPDATA% for the defaults, searches only
    /// this process's PATH for gufo.exe, and skips the PowerShell launcher import.
    /// </summary>
    public static string? TestRoot =>
        Environment.GetEnvironmentVariable("GUFOMANAGER_TEST_ROOT") is { Length: > 0 } r && Path.IsPathFullyQualified(r) ? r : null;

    public SettingsStore(string? filePath = null)
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (filePath is null && TestRoot is { } root)
        {
            FilePath = Path.Combine(root, "settings.json");
            ServersJsonPath = Path.Combine(root, Servers.ServerDirectory.FileName);
            Machine = Machine.Current() with { LocalAppData = Path.Combine(root, "Local") };
            PathVariable = Environment.GetEnvironmentVariable("PATH");
            return;
        }
        Machine = Machine.Current();
        PathVariable = Machine.CurrentPath();
        LegacyLauncherConfig = Path.Combine(roaming, "GufoLauncher", "config.json");
        ServersJsonPath = Path.Combine(roaming, "GufoManager", Servers.ServerDirectory.FileName);
        if (filePath is not null) { FilePath = filePath; return; }
        // Settings hold this PC's folders, ports and GPU: they belong in local AppData, which doesn't roam.
        FilePath = Path.Combine(Machine.AppData, "settings.json");
        var old = Path.Combine(roaming, "GufoManager", "settings.json");
        _localTarget = FilePath;
        if (!File.Exists(FilePath) && File.Exists(old)) { RoamingFile = old; FilePath = old; }   // read there until Load moves it
    }

    /// <summary>
    /// For a test: settings.json at <paramref name="localFile"/>, moved from <paramref name="roamingFile"/> when only that exists.
    /// </summary>
    public SettingsStore(string localFile, string roamingFile) : this(localFile)
    {
        _localTarget = localFile;
        if (!File.Exists(localFile) && File.Exists(roamingFile)) { RoamingFile = roamingFile; FilePath = roamingFile; }
    }

    /// <summary>
    /// 0.55.0: copies settings.json from roaming AppData to local AppData, then renames the old file (".moved-to-local"),
    /// so another PC with the same roaming profile doesn't take this PC's folders. If the copy fails, this run reads
    /// the old file and the move is tried again next time. Returns where it was moved from, or null.
    /// </summary>
    public void MoveToLocal()
    {
        if (RoamingFile is not null && _localTarget is not null) MovedFrom = MoveFromRoaming(_localTarget);
    }

    private string? MoveFromRoaming(string local)
    {
        if (RoamingFile is not { } old) return null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(local)!);
            File.Copy(old, local, overwrite: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        FilePath = local;
        RoamingFile = null;
        try { File.Move(old, old + MovedSuffix, overwrite: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // the copy is what counts
        return old;
    }

    /// <summary>
    /// Set by <see cref="Load"/> when settings.json couldn't be read: where the unreadable file was
    /// kept, so the app can tell the user (the next save would otherwise replace it without a trace).
    /// </summary>
    public string? CorruptCopy { get; private set; }

    /// <summary>settings.json couldn't be read and no copy could be made of it.</summary>
    public bool CorruptCopyFailed { get; private set; }

    /// <summary>
    /// Set by <see cref="Load"/> when settings.json is there but couldn't be opened (locked by another program, or no
    /// permission). The app then runs on defaults and <see cref="Save"/> doesn't write, so the file isn't replaced.
    /// </summary>
    public string? ReadError { get; private set; }

    /// <summary>Set by <see cref="Load"/> when there was no settings.json yet: Gufo Manager's first start here.</summary>
    public bool IsNew { get; private set; }

    public AppSettings Load()
    {
        MoveToLocal();
        AppSettings? s = null;
        IsNew = !File.Exists(FilePath);
        if (File.Exists(FilePath))
        {
            string? text = null;
            // A backup tool or antivirus may hold the file for a moment: try a few times before giving up.
            for (int attempt = 0; attempt < 3 && text is null; attempt++)
            {
                try { text = File.ReadAllText(FilePath); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    ReadError = Util.ErrorHints.Explain(e);
                    if (attempt < 2) Thread.Sleep(300);
                }
            }
            if (text is not null)
            {
                ReadError = null;
                try { s = JsonSerializer.Deserialize<AppSettings>(text, Json); }
                catch (JsonException) { s = null; }
                if (s is null) { CorruptCopy = KeepCorrupt(DateTime.Now); CorruptCopyFailed = CorruptCopy is null; }
            }
        }
        if (s is null)
        {
            s = CreateDefaults(Machine, PathVariable);
            if (LegacyLauncherConfig is not null) ImportLegacyLauncher(s, LegacyLauncherConfig);
        }
        else FillBlankFolders(s, Machine, PathVariable);
        if (s.Servers.Count == 0) s.Servers.Add(DefaultTextServer());
        return s;
    }

    /// <summary>Copies the unreadable settings.json to settings.corrupt-yyyyMMdd-HHmmss.json beside it.</summary>
    private string? KeepCorrupt(DateTime now)
    {
        try
        {
            var path = Path.Combine(Path.GetDirectoryName(FilePath)!, $"settings.corrupt-{now:yyyyMMdd-HHmmss}.json");
            File.Copy(FilePath, path, overwrite: true);
            return path;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>Writes settings.json and returns the JSON written.</summary>
    public string Save(AppSettings s)
    {
        var json = JsonSerializer.Serialize(s, Json);
        if (ReadError is not null) return json;   // the real file couldn't be read: don't replace it with defaults
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, FilePath, overwrite: true);
        return json;
    }

    /// <summary>
    /// Saves a copy of the settings as they are now, next to settings.json
    /// (settings.backup-yyyyMMdd-HHmmss.json), and returns its path.
    /// </summary>
    public string Backup(AppSettings current, DateTime now)
    {
        var dir = Path.GetDirectoryName(FilePath)!;
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"settings.backup-{now:yyyyMMdd-HHmmss}.json");
        Util.AtomicFile.WriteAllText(path, JsonSerializer.Serialize(current, Json));
        return path;
    }

    /// <summary>
    /// Puts the Settings page's options (folders, startup, updates) back to their defaults.
    /// Each server's Gufo options go back to Gufo's defaults; which model and port it serves,
    /// and the window's place, are kept.
    /// </summary>
    public static void ResetAppOptions(AppSettings s, Machine? machine = null, string? pathVariable = null)
    {
        var m = machine ?? Machine.Current();
        var d = CreateDefaults(m, pathVariable ?? (machine is null ? Machine.CurrentPath() : null));
        // A Gufo that isn't found in the usual places stays where it is (a reset shouldn't lose it).
        if (!m.FileExists(d.GufoExe) && m.FileExists(s.GufoExe)) d.GufoDir = s.GufoDir;
        s.GufoDir = d.GufoDir; s.ModelsDir = d.ModelsDir; s.GgufDir = d.GgufDir; s.HfHome = d.HfHome; s.LogDir = d.LogDir;
        s.CacheDir = d.CacheDir;
        s.StartWithWindows = d.StartWithWindows; s.CloseToTray = d.CloseToTray; s.StopServersOnExit = d.StopServersOnExit;
        s.LoginStartDelaySeconds = d.LoginStartDelaySeconds; s.LoginStartOnlyOnPower = d.LoginStartOnlyOnPower;
        s.CheckForUpdatesOnStart = d.CheckForUpdatesOnStart; s.IncludePrereleases = d.IncludePrereleases;
        s.KeepBackups = d.KeepBackups; s.ReleaseRepo = d.ReleaseRepo;
        s.GpuWarnPercent = d.GpuWarnPercent; s.KeepAwake = d.KeepAwake;
        s.ShowNotifications = d.ShowNotifications; s.HideProblemNotices = d.HideProblemNotices;
        foreach (var p in s.Servers) p.ResetGufoOptions();
    }

    /// <summary>
    /// Defaults for this PC: gufo.exe where it's found (else the folder Gufo Manager would install it to),
    /// models and the Hugging Face cache where Gufo itself keeps them (GUFO_MODELS_DIR / HF_HOME, else
    /// Gufo's defaults), and Gufo Manager's own folders under %LOCALAPPDATA%\GufoManager.
    /// </summary>
    public static AppSettings CreateDefaults(Machine? machine = null, string? pathVariable = null)
    {
        var s = new AppSettings();
        FillBlankFolders(s, machine, pathVariable);
        s.CacheDir = Path.Combine((machine ?? Machine.Current()).AppData, "cache");
        return s;
    }

    /// <summary>Fills in any folder setting that's empty (a new install, or a hand-edited settings.json).</summary>
    public static void FillBlankFolders(AppSettings s, Machine? machine = null, string? pathVariable = null)
    {
        var m = machine ?? Machine.Current();
        if (string.IsNullOrWhiteSpace(s.GufoDir))
            s.GufoDir = GufoLocator.Find(m, pathVariable ?? (machine is null ? Machine.CurrentPath() : null)) ?? m.DefaultGufoInstallDir;
        if (string.IsNullOrWhiteSpace(s.ModelsDir)) s.ModelsDir = m.GufoModelsDir;
        if (string.IsNullOrWhiteSpace(s.HfHome)) s.HfHome = m.HfHome;
        if (string.IsNullOrWhiteSpace(s.GgufDir)) s.GgufDir = Path.Combine(m.AppData, "gguf");
        if (string.IsNullOrWhiteSpace(s.LogDir)) s.LogDir = Path.Combine(m.AppData, "logs");
    }

    public static ServerProfile DefaultTextServer() => new()
    {
        Id = "text",
        Name = "Text model",
        Kind = ServerKind.Llm,
        Model = "",          // the first installed text model is picked when the Server page lists them
        Port = 8080,
        // Context, sessions and the speed-up are left to Gufo (its recommended setup).
    };

    /// <summary>
    /// Copies the server settings of the PowerShell launcher (%APPDATA%\GufoLauncher\config.json) that
    /// Gufo Manager replaced on the PC it was first written on. On other PCs the file doesn't exist and
    /// this does nothing.
    /// </summary>
    public static void ImportLegacyLauncher(AppSettings s, string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var r = doc.RootElement;
            string? Str(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            int? Int(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
            bool? Bool(string name) => r.TryGetProperty(name, out var v) && (v.ValueKind is JsonValueKind.True or JsonValueKind.False) ? v.GetBoolean() : null;

            if (Str("GufoExe") is { Length: > 0 } exe) s.GufoDir = Path.GetDirectoryName(exe) ?? s.GufoDir;
            if (Str("ModelsDir") is { Length: > 0 } md) s.ModelsDir = md;
            if (Str("GgufDir") is { Length: > 0 } gd) s.GgufDir = gd;

            var p = DefaultTextServer();
            if (Str("Model") is { Length: > 0 } m) p.Model = m;
            if (Int("Port") is { } port) p.Port = port;
            if (Int("Context") is { } ctx) p.Context = ctx;
            if (Int("Sessions") is { } ses) p.Sessions = ses;
            if (Bool("Mtp") is { } mtp) p.Mtp = mtp;
            if (Str("ExtraArgs") is { } ea) p.ExtraArgs = ea;
            s.Servers.Clear();
            s.Servers.Add(p);
        }
        catch (JsonException) { }
    }

}
