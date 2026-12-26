using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using GufoManager.Core.Updates;
using GufoManager.Core.Util;

namespace GufoManager.App.Services;

/// <summary>The app's shared services and settings.</summary>
public sealed class AppHost
{
    public SettingsStore Store { get; }
    /// <summary>What may use the models from outside: in a file of its own, never in backups or saved settings.</summary>
    public Core.Gateway.ConnectionStore Connections { get; }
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
    /// <summary>Programs connected to each server now and earlier today, for the Connect page.</summary>
    public AppConnections Apps { get; } = new();
    /// <summary>Hears about each new gufo.exe within a second, so its starter is read before it exits.</summary>
    public GufoStartWatcher StartWatcher { get; } = new();
    /// <summary>Credits finished requests to the programs connected at the time.</summary>
    public UsageTracker Usage { get; } = new();
    /// <summary>What agents did (work.json): names and counts.</summary>
    public WorkBook Work { get; }
    /// <summary>Agents' tasks that Gufo Manager runs.</summary>
    public TaskRunner Tasks { get; } = new();
    /// <summary>Requests and tokens per program and day (usage.json).</summary>
    public UsageBook UsageBook { get; }
    /// <summary>Speed measurements (speed-history.jsonl in the app's data folder).</summary>
    public SpeedTest Speed { get; }
    /// <summary>0.43.0: the AMD GPU's temperature and power (ADLX), opened the first time it's read.</summary>
    public Lazy<GpuSensors> Gpu { get; } = new(GpuSensors.Open);
    /// <summary>0.43.0: the text server measured in each power mode (power-modes.jsonl in the app's data folder).</summary>
    public PowerModes PowerModes { get; }
    /// <summary>Saved quality checks (gufo eval results) in quality-checks in the app's data folder.</summary>
    public QualityStore Quality { get; }
    public ActivityLog Activity { get; }

    /// <summary>
    /// Asked before a server is started by hand (Start, Undo); false cancels. Set by the main view model to
    /// warn when the start would take GPU memory past the warning. Automatic starts and crash restarts don't ask.
    /// </summary>
    public Func<ServerProfile, bool>? ConfirmStart { get; set; }

    /// <summary>0.56.0: the GPU memory as last read (null until known), for the context calculator.</summary>
    public Core.Util.MemoryPlan? GpuMemory { get; private set; }
    private IReadOnlyDictionary<int, long> _gpuByPid = new Dictionary<int, long>();
    /// <summary>GPU memory a process used at the last reading (0 when unknown).</summary>
    public long GpuBytesOf(int pid) => _gpuByPid.TryGetValue(pid, out var b) ? b : 0;
    /// <summary>Raised on the UI thread after a new GPU memory reading.</summary>
    public event Action? GpuMemoryChanged;
    public void SetGpuMemory(Core.Util.MemoryPlan? plan, IReadOnlyDictionary<int, long> byPid)
    {
        GpuMemory = plan; _gpuByPid = byPid;
        GpuMemoryChanged?.Invoke();
    }
    /// <summary>The size of a model's files (set by the main view model from the Models page).</summary>
    public Func<string, long?>? ModelFileBytes { get; set; }
    /// <summary>0.60.2: whether Gufo streams a catalog model from the SSD (set by the main view model).</summary>
    public Func<string, bool>? ModelStreams { get; set; }
    /// <summary>GPU memory the other models of its groups need, for the group that needs the most (0: none).</summary>
    public Func<ServerProfile, long>? BesideBytes { get; set; }
    /// <summary>Redesign: set when this start began the new layout; the copy of the old settings ("" for a new install).</summary>
    public string? RedesignBackup { get; private set; }
    /// <summary>The Gateway's one shared key was found in the settings at this start and left them (for Activity).</summary>
    public bool SharedKeyMoved { get; private set; }

    public bool OkToStart(ServerProfile p) => ConfirmStart?.Invoke(p) ?? true;

    /// <summary>Raised on the UI thread for things worth a tray notification.</summary>
    /// <summary>A notification to show: title, text, and the page a click on it opens (null: just the window).</summary>
    public event Action<string, string, int?>? Notify;

    /// <summary>Installed models that fit the GPU and have newer pinned files (0.29.0), as the Models page last read them.</summary>
    public IReadOnlyList<ModelUpdate> ModelUpdates { get; private set; } = Array.Empty<ModelUpdate>();
    /// <summary>Raised when <see cref="ModelUpdates"/> or the catalog changed, so server cards redo their notes.</summary>
    public event Action? ModelNoticesChanged;
    public void SetModelUpdates(IReadOnlyList<ModelUpdate> updates) { ModelUpdates = updates; ModelNoticesChanged?.Invoke(); }
    /// <summary>A server card's note for its model, or null.</summary>
    public ModelNotice? ModelNoticeFor(string model) => Core.Gufo.ModelUpdates.NoticeFor(model, ModelUpdates, Servers.Catalog);
    /// <summary>0.59.2: raised after a setup's name changed, so cards, the sidebar and the Models page show it.</summary>
    public event Action? NicknamesChanged;

    /// <summary>Redesign: the installed models (for names a setup may not take), as the main window last read them.</summary>
    public Func<IReadOnlyList<Core.Servers.RunnableModel>> Installed { get; set; } = () => Array.Empty<Core.Servers.RunnableModel>();

    /// <summary>A model's name (Models page "Name..."): its default setup's name, the one name it has in Gufo Manager and for apps.</summary>
    public bool AskNickname(string model, string fullName)
    {
        if (Core.Settings.ModelNicknames.SetupFor(Settings, model) is { } p) return AskSetupName(p, fullName);
        Services.Shell.Info($"{fullName} has no settings yet. It gets them when Gufo Manager next reads the installed models.");
        return false;
    }

    /// <summary>
    /// Redesign: one name per setup. Asks for the setup's name (empty: back to the model's own), checks that no other
    /// setup, model or reserved name has it, saves it and logs it to Activity. False when nothing changed.
    /// </summary>
    public bool AskSetupName(Core.Servers.ServerProfile p, string? fullName = null)
    {
        var installed = Installed();
        var own = installed.FirstOrDefault(m => Core.Servers.Setups.Runs(p, m));
        var others = Core.Servers.Setups.OtherModelNames(installed, own).ToList();
        var what = fullName ?? own?.Display ?? p.Name;
        var typed = p.NicknameChosen ? p.Nickname : "";
        while (true)
        {
            typed = Services.Shell.AskText("Name", $"A name for these settings of {what}. Gufo Manager shows it everywhere, and apps send it as the model name.\n\n" +
                "Leave it empty to use the model's own name. The file isn't renamed.", typed)?.Trim();
            if (typed is null) return false;
            if (typed.Length == 0) break;
            if (Core.Servers.Setups.NicknameProblem(Settings, typed, p, others) is not { } problem) break;
            Services.Shell.Info(problem);
        }
        var oldName = p.Nickname; var oldChosen = p.NicknameChosen;
        if (typed.Length == 0) { p.Nickname = Core.Servers.Setups.UniqueNickname(Settings, own?.Key ?? p.Nickname, p, others); p.NicknameChosen = false; }
        else { p.Nickname = typed; p.NicknameChosen = true; }
        if (p.Nickname == oldName && p.NicknameChosen == oldChosen) return false;
        Save();
        Activity.Record($"Renamed the model settings {oldName} to {p.Nickname}" + (p.NicknameChosen ? "" : " (the model's own name)"));
        NicknamesChanged?.Invoke();
        return true;
    }

    /// <summary>A setup's name changed elsewhere (MCP): every list shows the new one.</summary>
    public void RaiseNicknamesChanged() => NicknamesChanged?.Invoke();

    /// <summary>A server card's note button was pressed: the Models page acts on it.</summary>
    public event Action<ModelNotice>? ModelNoticeActed;
    public void ActOn(ModelNotice notice) => ModelNoticeActed?.Invoke(notice);

    /// <summary>Gufo Manager's own version ("0.15.0"), recorded in settings.json as the version that last saved it.</summary>
    public static string Version => typeof(AppHost).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>Copies of settings.json and the app's records, taken before an upgrade or a restore.</summary>
    public SettingsBackups Backups { get; }
    /// <summary>0.35.0: the setup marked as known good (settings, Gufo version, model files), to come back to.</summary>
    public KnownGood KnownGood { get; }
    /// <summary>The copy taken at this start because the settings came from another version (null: none taken).</summary>
    public SettingsBackup? UpgradeBackup { get; }
    /// <summary>After a restore at this start: the restored backup and the copy of the files it replaced, or why it failed.</summary>
    public (SettingsBackup Restored, SettingsBackup Previous)? Restored { get; }
    public string? RestoreError { get; }

    /// <param name="restoreFrom">A backup folder to put back before the settings are read (Settings > "Restore a backup...", which restarts the app).</param>
    public AppHost(string? restoreFrom = null)
    {
        Store = new SettingsStore();
        Store.MoveToLocal();   // first, so backups and restores use settings.json where it is from now on
        bool backupFailed = false; // then the version isn't recorded yet, so the next start tries again
        Backups = new SettingsBackups(Store.FilePath, Store.Machine.AppData);
        KnownGood = new KnownGood(Store.Machine.AppData);
        try
        {
            if (restoreFrom is not null && SettingsBackups.Parse(restoreFrom) is { } b)
                Restored = (b, Backups.Restore(b, Version, DateTime.Now));
            else if (restoreFrom is not null)
                RestoreError = "the backup folder wasn't found";
            else
                UpgradeBackup = Backups.BeforeUpgrade(Version, DateTime.Now);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (restoreFrom is not null) RestoreError = e.Message; else backupFailed = true;
        }
        Settings = Store.Load();
        // Redesign: the first start of this layout forgets the old servers and groups (a copy of the file is kept).
        // A file that didn't parse was kept aside by the store (CorruptCopy) and isn't copied again as this backup.
        try
        {
            RedesignBackup = Core.Servers.Setups.FreshStart(Settings, Store.IsNew ? null : Store.FilePath, corrupt: Store.CorruptCopy is not null);
            // Saved at once, so the fresh start never runs again (each run would copy and clear once more).
            if (RedesignBackup is not null && Store.CorruptCopy is null) Store.Save(Settings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { RedesignBackup = null; App.LogError("Keeping the settings before the redesign", e); }
        Connections = new Core.Gateway.ConnectionStore(Path.Combine(Path.GetDirectoryName(Store.FilePath)!, Core.Gateway.ConnectionStore.FileName));
        Connections.Load();
        try { SharedKeyMoved = Connections.TakeOver(Settings); if (SharedKeyMoved && Store.CorruptCopy is null) Store.Save(Settings); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { App.LogError("Moving the Gateway's key", e); }
        var previousVersion = Store.IsNew ? null : Settings.LastVersion;
        try { _historyBase = System.Text.Json.JsonSerializer.Serialize(Settings, SettingsStore.Json); } catch (NotSupportedException) { }
        if (!Store.IsNew && Store.CorruptCopy is null && !backupFailed && Settings.LastVersion != Version) Save();
        ApplyExtensionKinds();
        Core.Servers.Engines.Source = () => Settings.Engines;
        Core.Models.OwnModels.Source = () => Settings.OwnModels;
        Cli = new GufoCli(() => Settings);
        Servers = new ServerManager(() => Settings, Cli);
        Updates = new UpdateService(() => Settings, Cli, Servers);
        Origins = new ServerOrigins(Path.Combine(Store.Machine.AppData, "servers-seen.json"));
        Checks = new ModelCheckHistory(Path.Combine(Store.Machine.AppData, "checks.json"));
        UsageBook = new UsageBook(Path.Combine(Store.Machine.AppData, "usage.json"));
        Work = new WorkBook(Path.Combine(Store.Machine.AppData, "work.json"));
        Work.Load();
        Speed = new SpeedTest(Path.Combine(Store.Machine.AppData, "speed-history.jsonl"));
        PowerModes = new PowerModes(Path.Combine(Store.Machine.AppData, "power-modes.jsonl"));
        Quality = new QualityStore(Path.Combine(Store.Machine.AppData, "quality-checks"));
        Quality.CleanTemp();
        Activity = new ActivityLog(Path.Combine(Store.Machine.AppData, "activity.jsonl"));
        if (Store.MovedFrom is { } movedFrom)
            Activity.Record($"Settings now live in {Path.GetDirectoryName(Store.FilePath)} (local AppData). The old settings.json in " +
                            $"{Path.GetDirectoryName(movedFrom)} is left as it was, for an older version; it's no longer changed. servers.json stays where it was.");
        foreach (var line in Store.AccessChanges) Activity.Record(line);
        if (Store.AccessChanges.Count > 0 && Store.CorruptCopy is null) Save();   // so it's done, and said, once
        ApplyPrivacy();
        // 0.58.0: Gufo Manager's own updates in Activity, like Gufo's (the weekly summary counts them).
        if (previousVersion is { Length: > 0 } pv && pv != Version) Activity.Record($"Gufo Manager updated: {pv} to {Version}");
        Apps.FirstSeenToday += (program, port) => Activity.Record($"{program} connected to port {port}");
        StartWatcher.Started += (p, parent, grand) => Origins.Seen(p, parent, grand, DateTime.Now);
        StartWatcher.Start();
    }

    /// <summary>
    /// 0.57.0: "Only allow requests from this device" into force before any server starts. Once, on the upgrade to it: a
    /// server that already asks for a network address keeps it (the switch starts off), and Activity says why.
    /// </summary>
    private void ApplyPrivacy()
    {
        if (!Settings.OnlyThisDeviceChecked)
        {
            var asking = Settings.Servers.Where(Core.Servers.ServerArgs.AsksForNetwork).Select(p => p.DisplayName).ToList();
            if (asking.Count > 0)
            {
                Settings.OnlyThisDevice = false;
                Activity.Record($"\"Only allow requests from this device\" (Settings > Privacy) starts off, because {string.Join(", ", asking)} " +
                                $"already {(asking.Count == 1 ? "asks" : "ask")} for a network address. Turn it on there to keep every server on this PC.");
            }
            Settings.OnlyThisDeviceChecked = true;
            Save();
        }
        Core.Servers.ServerArgs.OnlyThisDeviceSource = () => Settings.OnlyThisDevice;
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

    /// <summary>Hands the server types picked for new model types to the model lists (0.30.0).</summary>
    public void ApplyExtensionKinds() =>
        Core.Gufo.ModelKinds.Chosen = Settings.ExtensionKinds
            .Select(kv => (kv.Key, Kind: Core.Servers.ServerKinds.Parse(kv.Value)))
            .Where(x => x.Kind is not null)
            .ToDictionary(x => x.Key, x => x.Kind!.Value, StringComparer.OrdinalIgnoreCase);

    public void Save()
    {
        Settings.LastVersion = Version;
        var json = Store.Save(Settings);
        lock (_historyLock)
        {
            _historyLatest = json;
            _historyTimer ??= new System.Threading.Timer(_ => RecordSettingsChanges());
            _historyTimer.Change(HistoryQuiet, Timeout.InfiniteTimeSpan);
        }
    }

    // ---- 0.35.0: settings change history. Saves within a few seconds of each other (typing a number, ticking several
    // boxes) become one Activity line comparing the settings before the first and after the last.
    private static readonly TimeSpan HistoryQuiet = TimeSpan.FromSeconds(4);
    private readonly object _historyLock = new();
    private System.Threading.Timer? _historyTimer;
    private string? _historyBase, _historyLatest;

    /// <summary>
    /// A save for a change Gufo Manager made itself and already wrote its own Activity line for (setups for newly
    /// installed models, the old nicknames moved): any changes the user made before are written first, then this save
    /// becomes the new starting point, so it isn't repeated as a "Settings changed" line.
    /// </summary>
    public void SaveRecorded()
    {
        RecordSettingsChanges();
        Settings.LastVersion = Version;
        var json = Store.Save(Settings);
        lock (_historyLock) { _historyBase = json; _historyLatest = null; }
    }

    /// <summary>Writes the Activity line for saves not recorded yet (also called when the app quits).</summary>
    public void RecordSettingsChanges()
    {
        string? from, to;
        lock (_historyLock)
        {
            from = _historyBase; to = _historyLatest;
            if (to is null) return;
            _historyBase = to; _historyLatest = null;
        }
        if (from is null || from == to) return;
        try
        {
            if (SettingsHistory.Read(from) is { } a && SettingsHistory.Read(to) is { } b &&
                SettingsHistory.Summary(SettingsHistory.Changes(a, b)) is { } line)
                Activity.Record(line);
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or ArgumentException) { }
    }

    /// <summary>A notification, if Settings allow it; <paramref name="problem"/> ones (a server stopping by itself...) show unless those are turned off too.</summary>
    public void RaiseNotify(string title, string text, bool problem = false, int? page = null)
    {
        Activity.Record(title + ": " + text, problem);
        if (NotifyPolicy.Shows(Settings, problem)) Notify?.Invoke(title, text, page);
    }

    /// <summary>
    /// 0.65.0: a notification for something the user started and may have walked away from (a speed measure, a quality
    /// check, a group switch, a model load), only while Gufo Manager isn't the window in front. Activity is written by the caller.
    /// </summary>
    public void NotifyIfAway(string title, string text, int? page = null)
    {
        if (System.Windows.Application.Current?.MainWindow is { IsVisible: true, IsActive: true }) return;
        if (NotifyPolicy.Shows(Settings, problem: false)) Notify?.Invoke(title, text, page);
    }

    public static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "GufoManager.exe");
}
