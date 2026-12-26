using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>The Settings tab: folders, startup behaviour, updates and environment variables.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppHost _host;

    [ObservableProperty] private string _gufoDir = "";
    [ObservableProperty] private string _modelsDir = "";
    [ObservableProperty] private string _ggufDir = "";
    [ObservableProperty] private string _hfHome = "";
    [ObservableProperty] private string _logDir = "";
    [ObservableProperty] private string _cacheDir = "";
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private int _loginStartDelaySeconds = LoginStart.DefaultDelaySeconds;
    [ObservableProperty] private bool _loginStartOnlyOnPower;
    [ObservableProperty] private bool _closeToTray;
    [ObservableProperty] private bool _stopServersOnExit;
    [ObservableProperty] private bool _checkForUpdatesOnStart;
    [ObservableProperty] private bool _checkForAppUpdates;
    [ObservableProperty] private bool _checkSpeedAfterGufoUpdate;
    [ObservableProperty] private bool _includePrereleases;
    [ObservableProperty] private int _keepBackups;
    [ObservableProperty] private string _releaseRepo = "";
    /// <summary>Warn before a start would pass this share of GPU memory (50 to 99).</summary>
    [ObservableProperty] private int _gpuWarnPercent = 90;
    /// <summary>0 never, 1 while a request runs, 2 while a server runs (KeepAwakeMode).</summary>
    [ObservableProperty] private int _keepAwakeIndex;
    public IReadOnlyList<string> KeepAwakeChoices { get; } = Enum.GetValues<KeepAwakeMode>().Select(KeepAwakePolicy.Describe).ToList();
    /// <summary>Windows notifications; off still shows problems while <see cref="NotifyProblems"/> is ticked.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ProblemsChoiceEnabled))] private bool _showNotifications = true;
    [ObservableProperty] private bool _notifyProblems = true;
    /// <summary>0.49.0: ask before changes that can be undone, instead of offering Undo after them.</summary>
    [ObservableProperty] private bool _askBeforeReversible;
    public bool ProblemsChoiceEnabled => !ShowNotifications;
    [ObservableProperty] private string _environmentText = "";
    [ObservableProperty] private bool _environmentNeedsFix;
    /// <summary>0.34.2: the one line Help shows; the details fold away under it.</summary>
    [ObservableProperty] private string _environmentLine = "";
    [ObservableProperty] private string _savedText = "Changes save as you make them.";
    /// <summary>Raised after settings were saved.</summary>
    public event Action? Saved;

    public string SettingsFile => _host.Store.FilePath;

    public SettingsViewModel(AppHost host)
    {
        _host = host;
        Load();
    }

    // 0.41.1: the page saves as you change it, like a server's settings. Text boxes update on leaving them, number boxes
    // as you type, so a short pause gathers the keys of one number into one save.
    private static readonly HashSet<string> AutoSaved = new()
    {
        nameof(GufoDir), nameof(ModelsDir), nameof(GgufDir), nameof(HfHome), nameof(LogDir), nameof(CacheDir),
        nameof(StartWithWindows), nameof(LoginStartDelaySeconds), nameof(LoginStartOnlyOnPower), nameof(CloseToTray), nameof(StopServersOnExit),
        nameof(CheckForUpdatesOnStart), nameof(CheckForAppUpdates), nameof(CheckSpeedAfterGufoUpdate), nameof(IncludePrereleases),
        nameof(KeepBackups), nameof(ReleaseRepo), nameof(GpuWarnPercent), nameof(KeepAwakeIndex), nameof(ShowNotifications), nameof(NotifyProblems), nameof(AskBeforeReversible),
    };
    private bool _loading;
    private System.Windows.Threading.DispatcherTimer? _saveTimer;

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading || e.PropertyName is null || !AutoSaved.Contains(e.PropertyName) || System.Windows.Application.Current is null) return;
        _saveTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(800), System.Windows.Threading.DispatcherPriority.Background,
            (_, _) => { _saveTimer!.Stop(); Save(quiet: true); }, System.Windows.Application.Current.Dispatcher);
        _saveTimer.Stop(); _saveTimer.Start();
        SavedText = "Saving...";
    }

    /// <summary>Saves a change still waiting for its pause (the app is closing).</summary>
    public void SaveNow() { if (_saveTimer is { IsEnabled: true }) { _saveTimer.Stop(); Save(quiet: true); } }

    // 0.59.2: the Simple/Advanced view is gone (one view); AppSettings.AdvancedView is kept for older settings files.

    // ---- 0.59.2: the theme (applies at once, like the view)
    private static readonly string[] ThemeValues = { "System", "Light", "Dark" };
    public IReadOnlyList<string> ThemeChoices { get; } = new[] { "Same as Windows", "Light", "Dark" };
    public int ThemeIndex
    {
        get => Math.Max(0, Array.IndexOf(ThemeValues, _host.Settings.Theme));
        set
        {
            if (value < 0 || value >= ThemeValues.Length || ThemeValues[value] == _host.Settings.Theme) return;
            _host.Settings.Theme = ThemeValues[value];
            _host.Save();
            Services.Backdrop.SetTheme(_host.Settings.Theme);
            OnPropertyChanged(nameof(ThemeIndex));
        }
    }

    public void Load()
    {
        _loading = true;
        try { LoadValues(); } finally { _loading = false; }
    }

    private void LoadValues()
    {
        var s = _host.Settings;
        GufoDir = s.GufoDir; ModelsDir = s.ModelsDir; GgufDir = s.GgufDir; HfHome = s.HfHome; LogDir = s.LogDir;
        CacheDir = GufoManager.Core.Servers.ServerManager.DiskCacheDirFor(new GufoManager.Core.Servers.ServerProfile(), s);
        StartWithWindows = Autostart.IsEnabled();
        CloseToTray = s.CloseToTray; StopServersOnExit = s.StopServersOnExit;
        LoginStartDelaySeconds = s.LoginStartDelaySeconds; LoginStartOnlyOnPower = s.LoginStartOnlyOnPower;
        CheckForUpdatesOnStart = s.CheckForUpdatesOnStart; IncludePrereleases = s.IncludePrereleases; CheckForAppUpdates = s.CheckForAppUpdates; CheckSpeedAfterGufoUpdate = s.CheckSpeedAfterGufoUpdate;
        KeepBackups = s.KeepBackups; ReleaseRepo = s.ReleaseRepo;
        GpuWarnPercent = s.GpuWarnPercent; KeepAwakeIndex = (int)s.KeepAwake;
        ShowNotifications = s.ShowNotifications; NotifyProblems = !s.HideProblemNotices; AskBeforeReversible = s.AskBeforeReversible;
        RefreshEnvironment();
        RefreshBackups();
    }

    /// <summary>0.15.0: copies of the settings and records taken before each upgrade (and before each restore), newest first.</summary>
    [ObservableProperty] private IReadOnlyList<SettingsBackup> _settingsBackups = Array.Empty<SettingsBackup>();
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RestoreBackupCommand))] private SettingsBackup? _selectedBackup;

    public string BackupsHint => SettingsBackups.Count == 0
        ? "None yet. A copy is taken the first time a new version of Gufo Manager starts."
        : $"Taken when a new version first starts; the last {_host.Backups.Keep} are kept.";

    public void RefreshBackups()
    {
        try { SettingsBackups = _host.Backups.List(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SettingsBackups = Array.Empty<SettingsBackup>(); }
        SelectedBackup = SettingsBackups.FirstOrDefault();
        OnPropertyChanged(nameof(BackupsHint));
    }

    private bool CanRestoreBackup() => SelectedBackup is not null;

    /// <summary>Restarts Gufo Manager to put the chosen backup back; the current files are copied first. Servers keep running.</summary>
    [RelayCommand(CanExecute = nameof(CanRestoreBackup))]
    private async Task RestoreBackup()
    {
        if (SelectedBackup is not { } b) return;
        if (!b.Files.Contains("settings.json")) { Shell.Info("This backup has no settings.json, so it can't be restored."); return; }
        if (!Shell.Confirm($"Restore the backup from {b.Label}?\n\n" +
            "Gufo Manager restarts and puts back these files: " + string.Join(", ", b.Files) + ". " +
            "Your current settings and records are copied into a new backup first, so this can be undone the same way.\n\n" +
            "Running servers keep running; changes on this page that aren't saved are lost.", "Restore a backup")) return;
        _host.Activity.Record($"Restored the settings backup from {b.Label}");
        try { await ((App)System.Windows.Application.Current).RestartToRestoreAsync(b.Folder); }
        catch (Exception e) { Shell.Error("Couldn't restart Gufo Manager to restore the backup: " + ErrorHints.Explain(e)); }
    }

    [RelayCommand]
    private void OpenBackupsFolder()
    {
        try { Directory.CreateDirectory(_host.Backups.Folder); Shell.OpenFolder(_host.Backups.Folder); }
        catch (Exception e) { Shell.Error("Couldn't open the backups folder: " + ErrorHints.Explain(e)); }
    }

    public void RefreshEnvironment()
    {
        var plan = EnvironmentSetup.Plan(_host.Settings);
        EnvironmentNeedsFix = plan.Count > 0;
        EnvironmentLine = plan.Count == 0 ? "gufo in a terminal uses the same folders as Gufo Manager."
            : $"gufo in a terminal uses different folders from Gufo Manager: {plan.Count} {(plan.Count == 1 ? "variable" : "variables")} to change.";
        EnvironmentText = plan.Count == 0
            ? "gufo in a terminal uses the same folders as Gufo Manager."
            : "Gufo Manager uses these folders, but gufo in a terminal doesn't yet. To match, these user environment variables would change:\n" +
              string.Join("\n", plan.Select(c => c.Name == "PATH"
                  ? $"   PATH: add {c.Wanted} ({c.Description.Replace($"adds {c.Wanted} ", "")})"
                  : $"   {c.Name} = {c.Wanted}   (now {(string.IsNullOrEmpty(c.Current) ? "not set" : c.Current)}; {c.Description})"));
    }

    /// <summary>Why the page can't be saved as it is, or null.</summary>
    private string? Problem()
    {
        if (new[] { GufoDir, ModelsDir, GgufDir, HfHome, LogDir, CacheDir }.Any(string.IsNullOrWhiteSpace)) return "The folders can't be empty.";
        if (!Path.IsPathFullyQualified(CacheDir.Trim())) return "The prompt cache folder must be a full path, for example D:\\gufo-cache.";
        if (!System.Text.RegularExpressions.Regex.IsMatch(ReleaseRepo.Trim(), @"^[\w.-]+/[\w.-]+$")) return "The release repository must look like owner/name, for example gufo-org/gufo.";
        return null;
    }

    /// <summary>Saves the page; quiet (as you go) shows a problem on the page instead of in a message box.</summary>
    private void Save(bool quiet)
    {
        if (Problem() is { } problem)
        {
            if (quiet) SavedText = "Not saved: " + problem; else Shell.Info(problem);
            return;
        }
        var s = _host.Settings;
        // Folders and the release source make the other pages look again; other options don't need that.
        var before = (s.GufoDir, s.ModelsDir, s.GgufDir, s.HfHome, s.LogDir, s.CacheDir, s.ReleaseRepo, s.IncludePrereleases);
        s.GufoDir = GufoDir.Trim().TrimEnd('\\'); s.ModelsDir = ModelsDir.Trim(); s.GgufDir = GgufDir.Trim(); s.HfHome = HfHome.Trim(); s.LogDir = LogDir.Trim();
        // Settings from before the prompt cache option keep "cache beside the models folder" until it's changed here.
        var cache = CacheDir.Trim();
        if (s.CacheDir is not null || !EnvironmentSetup.SamePath(cache, GufoManager.Core.Servers.ServerManager.DiskCacheDirFor(new GufoManager.Core.Servers.ServerProfile(), s)))
            s.CacheDir = cache;
        s.CloseToTray = CloseToTray; s.StopServersOnExit = StopServersOnExit;
        s.LoginStartDelaySeconds = Math.Clamp(LoginStartDelaySeconds, 0, LoginStart.MaxDelaySeconds); s.LoginStartOnlyOnPower = LoginStartOnlyOnPower;
        s.CheckForUpdatesOnStart = CheckForUpdatesOnStart; s.IncludePrereleases = IncludePrereleases; s.CheckForAppUpdates = CheckForAppUpdates; s.CheckSpeedAfterGufoUpdate = CheckSpeedAfterGufoUpdate;
        s.KeepBackups = Math.Clamp(KeepBackups, 0, 10); s.ReleaseRepo = ReleaseRepo.Trim();
        s.GpuWarnPercent = GpuWarnPercent = MemoryPlan.ClampWarn(GpuWarnPercent);
        s.KeepAwake = Enum.IsDefined((KeepAwakeMode)KeepAwakeIndex) ? (KeepAwakeMode)KeepAwakeIndex : KeepAwakeMode.Off;
        s.ShowNotifications = ShowNotifications; s.HideProblemNotices = !NotifyProblems; s.AskBeforeReversible = AskBeforeReversible;
        bool autostartChanged = s.StartWithWindows != StartWithWindows || Autostart.IsEnabled() != StartWithWindows;
        s.StartWithWindows = StartWithWindows;
        if (autostartChanged)
            try { Autostart.Set(StartWithWindows, AppHost.ExePath); }
            catch (Exception e) { Shell.Error("Couldn't change starting with Windows: " + ErrorHints.Explain(e)); }
        _host.Save();
        RefreshEnvironment();
        SavedText = $"Saved at {DateTime.Now:HH:mm:ss}.";
        if (!quiet || before != (s.GufoDir, s.ModelsDir, s.GgufDir, s.HfHome, s.LogDir, s.CacheDir, s.ReleaseRepo, s.IncludePrereleases)) Saved?.Invoke();
    }

    [RelayCommand]
    private void FixEnvironment()
    {
        var plan = EnvironmentSetup.Plan(_host.Settings);
        if (plan.Count == 0) { RefreshEnvironment(); return; }
        if (!Shell.ConfirmRisky(EnvironmentText + "\n\nChange them now? Terminals you open afterwards see the change.", "Fix environment variables")) return;
        try
        {
            EnvironmentSetup.EnsureFolders(_host.Settings);
            EnvironmentSetup.Apply(plan);
        }
        catch (Exception e) { Shell.Error("Couldn't change the environment: " + ErrorHints.Explain(e)); }
        RefreshEnvironment();
    }

    public string AppVersion => MainViewModel.AppVersion;
    public string AppPath => AppHost.ExePath;

    [RelayCommand]
    private void ResetToDefaults()
    {
        if (!Shell.Confirm(
            "Put the options on this page back to their defaults?\n\n" +
            "The folders, starting with Windows, closing to the tray, stopping servers on quit and the update options are reset. " +
            "Each server's Gufo options (context, sessions, speed-up, extra options and so on) go back to Gufo's defaults; its model and port stay. Running servers keep their settings until they restart.\n\n" +
            "A copy of your current settings is saved first, next to settings.json.", "Reset to defaults")) return;
        string backup;
        try { backup = _host.Store.Backup(_host.Settings, DateTime.Now); }
        catch (Exception e) { Shell.Error("Couldn't save a copy of the current settings, so nothing was reset: " + ErrorHints.Explain(e)); return; }

        SettingsStore.ResetAppOptions(_host.Settings, _host.Store.Machine, _host.Store.PathVariable);
        try { Autostart.Set(_host.Settings.StartWithWindows, AppHost.ExePath); }
        catch (Exception e) { Shell.Error("Couldn't change starting with Windows: " + ErrorHints.Explain(e)); }
        _host.Save();
        Load();
        SavedText = $"Reset to defaults at {DateTime.Now:HH:mm:ss}. Your previous settings: {Path.GetFileName(backup)}";
        Saved?.Invoke();
    }

    [RelayCommand] private void BrowseGufo() { if (Shell.PickFolder("Gufo folder (where gufo.exe is)", GufoDir) is { } d) GufoDir = d; }
    [RelayCommand] private void BrowseModels() { if (Shell.PickFolder("Models folder (GUFO_MODELS_DIR)", ModelsDir) is { } d) ModelsDir = d; }
    [RelayCommand] private void BrowseGguf() { if (Shell.PickFolder("Folder of your own GGUF files", GgufDir) is { } d) GgufDir = d; }
    [RelayCommand] private void BrowseHf() { if (Shell.PickFolder("Hugging Face cache (HF_HOME)", HfHome) is { } d) HfHome = d; }
    [RelayCommand] private void BrowseCache() { if (Shell.PickFolder("Folder for the prompt cache", CacheDir) is { } d) CacheDir = d; }
    [RelayCommand] private void BrowseLogs() { if (Shell.PickFolder("Folder for server logs", LogDir) is { } d) LogDir = d; }
    [RelayCommand] private void OpenSettingsFile() => Shell.OpenFolder(Path.GetDirectoryName(SettingsFile)!);

    private static string Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    /// <summary>
    /// 0.42.0: shows what loading a settings file does here (folders, models to download, what's left by hand) and
    /// returns the user's choice, or null when they cancel. Set by the app.
    /// </summary>
    public Func<AppSettings, string, IReadOnlyList<string>, LoadChoice?>? ShowLoad { get; set; }
    /// <summary>0.42.0: asks which optional parts go in a saved file (null: cancelled).</summary>
    public Func<IReadOnlyList<(string Key, string Title, string Summary, bool Ticked)>, IReadOnlyList<string>?>? PickSections { get; set; }
    /// <summary>0.42.0: this PC's servers and connected apps, for the file's optional parts.</summary>
    public Func<MoveContext>? MoveHere { get; set; }

    /// <summary>0.42.0: queues the other PC's models to download, one at a time (the Models page's queue).</summary>
    public Action<IReadOnlyList<MoveModel>>? GetModels { get; set; }

    /// <summary>
    /// Saves the settings (folders, options, servers) to a file to keep or move to another PC. 0.42.0: the file
    /// also lists this PC's Gufo models, so loading it on another PC can offer them for download.
    /// </summary>
    [RelayCommand]
    private void Export()
    {
        var here = MoveHere?.Invoke() ?? new MoveContext(Array.Empty<CheckServer>(), _host.Settings.McpPort, Array.Empty<(string, string)>());
        var keys = MoveFile.Sections.Where(x => x.TickedByDefault).Select(x => x.Key).ToList();
        if (PickSections is { } pick && MoveFile.Sections.Count > 0)
        {
            if (pick(MoveFile.Sections.Select(x => (x.Key, x.Title, x.Summary(here), x.TickedByDefault)).ToList()) is not { } chosen) return;
            keys = chosen.ToList();
        }
        var path = Shell.PickSaveFile("Save Gufo Manager settings", "Gufo Manager settings (*.json)|*.json",
            $"gufo-manager-settings-{DateTime.Now:yyyy-MM-dd}.json", Documents);
        if (path is null) return;
        try
        {
            var move = SettingsMove.Describe(Environment.MachineName, DateTime.Now, AppVersion,
                Core.Gufo.InstalledManifest.Load(_host.Settings.ModelsDir), _host.Servers.Catalog);
            File.WriteAllText(path, MoveFile.Write(_host.Settings, move, here, keys));
            var n = move.Models.Count;
            SavedText = $"Saved to {path}" + (n > 0 ? $", with the list of your {n} {(n == 1 ? "model" : "models")}" : "") +
                        ". To move to another PC, load this file there.";
        }
        catch (Exception e) { Shell.Error("Couldn't save the settings: " + ErrorHints.Explain(e)); }
    }

    /// <summary>
    /// Reads a saved file and shows what loading it does here (0.42.0: a window with the folders that aren't on this
    /// PC, the other PC's models to download and what's left by hand), keeps a copy of the current settings, then
    /// applies it and queues the ticked downloads. Servers running now keep their settings until they restart.
    /// </summary>
    [RelayCommand]
    private void Import()
    {
        var path = Shell.PickFile("Load Gufo Manager settings", "Gufo Manager settings (*.json)|*.json", Documents);
        if (path is null) return;
        AppSettings imported;
        var extra = new List<string>();
        try
        {
            var file = MoveFile.Read(File.ReadAllText(path));
            imported = file.Settings;
            var here = MoveHere?.Invoke() ?? new MoveContext(Array.Empty<CheckServer>(), _host.Settings.McpPort, Array.Empty<(string, string)>());
            foreach (var section in MoveFile.Sections)
                if (file.Sections.TryGetValue(section.Key, out var node))
                    extra.AddRange(section.Preview(node, here).Where(l => !l.EndsWith("already set up on this PC.", StringComparison.Ordinal)));
            extra.AddRange(file.Notes);
            extra.AddRange(SettingsTransfer.KeptHere(_host.Settings, imported));
        }
        catch (InvalidDataException e) { Shell.Error(e.Message); return; }
        catch (Exception e) { Shell.Error("Couldn't read the file: " + ErrorHints.Explain(e)); return; }

        if (ShowLoad?.Invoke(imported, Path.GetFileName(path), extra) is not { } choice) return;
        if (choice.NothingToDo) { Shell.Info("These settings are the same as the ones in use, and this PC already has the models. Nothing to load."); return; }

        string backup;
        try { backup = _host.Store.Backup(_host.Settings, DateTime.Now); }
        catch (Exception e) { Shell.Error("Couldn't save a copy of the current settings, so nothing was loaded: " + ErrorHints.Explain(e)); return; }
        SettingsTransfer.ApplyInto(_host.Settings, choice.Settings);
        try { Autostart.Set(_host.Settings.StartWithWindows, AppHost.ExePath); }
        catch (Exception e) { Shell.Error("Couldn't change starting with Windows: " + ErrorHints.Explain(e)); }
        _host.Save();
        Load();
        var n = choice.Downloads.Count;
        _host.Activity.Record($"Loaded settings from {Path.GetFileName(path)}" +
                              (n > 0 ? $", downloading {n} {(n == 1 ? "model" : "models")}" : "") + $"; previous settings saved as {Path.GetFileName(backup)}");
        if (n > 0) GetModels?.Invoke(choice.Downloads);
        SavedText = $"Loaded at {DateTime.Now:HH:mm:ss}" +
                    (n > 0 ? $"; {n} {(n == 1 ? "model is" : "models are")} downloading (Models page)" : "") +
                    $". Your previous settings: {Path.GetFileName(backup)}";
        Saved?.Invoke();
    }
}

/// <summary>0.42.0: what the user chose in the Load settings window.</summary>
public sealed record LoadChoice(bool NothingToDo, AppSettings Settings, IReadOnlyList<MoveModel> Downloads);
