using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>How a state reads at a glance: grey, amber, green or red.</summary>
public enum StatusTone { Off, Busy, Good, Bad }

/// <summary>A model to serve: its value (id or GGUF path), friendly name, and grey detail.</summary>
public sealed record ModelChoice(string Value, string Name, string Detail);

/// <summary>
/// One server profile: its settings (saved as you edit; they take effect at the next start),
/// its live state and its log. Self-contained so a list of servers can reuse it.
/// </summary>
public sealed partial class ServerViewModel : ObservableObject
{
    private readonly AppHost _host;
    private string _lastLog = "";
    private ServerState? _lastState;
    private bool _stopRequested;
    private bool _loading;
    private bool _crashed;
    /// <summary>Why it last stopped by itself (read from its log when it stopped), or null.</summary>
    private StopReason? _stopReason;
    /// <summary>When Start was pressed (or a restart began), for <see cref="ApplyStatus"/>.</summary>
    private DateTime _loadingSince;
    private string? _runningCommandLine;
    /// <summary>The command line the running server was started with (for diagnostics).</summary>
    public string? RunningCommandLine => _runningCommandLine;
    private List<GufoLogLine> _allLines = new();
    private readonly CrashGuard _crashGuard = new();

    /// <summary>Most log lines kept in the view.</summary>
    private const int MaxLogLines = 1500;

    public ServerProfile Profile { get; }

    public ServerViewModel(AppHost host, ServerProfile profile)
    {
        _host = host;
        Profile = profile;
        HookNicknames();
        LoadFromProfile();
        RefreshModelNotice();
        host.GpuMemoryChanged += () => { if (IsGufoText) RefreshMemoryCalc(); };
        RefreshMemoryCalc();
    }

    // ---- settings as shown in the form; saved as they change
    [ObservableProperty] private string _model = "";
    [ObservableProperty] private ContextPreset? _selectedContext;
    [ObservableProperty] private string _contextText = "";
    [ObservableProperty] private string _sessionsText = "";
    [ObservableProperty] private string _portText = "";
    /// <summary>Speed-up choice: 0 = Gufo default, 1 = on, 2 = off.</summary>
    [ObservableProperty] private int _speedUpIndex;
    /// <summary>Use the separate MTP file (an optional download) instead of the main weights' MTP part.</summary>
    [ObservableProperty] private bool _useSeparateMtpFile;
    /// <summary>The separate MTP file is installed, so the source can be chosen.</summary>
    [ObservableProperty] private bool _mtpChoiceVisible;
    [ObservableProperty] private string _extraArgs = "";
    [ObservableProperty] private bool _startAutomatically;
    [ObservableProperty] private bool _restartOnCrash;
    [ObservableProperty] private bool _stallTimeout;
    [ObservableProperty] private string _stallSecondsText = "";
    [ObservableProperty] private bool _diskCache;
    [ObservableProperty] private string _diskCacheDir = "";
    [ObservableProperty] private string _diskCacheGbText = "";
    [ObservableProperty] private string _validationText = "";
    [ObservableProperty] private bool _pendingRestart;

    public static readonly ContextPreset CustomContext = new("Custom", -1);
    public IReadOnlyList<ContextPreset> ContextChoices { get; } = Display.ContextPresets.Append(CustomContext).ToList();
    public bool IsCustomContext => SelectedContext == CustomContext;

    public ObservableCollection<ModelChoice> ModelChoices { get; } = new();

    // ---- live state
    [ObservableProperty] private ServerState _state = ServerState.Stopped;
    [ObservableProperty] private string _stateLabel = "Checking";
    [ObservableProperty] private StatusTone _stateTone = StatusTone.Off;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowStatusDetail))] private string _statusDetail = "";
    /// <summary>The log line a crash explanation came from, as the status line's tooltip (null for none).</summary>
    [ObservableProperty] private string? _statusDetailTip;
    /// <summary>0.52.0: the guide section explaining why it stopped, or null when it didn't crash.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasStopGuide), nameof(StopGuideUrl), nameof(StopGuideTip))] private string? _stopGuide;
    public bool HasStopGuide => StopGuide is not null;
    public string? StopGuideUrl => StopGuide is null ? null : StopReasons.GuideUrl(StopGuide);
    /// <summary>Says where the link goes before it's clicked.</summary>
    public string? StopGuideTip => StopGuideUrl is { } u ? "Opens Gufo Manager's guide on GitHub in your browser:\n" + u : null;

    [RelayCommand]
    private void OpenStopGuide()
    {
        if (StopGuideUrl is { } url) Shell.OpenUrl(url);
    }
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ConnectForCommand)), NotifyPropertyChangedFor(nameof(ConnectTip))] private string _servedModel = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ConnectForCommand)), NotifyPropertyChangedFor(nameof(ConnectTip))] private int? _servedContext;
    [ObservableProperty] private bool _busy;

    // ---- log
    public ObservableCollection<GufoLogLine> LogLines { get; } = new();
    [ObservableProperty] private LogFilter _logFilter = LogFilter.All;
    [ObservableProperty] private bool _hideStatusChecks = true;

    public string Name => Profile.Name;
    public string KindName => Profile.Kind.DisplayName();
    public bool IsText => Profile.Kind == ServerKind.Llm;
    /// <summary>An extra server (speech, voice, embeddings...), not a text one.</summary>
    public bool IsExtra => !IsText;

    /// <summary>Picked on the Overview, for the Settings and Log sub-pages.</summary>
    /// <summary>0.59.0: the chosen server's card also shows its address, GPU memory and the apps using it.</summary>
    [ObservableProperty] private bool _isSelected;

    private static readonly IReadOnlyList<KeyValuePair<int, string>> AllIdleChoices =
        IdleStop.Choices.Select(m => new KeyValuePair<int, string>(m, IdleStop.Describe(m))).ToList();
    public IReadOnlyList<KeyValuePair<int, string>> IdleChoices => AllIdleChoices;

    /// <summary>Stop it after this many minutes unused; 0 never. Offered for extra servers only.</summary>
    public int StopWhenIdleMinutes
    {
        get => Profile.StopWhenIdleMinutes;
        set { if (Profile.StopWhenIdleMinutes == value) return; Profile.StopWhenIdleMinutes = value; OnPropertyChanged(); _host.Save(); }
    }

    /// <summary>The Overview card's title: "Text  ·  Qwen4 35B-A3B".</summary>
    /// <summary>0.59.2: by type only ("Text"), like the other servers' cards; the model is on the line under it.</summary>
    public string CardTitle => IsText ? "Text" : KindName;
    public string BaseUrl => $"http://127.0.0.1:{Profile.Port}{Profile.ApiPath}";

    /// <summary>Ports the other gufo servers use, so this one isn't moved onto one of them.</summary>
    public Func<IReadOnlyCollection<int>>? OtherPorts { get; set; }
    public string LogFile => _host.Settings.LogFileFor(Profile);
    public bool IsRunning => State != ServerState.Stopped;
    public bool IsManagedRunning => State is ServerState.Starting or ServerState.Running;
    public bool MtpAvailable => _host.Servers.SupportsDraft(Model);
    /// <summary>The speed-up tile: Gufo text servers, except those of the user's own model (its card sets the speed-up).</summary>
    public bool ShowSpeedUpTile => IsGufoText && Core.Models.OwnModels.Find(Profile.OwnModel) is null;
    /// <summary>The folder used when none is typed, shown as the field's hint.</summary>
    public string DefaultDiskCacheDir => _host.Servers.DiskCacheDirFor(new ServerProfile());
    public string ToggleText => IsManagedRunning ? "Stop" : "Start";

    /// <summary>"Used by Hermes (2)", "Last used by Hermes, 5 min ago", or "" (set by the poll).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasUsedBy), nameof(ShowStatusDetail))] private string _usedByText = "";
    public bool HasUsedBy => UsedByText.Length > 0;

    /// <summary>True while a restart waits for requests in progress to finish.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowStatusDetail))] private bool _waitingForRequests;
    /// <summary>The card shows the detail line instead of "used by", except while waiting to restart (then both).</summary>
    public bool ShowStatusDetail => StatusDetail.Length > 0 && (!HasUsedBy || WaitingForRequests);
    partial void OnUsedByTextChanged(string value)
    {
        if (value.Length > 0 && char.IsLower(value[0])) UsedByText = char.ToUpper(value[0]) + value[1..];
    }

    /// <summary>Asks first when programs are connected right now; true to go ahead.</summary>
    private bool OkToCutOff(string action)
    {
        var open = OpenRequestsNow();
        var lines = new[]
        {
            open.Count > 0 ? $"{GufoLog.Describe(open)}: {(action == "Stop" ? "stopping" : "restarting")} now cuts {(open.Count == 1 ? "it" : "them")} off." : "",
            _host.Users.Warning(Profile.Port) ?? "",
        }.Where(x => x.Length > 0).ToList();
        return lines.Count == 0 || Shell.Confirm($"{action} the {Name} server?\n\n{string.Join("\n\n", lines)}", $"{action} server");
    }

    /// <summary>Requests the server is answering now, from the end of its log.</summary>
    private IReadOnlyList<OpenRequest> OpenRequestsNow()
    {
        RefreshLog();
        return GufoLog.OpenRequests(_allLines);
    }

    /// <summary>"Working on 1 request · 45 s · for Hermes (1)" or "Last answer at 16:49: 530 tokens, 68 tokens/s" (from the log).</summary>
    [ObservableProperty] private string _activityText = "";

    /// <summary>Updates the activity line from the log read last (the poll calls it while the Run page shows).</summary>
    public void UpdateActivity(DateTime now)
    {
        bool running = State == ServerState.Running;
        var last = running ? GufoLog.LastFinished(_allLines) : null;
        ActivityText = running ? GufoLog.Activity(GufoLog.OpenRequests(_allLines), last, now) : "";
        var meter = IsText ? ContextMeter.Describe(last, ServedContext) : null;
        ContextMeterText = meter?.Text ?? "";
        ContextNearLimit = meter?.NearLimit == true;
    }

    /// <summary>"Last request: 41k of 128k context (32%)" on a text server's card, with a warning near the limit.</summary>
    [ObservableProperty] private string _contextMeterText = "";
    [ObservableProperty] private bool _contextNearLimit;

    // ---- "Stopped · Undo": after a Stop, starting it again is one click for a few seconds
    public static readonly TimeSpan UndoFor = TimeSpan.FromSeconds(10);
    private DateTime _undoUntil;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowUndo))] private bool _canUndo;
    public bool ShowUndo => CanUndo && State == ServerState.Stopped;

    /// <summary>Ends the Undo offer once its time is up.</summary>
    public void ExpireUndo(DateTime now) { if (CanUndo && now > _undoUntil) CanUndo = false; }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task UndoStopAsync()
    {
        CanUndo = false;
        if (State == ServerState.Stopped) await StartAsync();
    }

    /// <summary>How long a restart waits for requests in progress before it goes ahead anyway.</summary>
    public static readonly TimeSpan WaitForRequests = TimeSpan.FromMinutes(2);

    /// <summary>The model's friendly name, for the header.</summary>
    /// <summary>The model for people: its nickname (0.59.2) when it has one, else its name.</summary>
    public string ModelName => Core.Settings.ModelNicknames.For(_host.Settings, Profile.Model) ?? FullModelName;
    /// <summary>Redesign: the setup's own name ("Qwen4 35B", "Qwen4 35B · long"), for titles and the sidebar's foot.</summary>
    public string SetupName => Profile.NicknameChosen && Profile.Nickname.Length > 0 ? Profile.Nickname
                             : Profile.Name.Length > 0 && Profile.Name != Core.Settings.SettingsStore.DefaultTextServer().Name ? Profile.Name : ModelName;
    /// <summary>Redesign: the name apps send for this setup (its nickname).</summary>
    public string AppName => Profile.Nickname;
    public bool IsDefaultSetup => Profile.IsDefaultSetup;
    public bool AutoPort => Profile.AutoPort;
    /// <summary>One line under the model: the setup's name for apps and whether the model's own name means it.</summary>
    public string SetupLine => Profile.Nickname.Length == 0 ? ""
        : Profile.IsDefaultSetup ? $"Apps send \"{Profile.Nickname}\" or the model's own name for these settings. They're the default for this model."
        : $"Apps send \"{Profile.Nickname}\" for these settings. The model's own name means its default settings.";
    /// <summary>The setup's name, default or port changed elsewhere: redo what shows them.</summary>
    public void SetupChanged()
    {
        foreach (var n in new[] { nameof(SetupName), nameof(AppName), nameof(IsDefaultSetup), nameof(AutoPort), nameof(SetupLine), nameof(CardTitle) }) OnPropertyChanged(n);
    }
    /// <summary>The model's own name, whatever its nickname.</summary>
    public string FullModelName => ModelChoices.FirstOrDefault(c => c.Value == Profile.Model)?.Name
                               ?? (ServerArgs.IsGgufPath(Profile.Model) ? Path.GetFileNameWithoutExtension(Profile.Model) : Profile.Model);

    // ---- Gufo's defaults and the user's changes from them
    /// <summary>What the running server settled on, read from Gufo's load_completed log line.</summary>
    [ObservableProperty] private string _runningWithText = "";
    /// <summary>"GPU 38.8 / 115.7 GB" for the header, while the server runs.</summary>
    [ObservableProperty] private string _gpuText = "";
    /// <summary>The Reliability section's folded summary ("restart on crash on, hang timeout off").</summary>
    [ObservableProperty] private string _advancedSummary = "";
    private LoadSummary? _lastLoad;

    /// <summary>Redesign: the context the running server loaded with, from Gufo's log; null while stopped or not known.</summary>
    public int? LoadedContext => State == ServerState.Running ? _lastLoad?.Context : null;

    /// <summary>0.59.2: GPU memory the running server's log says it uses (bytes), else null.</summary>
    public long? LogGpuBytes => State == ServerState.Running && _lastLoad?.GpuUsedMiB is { } g ? g * 1048576L : null;

    /// <summary>What the running server loaded with, from Gufo's log; nothing while it's stopped or loading.</summary>
    private void UpdateLoadTexts()
    {
        var load = State == ServerState.Running ? _lastLoad : null;
        // 0.59.2: with nothing changed, one line says both (the badge "at Gufo's default" beside "128k context" read as a contradiction)
        RunningWithText = load is null ? "" :
            (HasChanges || Profile.IsOtherEngine ? "Running with: " : "Running with Gufo's defaults: ") + string.Join(", ", new[]
            {
                load.Context is { } c ? $"{Display.ContextShort(c)} context" : null,
                load.Sessions is { } n ? (n == 1 ? "1 session" : $"{n} sessions") : null,
                load.Speculative is { } sp ? sp switch
                {
                    "off" => "speed-up off",
                    "mtp" => "speed-up MTP",
                    "dflash2" => "speed-up DFlash2",
                    "dspark" => "speed-up DSpark",
                    _ => $"speed-up {sp}",
                } : null,
                load.GpuUsedMiB is { } g ? $"{g / 1024.0:0.0} GB GPU memory in use" : null,
            }.Where(x => x is not null)) + " (from Gufo's log).";
        if (!HasChanges && !Profile.IsOtherEngine) ChangedText = RunningWithText.Length > 0 ? "" : "Every option is at Gufo's default.";
        GpuText = load?.GpuUsedMiB is { } used
            ? (load.GpuTotalMiB is { } total ? $"GPU {used / 1024.0:0.0} / {total / 1024.0:0.0} GB" : $"GPU {used / 1024.0:0.0} GB")
            : "";
        // Windows doesn't report this GPU's total memory; Gufo's load line does. Remembered for the memory planner.
        if (_lastLoad?.GpuTotalMiB is { } t && t > 0 && t * 1048576L != _host.Settings.GpuTotalBytes)
        {
            _host.Settings.GpuTotalBytes = t * 1048576L;
            _host.Save();
        }
    }
    [ObservableProperty] private string _changedText = "";
    [ObservableProperty] private bool _hasChanges;
    [ObservableProperty] private bool _contextChanged;
    [ObservableProperty] private bool _sessionsChanged;
    [ObservableProperty] private bool _speedUpChanged;
    [ObservableProperty] private string _speedUpDefaultText = "";

    /// <summary>The speed-up choices, in <see cref="SpeedUpIndex"/> order.</summary>
    public IReadOnlyList<string> SpeedUpChoices { get; } = new[] { "Gufo default", "On", "Off" };

    private void RefreshChanges()
    {
        var c = Profile.ChangesFromGufoDefaults();
        HasChanges = c.Count > 0 && !Profile.IsOtherEngine;
        ChangedText = Profile.IsOtherEngine ? EngineNote + "." :
            HasChanges ? "Changed from Gufo's defaults: " + string.Join(", ", c) + "."
            : State == ServerState.Running && _lastLoad is not null ? "" : "Every option is at Gufo's default.";
        UpdateLoadTexts();   // its first words depend on whether anything changed
        ContextChanged = Profile.Context > 0;
        SessionsChanged = Profile.Sessions > 0;
        SpeedUpChanged = Profile.Mtp is not null;
        AdvancedSummary = Profile.IsOtherEngine ? (string.IsNullOrWhiteSpace(Profile.ExtraArgs) ? "extra options for the engine" : "extra options set")
            : IsText
            ? string.Join(", ", new[]
            {
                Profile.StallTimeout ? $"stops if it hangs {Profile.StallTimeoutSeconds} s" : "hang timeout: off",
                Profile.DiskCache ? "prompt cache on disk" : null,
                string.IsNullOrWhiteSpace(Profile.ExtraArgs) ? null : "extra options",
            }.Where(x => x is not null))
            : string.Join(", ", new[]
            {
                Profile.Npu && ShowNpu ? "on the NPU" : null,
                string.IsNullOrWhiteSpace(Profile.ExtraArgs) ? "extra options" : "extra options set",
            }.Where(x => x is not null));
        bool rec;
        try { rec = _host.Servers.RecommendsDraft(Profile.Model); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { rec = false; }
        SpeedUpDefaultText = MtpAvailable
            ? Core.Util.Display.DefaultNote(Profile.Mtp, rec)
            : "This model has no draft model";
    }

    [RelayCommand] private void ResetContext() => SelectedContext = ContextChoices.First(c => c.Tokens == 0);
    [RelayCommand] private void ResetSessions() => SessionsText = "";
    [RelayCommand] private void ResetSpeedUp() => SpeedUpIndex = 0;

    [RelayCommand]
    private void ResetToGufoDefaults()
    {
        if (!UndoBar.Instance.Proceed("Put this server's options back to Gufo's defaults?\n\n" +
                           "Changed now: " + string.Join(", ", Profile.ChangesFromGufoDefaults()) + ".\n\n" +
                           "The model, port and the start and restart options stay. A running server keeps its settings until it restarts.",
                           "Reset to Gufo defaults")) return;
        var changed = string.Join(", ", Profile.ChangesFromGufoDefaults());
        var before = Profile.Clone();
        Profile.ResetGufoOptions();
        _host.Save();
        LoadFromProfile();
        UpdatePendingRestart();
        UndoBar.Instance.Offer($"{Name}: options back to Gufo's defaults (was {changed}).", () =>
        {
            Profile.RestoreGufoOptions(before);
            _host.Save();
            LoadFromProfile();
            UpdatePendingRestart();
        });
    }

    /// <summary>Call when the catalog has been (re)read, so MTP and model names follow it.</summary>
    public void CatalogChanged()
    {
        OnPropertyChanged(nameof(MtpAvailable));
        RefreshChanges();
        FillModelChoices();
        UpdatePendingRestart();
    }

    /// <summary>A GGUF file picked by hand rather than a model Gufo installed: Gufo's quality reports don't cover it.</summary>
    public bool ModelIsHandPicked => ServerArgs.IsGgufPath(Model);

    private static string OwnSpeedUp(Core.Models.OwnModel m) => m.SpeedUp switch
    {
        Core.Models.OwnModels.Mtp => "MTP from the file",
        Core.Models.OwnModels.DFlash2 => "DFlash2 with " + System.IO.Path.GetFileName(m.Drafter),
        _ => "off",
    };
    public string HandPickedText => Core.Models.OwnModels.Find(Profile.OwnModel) is { } own
        ? $"Your model {own.Name}: speed-up {OwnSpeedUp(own)}, samplers {Core.Models.OwnModels.DescribeSampling(own.Sampling)}. Change them in Models > Bring your own model; they apply at the next start."
        : Core.Models.RetiredDownloads.ForFileName(Model) is { } x
        ? $"An older Experimental download, not provided or supported by Gufo: tested by Gufo Manager to load with Gufo {x.TestedWith}, and {QualityReports.NotChecked}. Gufo's catalog now has its own build, {x.SupersededBy}."
        : $"A GGUF file you picked: {QualityReports.NotChecked}.";
    /// <summary>Gufo's quality report for the chosen model, when Gufo publishes one.</summary>
    public string? ModelQualityUrl => ModelIsHandPicked ? null : QualityReports.Url(_host.Servers.Catalog?.Find(Model));
    public bool HasModelQuality => ModelQualityUrl is not null;
    [RelayCommand] private void OpenModelQuality() { if (ModelQualityUrl is { } u) Shell.OpenUrl(u); }
    private void NotifyQuality() { OnPropertyChanged(nameof(ModelIsHandPicked)); OnPropertyChanged(nameof(HandPickedText)); OnPropertyChanged(nameof(ModelQualityUrl)); OnPropertyChanged(nameof(HasModelQuality)); }

    partial void OnModelChanged(string value)
    {
        NotifyQuality();
        OnPropertyChanged(nameof(MtpAvailable));
        Save();
        RefreshModelNotice();
    }

    partial void OnSelectedContextChanged(ContextPreset? value)
    {
        OnPropertyChanged(nameof(IsCustomContext));
        if (value is not null && value != CustomContext) ContextText = value.Tokens.ToString();
        Save();
    }

    partial void OnContextTextChanged(string value) => Save();
    partial void OnSessionsTextChanged(string value) => Save();
    partial void OnPortTextChanged(string value) => Save();
    partial void OnSpeedUpIndexChanged(int value) => Save();
    partial void OnUseSeparateMtpFileChanged(bool value) => Save();
    partial void OnServedModelChanged(string value) { MeasureSpeedCommand.NotifyCanExecuteChanged(); QualityRunCommand.NotifyCanExecuteChanged(); OnPropertyChanged(nameof(QualityEstimate)); OnPropertyChanged(nameof(ModelForApps)); }

    /// <summary>
    /// 0.59.2: the model name apps must send: what the running server reports, else the name it answered to the last
    /// time it ran this model; "" when it never has (Gufo's name isn't the install id, so it can't be guessed).
    /// </summary>
    public string ModelForApps => ServedModel.Length > 0 ? ServedModel : Profile.KnownServedName ?? "";

    /// <summary>Keeps the served name with the server's settings (saved only when it changed).</summary>
    private void RememberServedName()
    {
        if (ServedModel.Length == 0 || (Profile.LastServedModel == ServedModel && Profile.LastServedFor == Profile.Model)) return;
        Profile.LastServedModel = ServedModel;
        Profile.LastServedFor = Profile.Model;
        _host.Save();
    }
    partial void OnStartAutomaticallyChanged(bool value) => Save();
    partial void OnRestartOnCrashChanged(bool value) => Save();
    partial void OnStallTimeoutChanged(bool value) => Save();
    partial void OnStallSecondsTextChanged(string value) => Save();
    partial void OnDiskCacheChanged(bool value) => Save();
    partial void OnDiskCacheDirChanged(string value) => Save();
    partial void OnDiskCacheGbTextChanged(string value) => Save();

    partial void OnExtraArgsChanged(string value)
    {
        if (_loading) return;
        if (ExposesToNetwork(value) && !ExposesToNetwork(Profile.ExtraArgs) &&
            !Shell.ConfirmRisky("These options make the server reachable from other devices on your network, not just this PC.\n\n" +
                           "Anyone who can reach it can use your model. Windows Firewall will ask about gufo.exe: allow Private networks only, never Public.\n\n" +
                           "Use these options?"))
        {
            // Put the saved options back (after this change notification has finished).
            System.Windows.Application.Current.Dispatcher.BeginInvoke(() => { _loading = true; ExtraArgs = Profile.ExtraArgs; _loading = false; });
            return;
        }
        Save();
    }

    partial void OnStateChanged(ServerState value)
    {
        UpdateLoadTexts();
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsManagedRunning));
        OnPropertyChanged(nameof(ToggleText));
        OnPropertyChanged(nameof(ShowUndo));
        if (value != ServerState.Running) ActivityText = "";
        RefreshCommands();
    }

    partial void OnLogFilterChanged(LogFilter value) => ApplyLogFilter(reset: true);
    partial void OnHideStatusChecksChanged(bool value) => ApplyLogFilter(reset: true);

    // ---- Log search: text or a request id ("r21"), a time range, and export of the lines shown
    [ObservableProperty] private string _logSearch = "";
    /// <summary>0 everything, 1 the last 15 minutes, 2 the last hour, 3 today.</summary>
    [ObservableProperty] private int _logRangeIndex;
    partial void OnLogSearchChanged(string value) => ApplyLogFilter(reset: true);
    partial void OnLogRangeIndexChanged(int value) => ApplyLogFilter(reset: true);
    private DateTime? LogSince(DateTime now) => LogRangeIndex switch { 1 => now.AddMinutes(-15), 2 => now.AddHours(-1), 3 => now.Date, _ => null };

    [RelayCommand]
    private void ExportLogLines()
    {
        if (LogLines.Count == 0) { Shell.Info("No lines are shown."); return; }
        var path = Shell.PickSaveFile("Export the shown log lines", "Text files (*.txt)|*.txt", $"{Name}-log-{DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}.txt", null);
        if (path is null) return;
        try { File.WriteAllLines(path, LogLines.Select(l => l.Text)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error("Couldn't save the lines: " + e.Message); }
    }

    /// <summary>Shows the profile again after it was changed elsewhere (Settings → Reset to defaults).</summary>
    public void ReloadFromProfile() { LoadFromProfile(); UpdatePendingRestart(); }

    /// <summary>
    /// Manage review L4: an agent or another device changed these settings (<see cref="SetupEdits.SafeKeys"/>, "name"):
    /// only their fields are reloaded, so what the user is typing in the others stays.
    /// </summary>
    public void ReloadFields(IReadOnlyCollection<string> keys)
    {
        _loading = true;
        if (keys.Contains("context"))
        {
            SelectedContext = ContextChoices.FirstOrDefault(c => c.Tokens == Profile.Context) ?? CustomContext;
            ContextText = Profile.IsOtherEngine && Profile.Context == 0 ? "" : Profile.Context.ToString(CultureInfo.CurrentCulture);
        }
        if (keys.Contains("sessions")) SessionsText = Profile.Sessions > 0 ? Profile.Sessions.ToString(CultureInfo.CurrentCulture) : "";
        if (keys.Contains("mtp")) SpeedUpIndex = Profile.Mtp switch { null => 0, true => 1, false => 2 };
        if (keys.Contains("restartOnCrash")) RestartOnCrash = Profile.RestartOnCrash;
        if (keys.Contains("npu")) Npu = Profile.Npu;
        if (keys.Contains("stopWhenIdleMinutes")) OnPropertyChanged(nameof(StopWhenIdleMinutes));
        _loading = false;
        if (keys.Contains("name")) SetupChanged();
        RefreshChanges();
        NpuChanged();
        UpdatePendingRestart();
    }

    private void LoadFromProfile()
    {
        _loading = true;
        Model = Profile.Model;
        SelectedContext = ContextChoices.FirstOrDefault(c => c.Tokens == Profile.Context) ?? CustomContext;
        ContextText = Profile.IsOtherEngine && Profile.Context == 0 ? "" : Profile.Context.ToString(CultureInfo.CurrentCulture);
        SessionsText = Profile.Sessions > 0 ? Profile.Sessions.ToString(CultureInfo.CurrentCulture) : "";
        PortText = Profile.Port.ToString(CultureInfo.CurrentCulture);
        SpeedUpIndex = Profile.Mtp switch { null => 0, true => 1, false => 2 };
        UseSeparateMtpFile = Profile.UseSeparateMtpFile;
        ExtraArgs = Profile.ExtraArgs;
        StartAutomatically = Profile.StartAutomatically;
        RestartOnCrash = Profile.RestartOnCrash;
        StallTimeout = Profile.StallTimeout;
        StallSecondsText = Profile.StallTimeoutSeconds.ToString(CultureInfo.CurrentCulture);
        DiskCache = Profile.DiskCache;
        DiskCacheDir = Profile.DiskCacheDir;
        DiskCacheGbText = Profile.DiskCacheGb.ToString(CultureInfo.CurrentCulture);
        Npu = Profile.Npu;
        _loading = false;
        RefreshChanges();
        NpuChanged();
    }

    /// <summary>
    /// Copies the form into the profile and saves it. Invalid values are explained under the
    /// form and not saved; the server keeps its current settings until it restarts.
    /// </summary>
    private void Save()
    {
        if (_loading) return;
        var problems = new List<string>();
        int ctx = 0;
        if (!(Profile.IsOtherEngine && ContextText.Trim().Length == 0) && (!int.TryParse(ContextText.Trim(), out ctx) || ctx < 0))
            problems.Add(Profile.IsOtherEngine ? "Context must be a number of tokens, or empty for the engine's default." : "Context must be a number of tokens, for example 131072.");
        int sessions = 0;
        if (SessionsText.Trim().Length > 0 && (!int.TryParse(SessionsText.Trim(), out sessions) || sessions is < 0 or > 64)) problems.Add("Sessions must be a number from 1 to 64, or empty for Gufo's default.");
        if (!int.TryParse(PortText.Trim(), out var port) || port is < 1024 or > 65535) problems.Add("Port must be between 1024 and 65535.");
        else if (port != Profile.Port && OtherPorts?.Invoke().Contains(port) == true) problems.Add($"Port {port} is used by another Gufo server (see Other servers below); choose a different one.");
        if (Model.Trim().EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) && GgufFiles.IsMmproj(Model.Trim()))
            problems.Add("The model is a vision part (mmproj), not a model: choose the model's own GGUF file with Browse (any part of a split model).");
        if (string.IsNullOrWhiteSpace(Model) && !(Profile.IsOtherEngine && EngineDef is { } ed && !Engines.NeedsModel(ed))) problems.Add("Choose a model.");
        int stall = Profile.StallTimeoutSeconds;
        if (StallTimeout && (!int.TryParse(StallSecondsText.Trim(), out stall) || stall < ServerArgs.MinStallSeconds || stall > 3600))
            problems.Add($"The hang time must be {ServerArgs.MinStallSeconds} to 3600 seconds.");
        int cacheGb = Profile.DiskCacheGb;
        if (DiskCache && (!int.TryParse(DiskCacheGbText.Trim(), out cacheGb) || cacheGb is < 1 or > 1024))
            problems.Add("The prompt cache size must be 1 to 1024 GB.");
        if (DiskCache && DiskCacheDir.Trim().Length > 0 && !Path.IsPathFullyQualified(DiskCacheDir.Trim()))
            problems.Add("The prompt cache folder must be a full path, for example D:\\gufo-cache.");
        ValidationText = string.Join("  ", problems);
        if (problems.Count > 0) return;

        Profile.Model = Model.Trim();
        Profile.Context = ctx;
        Profile.Sessions = sessions;
        if (port != Profile.Port) Profile.AutoPort = false;   // a port typed by hand stays as typed
        Profile.Port = port;
        Profile.Mtp = SpeedUpIndex switch { 1 => true, 2 => false, _ => null };
        Profile.UseSeparateMtpFile = UseSeparateMtpFile;
        Profile.ExtraArgs = ExtraArgs.Trim();
        Profile.StartAutomatically = StartAutomatically;
        Profile.RestartOnCrash = RestartOnCrash;
        Profile.StallTimeout = StallTimeout;
        if (StallTimeout) Profile.StallTimeoutSeconds = stall;
        Profile.DiskCache = DiskCache;
        Profile.DiskCacheDir = DiskCacheDir.Trim();
        if (DiskCache) Profile.DiskCacheGb = cacheGb;
        Profile.Npu = Npu;
        _host.Save();
        NpuChanged();
        RefreshChanges();
        OnPropertyChanged(nameof(BaseUrl));
        OnPropertyChanged(nameof(ModelName)); OnPropertyChanged(nameof(SetupName)); OnPropertyChanged(nameof(CardTitle));
        if (IsOtherEngine) OnPropertyChanged(nameof(EngineCommandText));
        UpdatePendingRestart();
        RefreshMemoryCalc();
    }

    /// <summary>Whether the running server was started with different settings from the saved ones.</summary>
    /// <summary>Which MTP file the server uses (or will use), shown under the MTP option.</summary>
    [ObservableProperty] private string _mtpText = "";
    /// <summary>Gufo offers a separate MTP file for this model that isn't installed.</summary>
    [ObservableProperty] private bool _mtpOfferVisible;
    [ObservableProperty] private string _mtpOfferText = "";
    private bool _mtpDownloadRequested;
    private string _offeredRole = "mtp";

    /// <summary>Asks the Models page to download one optional part (model id, role).</summary>
    public event Action<string, string>? AddPartRequested;

    [RelayCommand]
    private void DownloadMtpFile()
    {
        _mtpDownloadRequested = true;
        AddPartRequested?.Invoke(Profile.Model, _offeredRole);
        UpdateMtpSource();
    }

    private void UpdateMtpSource()
    {
        if (Profile.IsOtherEngine) { MtpText = ""; return; }
        MtpSource src;
        try { src = _host.Servers.DescribeMtp(Profile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { src = new MtpSource(MtpSourceKind.None, null, null); }
        var inUse = IsManagedRunning ? ServerArgs.DraftFileIn(_runningCommandLine) : null;
        bool runningOld = inUse is not null && src.File is not null && !string.Equals(Path.GetFullPath(inUse), Path.GetFullPath(src.File), StringComparison.OrdinalIgnoreCase);
        // Running without a draft model, but one would be used now (e.g. started before DFlash2 support).
        bool runningWithout = IsManagedRunning && _runningCommandLine is not null && inUse is null && src.File is not null;
        // Short status lines (the details are in the speed-up's ⓘ).
        MtpText = src.Kind switch
        {
            MtpSourceKind.SeparateFile when runningOld => "MTP: switches to the separate file at the next restart",
            MtpSourceKind.SeparateFile => "MTP: the separate file",
            MtpSourceKind.MainWeights => "MTP: from the main weights",
            MtpSourceKind.HandPicked => "MTP: from the GGUF file itself",
            MtpSourceKind.DFlash2 => "Draft model: DFlash2",
            MtpSourceKind.DSpark => "Draft model: DSpark",
            _ => "",
        };
        if (runningWithout && MtpText.Length > 0) MtpText += " (at the next restart; running without it now)";
        MtpChoiceVisible = src.SeparateInstalled;
        if (src.Kind == MtpSourceKind.MainWeights && src.SeparateInstalled && runningOld) MtpText = "MTP: switches to the main weights at the next restart";
        bool downloading = _mtpDownloadRequested && src.Offered is not null;
        if (src.Offered is null) _mtpDownloadRequested = false;
        _offeredRole = src.Offered?.Role ?? "mtp";
        var partName = src.Offered is { } op ? ModelParts.Describe(op.Role) : "";
        if (partName.StartsWith("Separate", StringComparison.Ordinal)) partName = "s" + partName[1..];
        MtpOfferVisible = src.Offered is not null && !downloading;
        MtpOfferText = src.Offered is { } o
            ? (src.Kind == MtpSourceKind.None
                ? $"Needs the {partName} ({Format.Size(o.Bytes)}), not installed."
                : $"A separate MTP file is offered ({Format.Size(o.Bytes)}).")
            : "";
        if (downloading) MtpText = (MtpText + $" · downloading the {partName} (Models page)").Trim(' ', '·');
    }

    private void UpdatePendingRestart()
    {
        UpdateMtpSource();
        if (!IsManagedRunning || _runningCommandLine is null) { PendingRestart = false; return; }
        // Working out the MTP file needs the catalog; until it's read, don't guess.
        if (!Profile.IsOtherEngine && _host.Servers.Catalog is null && Profile.Mtp != false && !ServerArgs.IsGgufPath(Profile.Model)) { PendingRestart = false; return; }
        try { PendingRestart = !ServerArgs.SameArguments(_runningCommandLine, _host.Servers.ArgumentsFor(Profile)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { PendingRestart = false; }
        RestartCommand.NotifyCanExecuteChanged();
    }

    /// <summary>A --host option that isn't this PC only (127.0.0.1 / localhost / ::1).</summary>
    private static bool ExposesToNetwork(string extraArgs)
    {
        var a = ServerArgs.Split(extraArgs);
        for (int i = 0; i < a.Count; i++)
        {
            string? host = a[i] == "--host" && i + 1 < a.Count ? a[i + 1]
                : a[i].StartsWith("--host=", StringComparison.Ordinal) ? a[i]["--host=".Length..] : null;
            if (host is not null && !ServerArgs.IsThisDevice(host)) return true;   // 127.0.0.2 is this PC too
        }
        return false;
    }

    public void FillModelChoices()
    {
        var s = _host.Settings;
        var current = Model;
        var catalog = _host.Servers.Catalog;
        var choices = new List<ModelChoice>();
        var man = Profile.IsOtherEngine ? null : InstalledManifest.Load(s.ModelsDir);
        if (Profile.IsOtherEngine) choices.AddRange(EngineModelChoices());
        else if (man is not null)
            foreach (var m in man.ServableBy(Profile.Kind))
            {
                var desc = catalog?.Models.FirstOrDefault(c => c.Id == m.Id)?.Description;
                var variant = Display.ModelVariant(desc);
                choices.Add(new ModelChoice(m.Id, Display.ModelName(m.Id, desc), variant.Length > 0 ? $"{m.Id}  ·  {variant}" : m.Id));
            }
        if (!Profile.IsOtherEngine && Profile.Kind == ServerKind.Llm && Directory.Exists(s.GgufDir))
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(s.GgufDir, "*.gguf", SearchOption.AllDirectories)
                             .Where(f => !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"-0000[2-9]-of-|^mmproj|^mtp-", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                    choices.Add(GgufChoice(f));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        // A new server (no model yet) gets the first installed Gufo model it can serve.
        var autoPick = current.Length == 0 && man is not null ? choices.FirstOrDefault(c => !ServerArgs.IsGgufPath(c.Value))?.Value : null;
        if (current.Length > 0 && choices.All(c => c.Value != current))
            choices.Add(ServerArgs.IsGgufPath(current) ? GgufChoice(current)
                        : Profile.IsOtherEngine ? new ModelChoice(current, Path.GetFileName(current.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : current, current)
                        : new ModelChoice(current, current, "not installed"));

        _loading = true;
        ModelChoices.Clear();
        foreach (var c in choices) ModelChoices.Add(c);
        NotifyQuality();
        Model = "";          // re-select, so the ComboBox shows the refreshed item
        Model = current;
        _loading = false;
        if (autoPick is not null) Model = autoPick;   // saved like a choice the user made
        OnPropertyChanged(nameof(ModelName)); OnPropertyChanged(nameof(SetupName)); OnPropertyChanged(nameof(CardTitle));        UpdatePendingRestart();   // installed parts may have changed (e.g. a separate MTP file)

    }

    /// <summary>How long loading takes: Gufo's own models load in seconds; another engine reads the whole file first.</summary>
    private string LoadingHint => IsOtherEngine
        ? $" {EngineName} reads the whole model first: a large one can take a few minutes. The log shows progress."
        : " This usually takes 10 to 20 seconds; the log shows progress.";

    private static ModelChoice GgufChoice(string path) =>
        Core.Models.RetiredDownloads.ForFileName(path) is { } x
            ? new(path, x.Name + " (experimental)", "Not from Gufo's catalog  ·  " + Path.GetDirectoryName(path))
            : new(path, Engines.ModelName(path),
                  (GgufFiles.Parts(path) is > 1 and var n ? $"GGUF file, {n} parts" : "GGUF file") + "  ·  " + Path.GetDirectoryName(path));

    private bool NotBusy() => !Busy;
    private bool CanRestart() => !Busy && IsManagedRunning;

    /// <summary>Start or Stop, depending on the state.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    public async Task ToggleAsync()
    {
        if (State == ServerState.External) { Shell.Info(StatusDetail); return; }
        if (State == ServerState.Stopped) await StartAsync();
        else if (OkToCutOff("Stop")) await StopAsync();
    }

    /// <summary>After a crash: offer to check the model's files (damaged files can make it crash).</summary>
    [ObservableProperty] private bool _crashCheckOffered;
    public event Action<string>? CheckModelRequested;

    [RelayCommand]
    private void CheckModelFiles()
    {
        CrashCheckOffered = false;
        CheckModelRequested?.Invoke(Profile.Model);
        StatusDetail = "It stopped by itself. Checking the model's files; the result shows on the Models page.";
    }

    /// <summary>Asks before starting a model whose last file check failed.</summary>
    /// <summary>The model's files failed their last check (a start would ask first).</summary>
    public bool FailedLastCheck => _host.Checks.Get(Profile.Model) is { Ok: false };

    private bool OkToRunModel()
    {
        if (_host.Checks.Get(Profile.Model) is not { Ok: false } c) return true;
        return Shell.Confirm($"{ModelName}'s files failed their last check ({c.Time:yyyy-MM-dd HH:mm}):\n\n   " +
            string.Join("\n   ", c.Problems.DefaultIfEmpty(c.Summary)) +
            "\n\nIt may not load, or may give wrong answers. Use Download again on the Models page to repair it.\n\nStart it anyway?", "Damaged model files");
    }

    /// <summary>For a profile switch (the preview already asked): stop, with no question.</summary>
    public Task StopForSwitchAsync() => IsManagedRunning && !Busy ? StopAsync() : Task.CompletedTask;

    /// <summary>
    /// For a group switch, an app or an agent: starts without the memory question and without a message. Returns why it
    /// didn't start, null once it starts (or already runs), and "" when the user said no to damaged files.
    /// </summary>
    /// <param name="ask">The user is there: damaged files are asked about. Otherwise they're a reason not to start.</param>
    public async Task<string?> StartForSwitchAsync(bool ask)
    {
        if (IsManagedRunning) return null;
        if (State == ServerState.External) return "a server started outside Gufo Manager is on its port";
        if (State != ServerState.Stopped || Busy) return "it's in the middle of starting or stopping";
        Save();
        if (ValidationText.Length > 0) return ValidationText;
        if (FailedLastCheck && !ask) return "its model's files failed their last check. Repair them on the Models page";
        if (ask && !OkToRunModel()) return "";
        return await StartCoreAsync();
    }

    private async Task StartAsync()
    {
        Save();
        if (ValidationText.Length > 0) { Shell.Info(ValidationText); return; }
        if (!OkToRunModel()) return;
        if (!_host.OkToStart(Profile)) return;
        if (await StartCoreAsync() is { } err) Shell.Info(err);
    }

    /// <summary>The start itself; returns why it failed, or null.</summary>
    private async Task<string?> StartCoreAsync()
    {
        CanUndo = false;
        Busy = true;
        try
        {
            _stopRequested = false;
            _crashed = false; CrashCheckOffered = false;
            _crashGuard.Reset();
            var err = await Task.Run(() => _host.Servers.Start(Profile));
            if (err is null) { _host.Activity.Record($"Started {Name}: {Profile.Model} on port {Profile.Port}"); ShowStarting("Loading the model..."); }
            return err;
        }
        finally { Busy = false; RefreshCommands(); }
    }

    private async Task StopAsync()
    {
        Busy = true;
        try
        {
            _stopRequested = true;
            StateLabel = "Stopping"; StateTone = StatusTone.Busy;
            await _host.Servers.StopAsync(Profile);
            State = ServerState.Stopped;
            ShowStopped();
            _host.Activity.Record($"Stopped {Name}");
            _undoUntil = DateTime.Now + UndoFor;
            CanUndo = true;
        }
        finally { Busy = false; RefreshCommands(); }
    }

    /// <summary>Restarts with the saved settings (also the "Apply" button).</summary>
    [RelayCommand(CanExecute = nameof(CanRestart))]
    private async Task RestartAsync()
    {
        Save();
        if (ValidationText.Length > 0) { Shell.Info(ValidationText); return; }
        if (!OkToRunModel()) return;
        var open = OpenRequestsNow();
        if (open.Count > 0)
        {
            var users = _host.Users.Warning(Profile.Port) is { } u ? "\n\n" + u : "";
            if (!Shell.Confirm($"{GufoLog.Describe(open)} on the {Name} server.\n\nRestart once {(open.Count == 1 ? "it finishes" : "they finish")}? " +
                               $"Gufo Manager waits up to {WaitForRequests.TotalMinutes:0} minutes, then restarts anyway.{users}", "Restart server")) return;
        }
        else if (!OkToCutOff("Restart")) return;

        Busy = true;
        try
        {
            // Let requests in progress finish (new ones may arrive meanwhile; the wait has a limit).
            var until = DateTime.Now + WaitForRequests;
            while (OpenRequestsNow() is { Count: > 0 } still && DateTime.Now < until)
            {
                WaitingForRequests = true;
                StateLabel = "Waiting"; StateTone = StatusTone.Busy;
                StatusDetail = $"{GufoLog.Describe(still)}. Restarting once {(still.Count == 1 ? "it finishes" : "they finish")}, at the latest at {until:HH:mm:ss}.";
                await Task.Delay(1000);
            }
            WaitingForRequests = false;
            _stopRequested = true;
            StateLabel = "Restarting"; StateTone = StatusTone.Busy;
            var err = await _host.Servers.RestartAsync(Profile);
            _stopRequested = false;
            _crashed = false; CrashCheckOffered = false;
            if (err is not null) Shell.Info(err);
            else ShowStarting("Loading the model...");
        }
        finally { WaitingForRequests = false; Busy = false; RefreshCommands(); }
    }

    private void ShowStarting(string detail)
    {
        _loadingSince = DateTime.UtcNow;
        State = ServerState.Starting;
        _runningCommandLine = null;
        PendingRestart = false;
        StateLabel = "Loading"; StateTone = StatusTone.Busy;
        StatusDetail = detail + LoadingHint;
    }

    private void ShowStopped()
    {
        ServedModel = "";
        ServedContext = null;
        _runningCommandLine = null;
        PendingRestart = false;
        if (_crashed)
        {
            StateLabel = "Crashed"; StateTone = StatusTone.Bad;
            var why = _stopReason ?? StopReasons.ExplainLog(LogFile, IsOtherEngine ? EngineDef?.Name ?? "The engine" : null);
            StatusDetail = "It stopped by itself. " + StopReasons.Describe(why);
            StatusDetailTip = why.Evidence.Length > 0 ? "From its log: " + why.Evidence : null;
            StopGuide = why.Guide;
            CrashCheckOffered = why.Action == StopFix.CheckFiles && !ServerArgs.IsGgufPath(Profile.Model);
        }
        else
        {
            CrashCheckOffered = false;
            StatusDetailTip = null;
            StopGuide = null;
            StateLabel = "Stopped"; StateTone = StatusTone.Off;
            StatusDetail = "Press Start to load the model.";
        }
    }

    /// <summary>0.59.2: the model's nickname, from beside Model in its Settings.</summary>
    [RelayCommand]
    private void RenameModel() => _host.AskSetupName(Profile, FullModelName);   // NicknamesChanged redoes the names

    private bool _nickHooked;
    /// <summary>Shows a changed nickname (hooked once, from the constructor).</summary>
    private void HookNicknames()
    {
        if (_nickHooked) return;
        _nickHooked = true;
        _host.NicknamesChanged += () => { OnPropertyChanged(nameof(ModelName)); SetupChanged(); };
    }

    [RelayCommand]
    private void Browse()
    {
        var f = Shell.PickFile("Choose a GGUF model (any part of a split model)", "GGUF model (*.gguf)|*.gguf", _host.Settings.GgufDir);
        if (f is null) return;
        UsePicked(GgufFiles.Resolve(f), f);
    }

    /// <summary>
    /// 0.36.0: uses a picked GGUF. Any part of a split model gives its first part (the engine finds the others); a
    /// vision part (mmproj) gives the model beside it, and for llama.cpp-like engines it can go along with --mmproj.
    /// </summary>
    private void UsePicked(GgufPick pick, string picked)
    {
        static string N(string p) => Path.GetFileName(p.TrimEnd('\\', '/'));
        var parts = pick.Parts > 1 ? $" ({pick.Parts} parts)" : "";
        var llamaLike = EngineDef is { } e && Engines.TakesGgufFile(e);
        if (pick.PickedMmproj && pick.Model == picked)
        {
            Shell.Info($"{N(picked)} is a model's vision part (mmproj), not a model. Choose the model's own GGUF file (for a split model, any of its parts).");
            return;
        }
        bool addMmproj = false;
        if (pick.PickedMmproj)
        {
            var text = $"{N(picked)} is the vision part (mmproj) of a model, not the model itself, so Gufo Manager uses the model beside it: {N(pick.Model)}{parts}.";
            if (llamaLike) addMmproj = Shell.Confirm(text + $"\n\nAlso give {EngineName} the vision part (--mmproj), so the model can read images?", "Vision part");
            else Shell.Info(text);
        }
        else if (llamaLike && pick.Mmproj is not null && !ExtraArgs.Contains("--mmproj", StringComparison.Ordinal))
            addMmproj = Shell.Confirm($"{N(pick.Model)}{parts} has a vision part beside it ({N(pick.Mmproj)}).\n\nGive it to {EngineName} too (--mmproj), so the model can read images?", "Vision part");
        if (addMmproj && pick.Mmproj is { } mm) ExtraArgs = (ExtraArgs.Trim() + $" --mmproj \"{mm}\"").Trim();
        if (ModelChoices.All(c => c.Value != pick.Model))
            ModelChoices.Add(File.Exists(pick.Model) || pick.Model.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) ? GgufChoice(pick.Model)
                             : new ModelChoice(pick.Model, N(pick.Model), "Folder  ·  " + pick.Model));
        Model = pick.Model;
    }

    [RelayCommand] private void RefreshModels() => FillModelChoices();
    [RelayCommand] private void OpenLog() => Shell.OpenFile(LogFile);
    [RelayCommand] private void OpenLogFolder() => Shell.OpenFolder(Path.GetDirectoryName(LogFile)!);
    [RelayCommand] private void CopyBaseUrl() => Shell.Copy(BaseUrl);
    [RelayCommand] private void CopyModelName() { if (ModelForApps.Length > 0) Shell.Copy(ModelForApps); }
    [RelayCommand] private void CopyApiKey() => Shell.Copy("none");

    /// <summary>What the last "Copy for ..." button put on the clipboard (shown under the buttons).</summary>
    [ObservableProperty] private string _copiedText = "";

    /// <summary>
    /// The context window to tell apps: what the server reports; else this server's setting; else the model file's
    /// trained context. Null when none is known: then nothing is written or copied (never a 0-token window).
    /// </summary>
    private int? AppContext =>
        ServedContext is > 0 ? ServedContext : Profile.Context > 0 ? Profile.Context : TrainedContext();
    private string Limits => AppContext is { } c ? $"{c:N0}-token context, replies up to {Core.Util.AgentApps.ReplyLimit(c):N0}" : "context not known";
    private const string NoContext = "The model's context isn't known (the server didn't report it, its settings use the model's default, and the model file doesn't say), so Gufo Manager doesn't write a guess. Set the context in this server's settings, or start it from Gufo Manager, then try again.";

    private (string Model, int? Context)? _trained;
    private int? TrainedContext()
    {
        if (_trained is { } t && t.Model == Profile.Model) return t.Context;
        int? ctx = null;
        try
        {
            var dir = _host.Settings.ModelsDir;
            var path = ServerArgs.IsGgufPath(Profile.Model) ? Profile.Model : InstalledManifest.Load(dir)?.WeightsPath(dir, Profile.Model);
            if (path is not null && File.Exists(path) && Core.Models.GgufHeader.Read(path).ContextLength is > 0 and var n) ctx = (int)Math.Min(n, int.MaxValue);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
        _trained = (Profile.Model, ctx);
        return ctx;
    }

    /// <summary>Copies ready-to-paste settings for one app (vscode, hermes, continue, copilot, opencode, cline, openclaw, env).</summary>
    [RelayCommand]
    private void CopyFor(string app)
    {
        // 0.59.2: a stopped server copies the name it answered to last time; one that never ran says so.
        var model = ModelForApps;
        if (model.Length == 0)
        {
            CopiedText = "Nothing copied: start the text server once first. Apps need the model name Gufo gives it, which Gufo Manager learns when it runs.";
            return;
        }
        int ctx = 0;
        if (app is "copilot" or "opencode" or "cline" or "openclaw")
        {
            if (AppContext is not { } known) { Shell.Info(NoContext); return; }
            ctx = known;
        }
        var (text, what) = app switch
        {
            "vscode" => (Core.Util.AppSnippets.VsCode(BaseUrl, model), "the values VS Code's Custom Endpoint asks for"),
            "hermes" => (Core.Util.AppSnippets.Hermes(BaseUrl, model), "the values Hermes's custom endpoint asks for"),
            "continue" => (Core.Util.AppSnippets.Continue(BaseUrl, model), "a model entry for Continue's config.yaml"),
            "copilot" => (Core.Util.AgentApps.Copilot(BaseUrl, model, ctx), $"Copilot's providers.json, {Limits}"),
            "opencode" => (Core.Util.AgentApps.OpenCode(BaseUrl, model, ctx), $"OpenCode's opencode.json, {Limits}"),
            "cline" => (Core.Util.AgentApps.Cline(BaseUrl, model, ctx), $"Cline's models.json, {Limits}"),
            "openclaw" => (Core.Util.AgentApps.OpenClaw(BaseUrl, model, ctx), $"OpenClaw's model provider, {Limits}"),
            _ => (Core.Util.AppSnippets.EnvironmentVariables(BaseUrl, model), "PowerShell lines setting OPENAI_BASE_URL, OPENAI_API_KEY and OPENAI_MODEL"),
        };
        Shell.Copy(text);
        CopiedText = $"Copied {what} ({model}).";
        if (ServedModel.Length == 0) CopiedText += " The server is stopped: start it before the app connects.";
    }

    private void RefreshCommands()
    {
        MeasureSpeedCommand.NotifyCanExecuteChanged();
        QualityRunCommand.NotifyCanExecuteChanged();
        SendChatCommand.NotifyCanExecuteChanged();
        ToggleCommand.NotifyCanExecuteChanged();
        RestartCommand.NotifyCanExecuteChanged();
        UndoStopCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Applies a status poll (UI thread). Notifies when the server comes up or stops by itself.</summary>
    /// <summary>The running server's process id (for its GPU memory), or null.</summary>
    public int? Pid { get; private set; }

    /// <summary>
    /// 0.36.0: a server whose card is under "Other servers": that card restarts it and tells about stops; this model
    /// only shows its state (for Settings, Log and Test chat), so nothing is restarted or announced twice.
    /// </summary>
    public bool WatchedElsewhere { get; init; }

    public void ApplyStatus(ServerStatus st)
    {
        Pid = st.Pid;
        var prev = _lastState;
        _lastState = st.State;
        if (Busy) return;
        // Shown as loading since Start: a gufo that exits at once (a bad option, a missing model) is gone before the
        // first poll sees it, so the poll alone would never notice that the start failed.
        // In the first 3 s cmd.exe may not have started gufo yet, so "no process" means nothing: keep showing loading.
        bool wasLoading = State == ServerState.Starting;
        if (wasLoading && st.State == ServerState.Stopped && DateTime.UtcNow - _loadingSince < TimeSpan.FromSeconds(3)) return;
        State = st.State;
        switch (st.State)
        {
            case ServerState.Running:
                ServedModel = st.ServedModels.FirstOrDefault() ?? "";
                ServedContext = st.ContextLength;
                RememberServedName();
                StateLabel = "Running"; StateTone = StatusTone.Good;
                // 0.59.2: nothing more to say: the card's first line already shows the model and the address.
                StatusDetail = "";
                if (st.CommandLine != _runningCommandLine) { _runningCommandLine = st.CommandLine; UpdatePendingRestart(); }
                if (prev == ServerState.Starting && !WatchedElsewhere) _host.RaiseNotify(ServerNoun + " ready", $"{Name}: {Core.Settings.ModelNicknames.For(_host.Settings, Profile.Model) ?? ServedModel} is answering on port {Profile.Port}.", page: Pages.Server);
                break;
            case ServerState.Starting:
                StateLabel = "Loading"; StateTone = StatusTone.Busy;
                // 0.64.0: how long it has been loading (Stop works meanwhile).
                StatusDetail = (_loadingSince == default ? "Loading the model." : $"Loading the model  ·  {Format.Elapsed(DateTime.UtcNow - _loadingSince)}.") + LoadingHint;
                if (st.CommandLine != _runningCommandLine) { _runningCommandLine = st.CommandLine; UpdatePendingRestart(); }
                break;
            case ServerState.External:
                ServedModel = st.ServedModels.FirstOrDefault() ?? "";
                ServedContext = st.ContextLength;
                _runningCommandLine = null;
                PendingRestart = false;
                (StateLabel, StateTone) = st.ServedModels.Count > 0 ? ("Running elsewhere", StatusTone.Good) : ("Port in use", StatusTone.Bad);
                StatusDetail = st.ExternalReason ?? "";
                break;
            default:
                if ((prev is ServerState.Running or ServerState.Starting || wasLoading) && !_stopRequested && !WatchedElsewhere)
                    OnStoppedUnexpectedly();
                if (State == ServerState.Stopped) ShowStopped();
                break;
        }
        RefreshCommands();
    }

    /// <summary>The server ended without Gufo Manager stopping it: restart it, within limits.</summary>
    private void OnStoppedUnexpectedly()
    {
        var action = _crashGuard.OnStopped(_host.PauseAutoRestart, Profile.RestartOnCrash, DateTime.UtcNow);
        if (action == CrashGuard.Action.Nothing) return;
        _crashed = true;
        _stopReason = StopReasons.ExplainLog(LogFile, IsOtherEngine ? EngineDef?.Name ?? "The engine" : null);
        if (action == CrashGuard.Action.Tell)
        {
            _host.RaiseNotify(ServerNoun + " stopped", $"{Name} stopped by itself. {StopReasons.Describe(_stopReason)}", problem: true, page: Pages.Server);
            return;
        }
        if (action == CrashGuard.Action.TooMany)
        {
            _host.RaiseNotify(ServerNoun + " keeps stopping",
                $"{Name} stopped {CrashGuard.MaxRestarts + 1} times in {CrashGuard.Window.TotalMinutes:0} minutes, so it wasn't restarted again. {StopReasons.Describe(_stopReason)}", problem: true, page: Pages.Server);
            return;
        }
        var err = _host.Servers.Start(Profile);
        if (err is null)
        {
            _crashed = false; CrashCheckOffered = false;
            ShowStarting("Restarting after an unexpected stop.");
            _host.RaiseNotify(ServerNoun + " restarted",
                $"{Name} stopped unexpectedly and was started again. {_stopReason.Cause}", problem: true, page: Pages.Server);
        }
        else _host.RaiseNotify(ServerNoun + " stopped", $"{Name} stopped and couldn't be restarted: {err}", problem: true, page: Pages.Server);
    }

    public void RefreshLog()
    {
        var t = FileTail.Read(LogFile, 192 * 1024);
        if (t == _lastLog) return;
        _lastLog = t;
        _allLines = t.Split('\n')
            .Select(l => { l = l.TrimEnd('\r'); var i = l.LastIndexOf('\r'); return i >= 0 ? l[(i + 1)..] : l; })
            .Where(l => l.Length > 0)
            .Select(GufoLog.Parse)
            .ToList();
        _lastLoad = GufoLog.LastLoad(_allLines);
        UpdateLoadTexts();
        ApplyLogFilter(reset: false);
    }

    /// <summary>Shows the lines the filter lets through; adds only the new ones when the log just grew.</summary>
    private void ApplyLogFilter(bool reset)
    {
        var since = LogSince(DateTime.Now);
        var shown = _allLines.Where(l => GufoLog.Shows(l, LogFilter, HideStatusChecks) && GufoLog.Matches(l, LogSearch, since)).TakeLast(MaxLogLines).ToList();
        int n = LogLines.Count;
        bool grew = !reset && n > 0 && shown.Count >= n && shown[0] == LogLines[0] && shown[n - 1] == LogLines[n - 1];
        if (grew)
        {
            for (int i = n; i < shown.Count; i++) LogLines.Add(shown[i]);
            return;
        }
        LogLines.Clear();
        foreach (var l in shown) LogLines.Add(l);
    }
}
