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
        LoadFromProfile();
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
    [ObservableProperty] private string _statusDetail = "";
    [ObservableProperty] private string _servedModel = "";
    [ObservableProperty] private int? _servedContext;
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
    public string CardTitle => $"{(IsText ? "Text" : KindName)}  ·  {ModelName}";
    public string BaseUrl => $"http://127.0.0.1:{Profile.Port}/v1";

    /// <summary>Ports the other gufo servers use, so this one isn't moved onto one of them.</summary>
    public Func<IReadOnlyCollection<int>>? OtherPorts { get; set; }
    public string LogFile => _host.Settings.LogFileFor(Profile);
    public bool IsRunning => State != ServerState.Stopped;
    public bool IsManagedRunning => State is ServerState.Starting or ServerState.Running;
    public bool MtpAvailable => _host.Servers.SupportsDraft(Model);
    /// <summary>The folder used when none is typed, shown as the field's hint.</summary>
    public string DefaultDiskCacheDir => _host.Servers.DiskCacheDirFor(new ServerProfile());
    public string ToggleText => IsManagedRunning ? "Stop" : "Start";

    /// <summary>"Used by Hermes (2)", "Last used by Hermes, 5 min ago", or "" (set by the poll).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasUsedBy), nameof(ShowStatusDetail))] private string _usedByText = "";
    public bool HasUsedBy => UsedByText.Length > 0;

    /// <summary>True while a restart waits for requests in progress to finish.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowStatusDetail))] private bool _waitingForRequests;
    /// <summary>The card shows the detail line instead of "used by", except while waiting to restart (then both).</summary>
    public bool ShowStatusDetail => !HasUsedBy || WaitingForRequests;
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

    /// <summary>Updates the activity line from the log read last (the poll calls it while the Server page shows).</summary>
    public void UpdateActivity(DateTime now) =>
        ActivityText = State == ServerState.Running
            ? GufoLog.Activity(GufoLog.OpenRequests(_allLines), GufoLog.LastFinished(_allLines), now)
            : "";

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
    public string ModelName => ModelChoices.FirstOrDefault(c => c.Value == Profile.Model)?.Name
                               ?? (ServerArgs.IsGgufPath(Profile.Model) ? Path.GetFileNameWithoutExtension(Profile.Model) : Profile.Model);

    /// <summary>"http://127.0.0.1:8080/v1 · 128k context": what apps need, for the header.</summary>
    public string ConnectLine => IsText
        ? $"{BaseUrl}  ·  {Display.ContextShort(ServedContext ?? Profile.Context)} context"
        : BaseUrl;

    // ---- Gufo's defaults and the user's changes from them
    /// <summary>What the running server settled on, read from Gufo's load_completed log line.</summary>
    [ObservableProperty] private string _runningWithText = "";
    /// <summary>"GPU 38.8 / 115.7 GB" for the header, while the server runs.</summary>
    [ObservableProperty] private string _gpuText = "";
    /// <summary>The Reliability section's folded summary ("restart on crash on, hang timeout off").</summary>
    [ObservableProperty] private string _reliabilitySummary = "";
    private LoadSummary? _lastLoad;

    /// <summary>What the running server loaded with, from Gufo's log; nothing while it's stopped or loading.</summary>
    private void UpdateLoadTexts()
    {
        var load = State == ServerState.Running ? _lastLoad : null;
        RunningWithText = load is null ? "" :
            "Running with: " + string.Join(", ", new[]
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
        HasChanges = c.Count > 0;
        ChangedText = HasChanges ? "Changed from Gufo's defaults: " + string.Join(", ", c) + "." : "Every option is at Gufo's default.";
        ContextChanged = Profile.Context > 0;
        SessionsChanged = Profile.Sessions > 0;
        SpeedUpChanged = Profile.Mtp is not null;
        ReliabilitySummary = string.Join(", ", new[]
        {
            Profile.StartAutomatically ? "starts with Gufo Manager" : null,
            Profile.RestartOnCrash ? "restarts after a crash" : "no restart after a crash",
            IsText ? (Profile.StallTimeout ? $"stops if it hangs {Profile.StallTimeoutSeconds} s" : "no hang timeout") : null,
        }.Where(x => x is not null));
        bool rec;
        try { rec = _host.Servers.RecommendsDraft(Profile.Model); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { rec = false; }
        SpeedUpDefaultText = MtpAvailable
            ? $"Gufo default for this model: {(rec ? "on" : "off")}"
            : "This model has no draft model";
    }

    [RelayCommand] private void ResetContext() => SelectedContext = ContextChoices.First(c => c.Tokens == 0);
    [RelayCommand] private void ResetSessions() => SessionsText = "";
    [RelayCommand] private void ResetSpeedUp() => SpeedUpIndex = 0;

    [RelayCommand]
    private void ResetToGufoDefaults()
    {
        if (!Shell.Confirm("Put this server's options back to Gufo's defaults?\n\n" +
                           "Changed now: " + string.Join(", ", Profile.ChangesFromGufoDefaults()) + ".\n\n" +
                           "The model, port and the start and restart options stay. A running server keeps its settings until it restarts.",
                           "Reset to Gufo defaults")) return;
        Profile.ResetGufoOptions();
        _host.Save();
        LoadFromProfile();
        UpdatePendingRestart();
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
    public string HandPickedText => $"A GGUF file you picked: {QualityReports.NotChecked}.";
    /// <summary>Gufo's quality report for the chosen model, when Gufo publishes one.</summary>
    public string? ModelQualityUrl => ModelIsHandPicked ? null : QualityReports.Url(_host.Servers.Catalog?.Find(Model));
    public bool HasModelQuality => ModelQualityUrl is not null;
    [RelayCommand] private void OpenModelQuality() { if (ModelQualityUrl is { } u) Shell.OpenUrl(u); }
    private void NotifyQuality() { OnPropertyChanged(nameof(ModelIsHandPicked)); OnPropertyChanged(nameof(ModelQualityUrl)); OnPropertyChanged(nameof(HasModelQuality)); }

    partial void OnModelChanged(string value)
    {
        NotifyQuality();
        OnPropertyChanged(nameof(MtpAvailable));
        Save();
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
    partial void OnServedModelChanged(string value) { ShowLastSpeed(); MeasureSpeedCommand.NotifyCanExecuteChanged(); }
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

    partial void OnServedContextChanged(int? value) => OnPropertyChanged(nameof(ConnectLine));
    partial void OnLogFilterChanged(LogFilter value) => ApplyLogFilter(reset: true);
    partial void OnHideStatusChecksChanged(bool value) => ApplyLogFilter(reset: true);

    /// <summary>Shows the profile again after it was changed elsewhere (Settings → Reset to defaults).</summary>
    public void ReloadFromProfile() { LoadFromProfile(); UpdatePendingRestart(); }

    private void LoadFromProfile()
    {
        _loading = true;
        Model = Profile.Model;
        SelectedContext = ContextChoices.FirstOrDefault(c => c.Tokens == Profile.Context) ?? CustomContext;
        ContextText = Profile.Context.ToString();
        SessionsText = Profile.Sessions > 0 ? Profile.Sessions.ToString() : "";
        PortText = Profile.Port.ToString();
        SpeedUpIndex = Profile.Mtp switch { null => 0, true => 1, false => 2 };
        UseSeparateMtpFile = Profile.UseSeparateMtpFile;
        ExtraArgs = Profile.ExtraArgs;
        StartAutomatically = Profile.StartAutomatically;
        RestartOnCrash = Profile.RestartOnCrash;
        StallTimeout = Profile.StallTimeout;
        StallSecondsText = Profile.StallTimeoutSeconds.ToString();
        DiskCache = Profile.DiskCache;
        DiskCacheDir = Profile.DiskCacheDir;
        DiskCacheGbText = Profile.DiskCacheGb.ToString();
        _loading = false;
        RefreshChanges();
    }

    /// <summary>
    /// Copies the form into the profile and saves it. Invalid values are explained under the
    /// form and not saved; the server keeps its current settings until it restarts.
    /// </summary>
    private void Save()
    {
        if (_loading) return;
        var problems = new List<string>();
        if (!int.TryParse(ContextText.Trim(), out var ctx) || ctx < 0) problems.Add("Context must be a number of tokens, for example 131072.");
        int sessions = 0;
        if (SessionsText.Trim().Length > 0 && (!int.TryParse(SessionsText.Trim(), out sessions) || sessions is < 0 or > 64)) problems.Add("Sessions must be a number from 1 to 64, or empty for Gufo's default.");
        if (!int.TryParse(PortText.Trim(), out var port) || port is < 1024 or > 65535) problems.Add("Port must be between 1024 and 65535.");
        else if (port != Profile.Port && OtherPorts?.Invoke().Contains(port) == true) problems.Add($"Port {port} is used by another Gufo server (see Other servers below); choose a different one.");
        if (string.IsNullOrWhiteSpace(Model)) problems.Add("Choose a model.");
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
        _host.Save();
        RefreshChanges();
        OnPropertyChanged(nameof(BaseUrl));
        OnPropertyChanged(nameof(ConnectLine));
        OnPropertyChanged(nameof(ModelName)); OnPropertyChanged(nameof(CardTitle));
        UpdatePendingRestart();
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
        MtpSource src;
        try { src = _host.Servers.DescribeMtp(Profile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { src = new MtpSource(MtpSourceKind.None, null, null); }
        var inUse = IsManagedRunning ? ServerArgs.DraftFileIn(_runningCommandLine) : null;
        bool runningOld = inUse is not null && src.File is not null && !string.Equals(Path.GetFullPath(inUse), Path.GetFullPath(src.File), StringComparison.OrdinalIgnoreCase);
        // Running without a draft model, but one would be used now (e.g. started before DFlash2 support).
        bool runningWithout = IsManagedRunning && _runningCommandLine is not null && inUse is null && src.File is not null;
        MtpText = src.Kind switch
        {
            MtpSourceKind.SeparateFile when runningOld => "MTP: the separate MTP file is installed; the server switches to it at its next restart.",
            MtpSourceKind.SeparateFile => "MTP: using the separate MTP file.",
            MtpSourceKind.MainWeights => "MTP: using the MTP part of the main weights.",
            MtpSourceKind.HandPicked => "MTP: using the GGUF file itself.",
            MtpSourceKind.DFlash2 => "Speed-up: using the DFlash2 draft model.",
            MtpSourceKind.DSpark => "Speed-up: using the DSpark draft model.",
            _ => "",
        };
        if (runningWithout && MtpText.Length > 0)
            MtpText = MtpText.Replace("using", "the server uses").TrimEnd('.') + " from its next restart (it runs without one now).";
        MtpChoiceVisible = src.SeparateInstalled;
        if (src.Kind == MtpSourceKind.MainWeights && src.SeparateInstalled && !runningOld) MtpText = "MTP: using the MTP part of the main weights (the separate MTP file is installed but not used).";
        if (src.Kind == MtpSourceKind.MainWeights && src.SeparateInstalled && runningOld) MtpText = "MTP: the server switches to the MTP part of the main weights at its next restart.";
        bool downloading = _mtpDownloadRequested && src.Offered is not null;
        if (src.Offered is null) _mtpDownloadRequested = false;
        _offeredRole = src.Offered?.Role ?? "mtp";
        var partName = src.Offered is { } op ? ModelParts.Describe(op.Role) : "";
        if (partName.StartsWith("Separate", StringComparison.Ordinal)) partName = "s" + partName[1..];
        MtpOfferVisible = src.Offered is not null && !downloading;
        MtpOfferText = src.Offered is { } o
            ? (src.Kind == MtpSourceKind.None
                ? $"Speed-up needs the {partName}, which isn't installed ({Format.Size(o.Bytes)})."
                : $"Gufo also offers a separate MTP file ({Format.Size(o.Bytes)}).")
            : "";
        if (downloading) MtpText = (MtpText + $" Downloading the {partName}; progress is on the Models page.").Trim();
    }

    private void UpdatePendingRestart()
    {
        UpdateMtpSource();
        if (!IsManagedRunning || _runningCommandLine is null) { PendingRestart = false; return; }
        // Working out the MTP file needs the catalog; until it's read, don't guess.
        if (_host.Servers.Catalog is null && Profile.Mtp != false && !ServerArgs.IsGgufPath(Profile.Model)) { PendingRestart = false; return; }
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
            if (host is not null && host is not ("127.0.0.1" or "localhost" or "::1" or "[::1]")) return true;
        }
        return false;
    }

    public void FillModelChoices()
    {
        var s = _host.Settings;
        var current = Model;
        var catalog = _host.Servers.Catalog;
        var choices = new List<ModelChoice>();
        var man = InstalledManifest.Load(s.ModelsDir);
        if (man is not null)
            foreach (var m in man.ServableBy(Profile.Kind))
            {
                var desc = catalog?.Models.FirstOrDefault(c => c.Id == m.Id)?.Description;
                var variant = Display.ModelVariant(desc);
                choices.Add(new ModelChoice(m.Id, Display.ModelName(m.Id, desc), variant.Length > 0 ? $"{m.Id}  ·  {variant}" : m.Id));
            }
        if (Profile.Kind == ServerKind.Llm && Directory.Exists(s.GgufDir))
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
            choices.Add(ServerArgs.IsGgufPath(current) ? GgufChoice(current) : new ModelChoice(current, current, "not installed"));

        _loading = true;
        ModelChoices.Clear();
        foreach (var c in choices) ModelChoices.Add(c);
        NotifyQuality();
        Model = "";          // re-select, so the ComboBox shows the refreshed item
        Model = current;
        _loading = false;
        if (autoPick is not null) Model = autoPick;   // saved like a choice the user made
        OnPropertyChanged(nameof(ModelName)); OnPropertyChanged(nameof(CardTitle));        UpdatePendingRestart();   // installed parts may have changed (e.g. a separate MTP file)

    }

    private static ModelChoice GgufChoice(string path) =>
        new(path, Path.GetFileNameWithoutExtension(path), "GGUF file  ·  " + Path.GetDirectoryName(path));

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

    // ---- Speed measurement ------------------------------------------------------------
    private SpeedTest _speedTest => _host.Speed;
    [ObservableProperty] private string _speedText = "";
    [ObservableProperty] private bool _measuring;

    /// <summary>
    /// The draft model the running server was started with (its command line), so a measurement
    /// is labelled by what ran, not by settings that apply at the next restart.
    /// </summary>
    private string RunningDraftName()
    {
        var a = ServerArgs.Split(_runningCommandLine);
        var i = a.FindIndex(x => x.Equals("--speculative", StringComparison.OrdinalIgnoreCase));
        var mode = i >= 0 && i + 1 < a.Count ? a[i + 1].ToLowerInvariant() : null;
        if (_runningCommandLine is null || mode == "mtp") return mode == "mtp" ? MtpSourceName() : "speed-up off";
        return mode switch
        {
            "dflash2" => "DFlash2 draft model",
            "dspark" => "DSpark draft model",
            null or "off" => "speed-up off",
            _ => mode,
        };
    }

    private string MtpSourceName()
    {
        try
        {
            return _host.Servers.DescribeMtp(Profile).Kind switch
            {
                MtpSourceKind.SeparateFile => "separate MTP file",
                MtpSourceKind.MainWeights => "MTP part of the main weights",
                MtpSourceKind.HandPicked => "MTP from the GGUF file",
                MtpSourceKind.DFlash2 => "DFlash2 draft model",
                MtpSourceKind.DSpark => "DSpark draft model",
                _ => "no draft model",
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "MTP unknown"; }
    }

    /// <summary>The last saved measurement for this model, and the one before it to compare.</summary>
    private void ShowLastSpeed()
    {
        var all = _speedTest.History();
        RefreshSpeedChart(all);
        var h = all.Where(r => r.Model == ServedModel || r.Model == Profile.Model).ToList();
        if (h.Count == 0) { SpeedText = ""; return; }
        var last = h[^1];
        SpeedText = $"Last measured {Format.When(last.Time)}: {last.Describe()}" +
            (h.Count > 1 ? $". Before that: {h[^2].Describe()}" : "") + ".";
    }

    private bool CanMeasure() => !Busy && !Measuring && State == ServerState.Running && IsText && ServedModel.Length > 0;

    [RelayCommand(CanExecute = nameof(CanMeasure))]
    private async Task MeasureSpeedAsync()
    {
        if (!Shell.Confirm("Measure generation speed?\n\nGufo Manager sends the same short coding prompt 4 times (about 20 seconds). " +
            "Apps using the server meanwhile get slower answers. The result is saved to the speed history.", "Measure speed")) return;
        Measuring = true;
        MeasureSpeedCommand.NotifyCanExecuteChanged();
        try
        {
            var version = (await _host.Cli.GetVersionAsync())?.Version;
            var progress = new Progress<string>(s => SpeedText = "Measuring: " + s);
            _host.Usage.OwnBusy(Profile.Port);
            try { await _speedTest.RunAsync(BaseUrl, ServedModel, RunningDraftName(), version, ServedContext ?? Profile.Context, Profile.Sessions, progress); }
            finally { _host.Usage.OwnDone(Profile.Port); }
            ShowLastSpeed();
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or IOException or System.Text.Json.JsonException)
        {
            SpeedText = "Couldn't measure: " + e.Message;
        }
        finally { Measuring = false; MeasureSpeedCommand.NotifyCanExecuteChanged(); }
    }

    [RelayCommand] private void OpenSpeedHistory() { if (File.Exists(_speedTest.HistoryPath)) Shell.OpenFile(_speedTest.HistoryPath); else Shell.Info("No measurements yet."); }

    // ---- Speed chart: the saved measurements of one model as bars ------------------------
    public ObservableCollection<string> SpeedModels { get; } = new();
    public ObservableCollection<SpeedBar> SpeedBars { get; } = new();
    [ObservableProperty] private string? _speedModel;
    public bool HasSpeedBars => SpeedBars.Count > 0;
    partial void OnSpeedModelChanged(string? value) => FillSpeedBars(_speedTest.History());

    private void RefreshSpeedChart(IReadOnlyList<SpeedResult> all)
    {
        var models = SpeedChart.Models(all);
        var keep = SpeedModel;
        SpeedModels.Clear();
        foreach (var m in models) SpeedModels.Add(m);
        var pick = keep is not null && models.Contains(keep) ? keep
            : models.FirstOrDefault(m => m == ServedModel) ?? models.FirstOrDefault(m => m == Profile.Model) ?? models.FirstOrDefault();
        if (pick == SpeedModel) FillSpeedBars(all); else SpeedModel = pick;
    }

    private void FillSpeedBars(IReadOnlyList<SpeedResult> all)
    {
        SpeedBars.Clear();
        if (SpeedModel is { } m) foreach (var b in SpeedChart.Bars(all, m)) SpeedBars.Add(b);
        OnPropertyChanged(nameof(HasSpeedBars));
    }

    /// <summary>Fills the chart when the Speed page opens.</summary>
    public void LoadSpeedChart() => ShowLastSpeed();

    // ---- Test chat: a quick conversation with this server -------------------------------
    private readonly TestChat _chat = new();
    private CancellationTokenSource? _chatCancel;
    public ObservableCollection<ChatLine> ChatLines { get; } = new();
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SendChatCommand))] private string _chatInput = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SendChatCommand)), NotifyCanExecuteChangedFor(nameof(StopChatCommand))] private bool _chatBusy;
    [ObservableProperty] private string _chatStatus = "";

    private bool CanSendChat() => !ChatBusy && ChatInput.Trim().Length > 0 && State == ServerState.Running && IsText;

    [RelayCommand(CanExecute = nameof(CanSendChat))]
    private async Task SendChatAsync()
    {
        var text = ChatInput.Trim();
        ChatInput = "";
        ChatLines.Add(new ChatLine("You", text, ""));
        ChatBusy = true;
        ChatStatus = "Waiting for the answer...";
        _chatCancel = new CancellationTokenSource();
        _host.Usage.OwnBusy(Profile.Port);
        try
        {
            var model = ServedModel.Length > 0 ? ServedModel : await TestChat.ServedModelAsync(BaseUrl) ?? Profile.Model;
            var reply = await _chat.SendAsync(BaseUrl, model, text, ct: _chatCancel.Token);
            ChatLines.Add(new ChatLine(Profile.Kind == ServerKind.Llm ? ShortModel(model) : "Server",
                reply.Text.Length > 0 ? reply.Text : "(an empty answer)", reply.Describe(), reply.Reasoning));
            ChatStatus = "";
        }
        catch (OperationCanceledException) when (_chatCancel.IsCancellationRequested) { ChatStatus = "Stopped. (The server may finish the answer anyway.)"; }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            ChatStatus = "No answer: " + ErrorHints.Explain(e);
        }
        finally
        {
            _host.Usage.OwnDone(Profile.Port);
            ChatBusy = false;
            _chatCancel.Dispose();
            _chatCancel = null;
        }
    }

    private static string ShortModel(string m) => Path.GetFileNameWithoutExtension(m) is { Length: > 0 } n ? n : m;

    private bool CanStopChat() => ChatBusy;
    [RelayCommand(CanExecute = nameof(CanStopChat))] private void StopChat() => _chatCancel?.Cancel();

    [RelayCommand]
    private void NewChat()
    {
        _chatCancel?.Cancel();
        _chat.Messages.Clear();
        ChatLines.Clear();
        ChatStatus = "";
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

    /// <summary>For a profile switch: start without the memory question (the damaged-files one still asks).</summary>
    public Task StartForSwitchAsync() => State == ServerState.Stopped && !Busy ? StartAsync(askMemory: false) : Task.CompletedTask;

    private async Task StartAsync(bool askMemory = true)
    {
        Save();
        if (ValidationText.Length > 0) { Shell.Info(ValidationText); return; }
        if (!OkToRunModel()) return;
        if (askMemory && !_host.OkToStart(Profile)) return;
        CanUndo = false;
        Busy = true;
        try
        {
            _stopRequested = false;
            _crashed = false; CrashCheckOffered = false;
            _crashGuard.Reset();
            var err = await Task.Run(() => _host.Servers.Start(Profile));
            if (err is not null) Shell.Info(err);
            else ShowStarting("Loading the model...");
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
        State = ServerState.Starting;
        _runningCommandLine = null;
        PendingRestart = false;
        StateLabel = "Loading"; StateTone = StatusTone.Busy;
        StatusDetail = detail + " This usually takes 10 to 20 seconds; the log shows progress.";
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
            StatusDetail = "It stopped by itself. The end of the log says why.";
            CrashCheckOffered = !ServerArgs.IsGgufPath(Profile.Model);
        }
        else
        {
            CrashCheckOffered = false;
            StateLabel = "Stopped"; StateTone = StatusTone.Off;
            StatusDetail = "Press Start to load the model.";
        }
    }

    [RelayCommand]
    private void Browse()
    {
        var f = Shell.PickFile("Choose a GGUF (for split files, the one ending 00001-of-...)", "GGUF model (*.gguf)|*.gguf", _host.Settings.GgufDir);
        if (f is null) return;
        if (ModelChoices.All(c => c.Value != f)) ModelChoices.Add(GgufChoice(f));
        Model = f;
    }

    [RelayCommand] private void RefreshModels() => FillModelChoices();
    [RelayCommand] private void OpenLog() => Shell.OpenFile(LogFile);
    [RelayCommand] private void OpenLogFolder() => Shell.OpenFolder(Path.GetDirectoryName(LogFile)!);
    [RelayCommand] private void CopyBaseUrl() => Shell.Copy(BaseUrl);
    [RelayCommand] private void CopyModelName() { if (ServedModel.Length > 0) Shell.Copy(ServedModel); }
    [RelayCommand] private void CopyApiKey() => Shell.Copy("none");

    /// <summary>What the last "Copy for ..." button put on the clipboard (shown under the buttons).</summary>
    [ObservableProperty] private string _copiedText = "";

    /// <summary>Copies ready-to-paste settings for one app (vscode, hermes, continue, env).</summary>
    [RelayCommand]
    private void CopyFor(string app)
    {
        if (ServedModel.Length == 0)
        {
            CopiedText = "Start the text server first: the model name comes from the running server.";
            return;
        }
        var (text, what) = app switch
        {
            "vscode" => (Core.Util.AppSnippets.VsCode(BaseUrl, ServedModel), "the values VS Code's Custom Endpoint asks for"),
            "hermes" => (Core.Util.AppSnippets.Hermes(BaseUrl, ServedModel), "the values Hermes' custom endpoint asks for"),
            "continue" => (Core.Util.AppSnippets.Continue(BaseUrl, ServedModel), "a model entry for Continue's config.yaml"),
            _ => (Core.Util.AppSnippets.EnvironmentVariables(BaseUrl, ServedModel), "PowerShell lines setting OPENAI_BASE_URL, OPENAI_API_KEY and OPENAI_MODEL"),
        };
        Shell.Copy(text);
        CopiedText = $"Copied {what} ({ServedModel}).";
    }

    private void RefreshCommands()
    {
        MeasureSpeedCommand.NotifyCanExecuteChanged();
        SendChatCommand.NotifyCanExecuteChanged();
        ToggleCommand.NotifyCanExecuteChanged();
        RestartCommand.NotifyCanExecuteChanged();
        UndoStopCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Applies a status poll (UI thread). Notifies when the server comes up or stops by itself.</summary>
    /// <summary>The running server's process id (for its GPU memory), or null.</summary>
    public int? Pid { get; private set; }

    public void ApplyStatus(ServerStatus st)
    {
        Pid = st.Pid;
        var prev = _lastState;
        _lastState = st.State;
        if (Busy) return;
        State = st.State;
        switch (st.State)
        {
            case ServerState.Running:
                ServedModel = st.ServedModels.FirstOrDefault() ?? "";
                ServedContext = st.ContextLength;
                StateLabel = "Running"; StateTone = StatusTone.Good;
                StatusDetail = IsText ? $"Serving {string.Join(", ", st.ServedModels)}. Apps connect to {BaseUrl}." : $"Apps connect to {BaseUrl}.";
                if (st.CommandLine != _runningCommandLine) { _runningCommandLine = st.CommandLine; UpdatePendingRestart(); }
                if (prev == ServerState.Starting) _host.RaiseNotify("Gufo server ready", $"{Name}: {ServedModel} is answering on port {Profile.Port}.");
                break;
            case ServerState.Starting:
                StateLabel = "Loading"; StateTone = StatusTone.Busy;
                StatusDetail = "Loading the model. This usually takes 10 to 20 seconds; the log shows progress.";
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
                if (prev is ServerState.Running or ServerState.Starting && !_stopRequested)
                    OnStoppedUnexpectedly();
                if (State == ServerState.Stopped) ShowStopped();
                break;
        }
        RefreshCommands();
    }

    /// <summary>The server ended without Gufo Manager stopping it: restart it, within limits.</summary>
    private void OnStoppedUnexpectedly()
    {
        if (_host.PauseAutoRestart) return;
        _crashed = true;
        if (!Profile.RestartOnCrash)
        {
            _host.RaiseNotify("Gufo server stopped", $"{Name} stopped by itself. The end of its log says why.", problem: true);
            return;
        }
        if (!_crashGuard.TryRestart(DateTime.UtcNow))
        {
            _host.RaiseNotify("Gufo server keeps stopping",
                $"{Name} stopped {CrashGuard.MaxRestarts + 1} times in {CrashGuard.Window.TotalMinutes:0} minutes, so it wasn't restarted again. The end of its log says why.", problem: true);
            return;
        }
        var err = _host.Servers.Start(Profile);
        if (err is null)
        {
            _crashed = false; CrashCheckOffered = false;
            ShowStarting("Restarting after an unexpected stop.");
            _host.RaiseNotify("Gufo server restarted",
                $"{Name} stopped unexpectedly and was started again. If you stopped it on purpose, untick \"Restart it if it stops unexpectedly\" on the Server tab.", problem: true);
        }
        else _host.RaiseNotify("Gufo server stopped", $"{Name} stopped and couldn't be restarted: {err}", problem: true);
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
        var shown = _allLines.Where(l => GufoLog.Shows(l, LogFilter, HideStatusChecks)).TakeLast(MaxLogLines).ToList();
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

/// <summary>One message in the test chat: who, the text, and a grey line (tokens and time) under a reply.</summary>
public sealed record ChatLine(string Who, string Text, string Detail, string? Reasoning = null)
{
    public bool HasDetail => Detail.Length > 0;
    public bool HasReasoning => Reasoning is { Length: > 0 };
}
