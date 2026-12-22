using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>One row of "Other servers": a server started elsewhere, or one Gufo Manager manages besides the text server.</summary>
public sealed partial class OtherServerRow : ObservableObject
{
    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => $"{KindTitle}, port {Port}" + (Model.Length > 0 ? $", {Model}" : "");
    public required int Port { get; init; }
    public required ServerKind Kind { get; init; }
    /// <summary>Set for a server Gufo Manager manages; null for one started elsewhere.</summary>
    public ServerProfile? Profile { get; init; }
    /// <summary>Set for a server started elsewhere.</summary>
    public OutsideServer? Outside { get; init; }

    [ObservableProperty] private string _model = "";
    /// <summary>0.61.0: the name the running server answers to (from its model list), "" until it answers. The Gateway sends this.</summary>
    [ObservableProperty] private string _servedModel = "";
    internal bool Probing;
    [ObservableProperty] private int? _pid;
    [ObservableProperty] private string _gpuText = "";
    [ObservableProperty] private string? _logPath;
    /// <summary>"started by hermes.exe (seen at 16:40)" or "started outside Gufo Manager".</summary>
    [ObservableProperty] private string _startedBy = "started outside Gufo Manager";
    /// <summary>"used by Hermes (2)", "last used by Hermes, 5 min ago", or "".</summary>
    [ObservableProperty] private string _usedBy = "";
    public bool HasUsedBy => UsedBy.Length > 0;

    /// <summary>Saves the settings after a change.</summary>
    public Action? SaveSettings { get; init; }
    /// <summary>Restarts after an unexpected stop, within limits (managed servers only).</summary>
    public CrashGuard Guard { get; } = new();
    /// <summary>Set by Stop, so the next "it's gone" isn't taken for a crash.</summary>
    public bool StopRequested { get; set; }

    /// <summary>Picked on the Overview, for the Settings and Log sub-pages.</summary>
    [ObservableProperty] private bool _isSelected;

    public bool IsManaged => Profile is not null;
    public bool IsRunning => Pid is not null;
    public bool CanStart => IsManaged && !IsRunning;
    public StatusTone Tone => IsLoading ? StatusTone.Busy : IsRunning ? StatusTone.Good : StatusTone.Off;

    /// <summary>0.64.0: when Gufo Manager saw it start, until it answers with its model list (Stop works meanwhile).</summary>
    public DateTime? LoadingSince { get; private set; }
    private bool _seen;

    /// <summary>0.64.0: keeps the clock of the row this one replaces when the list is rebuilt.</summary>
    public void CarryLoading(DateTime? since) => LoadingSince = since;
    public bool IsLoading => IsManaged && IsRunning && LoadingSince is not null && ServedModel.Length == 0;

    /// <summary>0.64.0: called on each poll: starts or ends the loading clock and refreshes the card.</summary>
    public void TickLoading(int? pidBefore, DateTime now)
    {
        if (!IsRunning || ServedModel.Length > 0) LoadingSince = null;
        // Only a start seen here: a row new this poll (app start, a rebuild) has no "before", so it doesn't start a clock at 0:00.
        else if (IsManaged && _seen && pidBefore is null && LoadingSince is null) LoadingSince = now;
        _seen = true;
        OnPropertyChanged(nameof(Tone));
        OnPropertyChanged(nameof(CardLine2));
    }
    public string Title => $"{Kind.DisplayName()}  ·  port {Port}";
    public string BaseUrl => $"http://127.0.0.1:{Port}{Profile?.ApiPath ?? "/v1"}";
    public string KindTitle => Profile?.IsOtherEngine == true
        ? (Core.Servers.Engines.Find(Profile.Engine)?.Name ?? "engine not registered") is var engine && engine == Profile.Name
            ? $"Text  ·  {engine}" : $"{Profile.Name}  ·  {engine}"
        : Kind.DisplayName();
    /// <summary>
    /// 0.59.2: the card's title, by type, as on the text server's card: "Text", "Embeddings", "Text  ·  llama.cpp".
    /// The model is on the line under it.
    /// </summary>
    public string CardTitle => Profile?.IsOtherEngine == true
        ? $"Text  ·  {Core.Servers.Engines.Find(Profile.Engine)?.Name ?? "engine not registered"}"
        : Kind == Core.Servers.ServerKind.Llm ? "Text" : Kind.DisplayName();
    /// <summary>0.36.0: "not a Gufo model" on the card of a server another engine runs.</summary>
    public bool IsOtherEngine => Profile?.IsOtherEngine == true;
    public void EngineChanged() { OnPropertyChanged(nameof(KindTitle)); OnPropertyChanged(nameof(CardTitle)); OnPropertyChanged(nameof(BaseUrl)); OnPropertyChanged(nameof(CardLine1)); }
    public string Detail => string.Join("  ·  ", new[]
    {
        ModelDisplay,
        IsManaged ? (IsRunning ? "running" : IdleNote ?? "stopped") : StartedBy,
        GpuText,
    }.Where(x => x.Length > 0));

    /// <summary>The model for people: a GGUF file by its name, an experimental one by its name and "(experimental)".</summary>
    public string ModelDisplay => NicknameFor?.Invoke(Model) is { } nick ? nick   // 0.59.2
        : Core.Models.RetiredDownloads.ForFileName(Model) is { } x ? x.Name + " (experimental)"
        : Core.Servers.ServerArgs.IsGgufPath(Model) ? Path.GetFileNameWithoutExtension(Model.Trim())
        : IsOtherEngine && Path.IsPathFullyQualified(Model.Trim()) ? Path.GetFileName(Model.Trim().TrimEnd('\\', '/'))
        : Model;

    /// <summary>Card, first line: "qwen3-asr  ·  port 8081  ·  6.4 GB".</summary>
    /// <summary>0.37.0: set to run on the NPU, where the installed Gufo can.</summary>
    public bool OnNpu => Profile is { Npu: true } p && ServerArgs.CanRunOnNpu(p);

    public string CardLine1 => string.Join("  ·  ", new[] { ModelDisplay.Length > 0 ? ModelDisplay : "no model chosen", $"port {Port}", IsOtherEngine ? "not a Gufo model" : "", OnNpu ? "on the NPU" : "", GpuText.Replace(" GPU memory", "") }.Where(x => x.Length > 0));

    /// <summary>Card, second line: who uses it, else why it's stopped, else who started it; and whether it answers.</summary>
    public string CardLine2
    {
        get
        {
            var state = IsLoading ? $"loading the model  ·  {Format.Elapsed(DateTime.Now - LoadingSince!.Value)}"
                : UsedBy.Length > 0 ? UsedBy
                : IsManaged ? (IsRunning ? "running" : IdleNote ?? "stopped")
                : StartedBy;
            // 0.59.2: "Running", as on the text server's card; the status check shows only when it isn't answering
            return Sentence(IsRunning && Health.Length > 0 && !Health.StartsWith("answering", StringComparison.Ordinal) ? $"{state}  ·  {Health}" : state);
        }
    }

    /// <summary>"answering (12:41)" or "not answering (12:41)": the last status check, once a minute while it runs.</summary>
    [ObservableProperty] private string _health = "";
    partial void OnHealthChanged(string value) => OnPropertyChanged(nameof(CardLine2));

    /// <summary>Card, third line: "Working on 1 request · 12 s" or "Last request at 16:49 took 0.4 s" (from its log).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasActivity))] private string _activity = "";
    public bool HasActivity => Activity.Length > 0;

    /// <summary>"Stopped · Undo" for a few seconds after a Stop (managed servers).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowUndo), nameof(ShowStart))] private bool _canUndo;
    public DateTime UndoUntil { get; set; }
    public bool ShowUndo => CanUndo && !IsRunning;
    /// <summary>Start, except while Undo (which does the same) is offered.</summary>
    public bool ShowStart => CanStart && !ShowUndo;

    /// <summary>The card's tooltip: who started it and its command line.</summary>
    public string Tip => Outside is { } o
        ? $"{Sentence(StartedBy)}.\ngufo {o.Arguments}"
        : "Managed by Gufo Manager: it starts, stops and restarts it.";

    private static string Sentence(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    partial void OnModelChanged(string value) { OnPropertyChanged(nameof(Detail)); OnPropertyChanged(nameof(CardLine1)); RefreshModelNote(); }

    /// <summary>The note for its model (0.29.0): newer files from Gufo, or Gufo's own build of an experimental model.</summary>
    public Func<string, GufoManager.Core.Gufo.ModelNotice?>? NoticeFor { get; init; }
    /// <summary>0.59.2: the model's nickname, or null.</summary>
    public Func<string, string?>? NicknameFor { get; init; }
    /// <summary>After a nickname changes: the card shows it.</summary>
    public void NicknameChanged() { OnPropertyChanged(nameof(ModelDisplay)); OnPropertyChanged(nameof(CardLine1)); OnPropertyChanged(nameof(Detail)); }
    public string ModelNote => NoticeFor?.Invoke(Model)?.Brief ?? "";
    public string ModelNoteTip => NoticeFor?.Invoke(Model)?.Text ?? "";
    public bool HasModelNote => ModelNote.Length > 0;
    public void RefreshModelNote() { OnPropertyChanged(nameof(ModelNote)); OnPropertyChanged(nameof(ModelNoteTip)); OnPropertyChanged(nameof(HasModelNote)); }
    partial void OnPidChanged(int? value)
    {
        OnPropertyChanged(nameof(IsRunning)); OnPropertyChanged(nameof(CanStart)); OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(Tone)); OnPropertyChanged(nameof(CardLine2)); OnPropertyChanged(nameof(ShowUndo)); OnPropertyChanged(nameof(ShowStart));
        if (value is null) Activity = "";
    }
    partial void OnGpuTextChanged(string value) { OnPropertyChanged(nameof(Detail)); OnPropertyChanged(nameof(CardLine1)); }
    partial void OnLogPathChanged(string? value) => OnPropertyChanged(nameof(HasLog));
    partial void OnStartedByChanged(string value) { OnPropertyChanged(nameof(Detail)); OnPropertyChanged(nameof(CardLine2)); OnPropertyChanged(nameof(Tip)); }
    partial void OnIdleNoteChanged(string? value) { OnPropertyChanged(nameof(Detail)); OnPropertyChanged(nameof(CardLine2)); }

    /// <summary>"stopped after 30 min unused (17:40)" after an idle stop, until it's started again.</summary>
    [ObservableProperty] private string? _idleNote;

    partial void OnUsedByChanged(string value) { OnPropertyChanged(nameof(HasUsedBy)); OnPropertyChanged(nameof(CardLine2)); }
    public bool HasLog => LogPath is not null;
}

/// <summary>
/// The Server page's list of other gufo servers: ones started by other apps (an agent, a terminal), with
/// their GPU memory, log, Stop and "Manage this server"; and ones Gufo Manager manages besides the text server.
/// </summary>
public sealed partial class OtherServersViewModel : ObservableObject
{
    private readonly AppHost _host;
    private sealed class SwitchWatch(string name, IEnumerable<string> ids)
    {
        public string Name { get; } = name;
        public HashSet<string> Ids { get; } = ids.ToHashSet();
        public DateTime Since { get; } = DateTime.Now;
        public int Loaded { get; set; }
    }
    private SwitchWatch? _switchWatch;
    private static readonly TimeSpan SwitchWatchLimit = TimeSpan.FromMinutes(15);

    /// <summary>
    /// 0.65.0: a profile switch started these servers: their "ready" notes become one for the profile, once all have loaded
    /// (a later switch replaces it; one that stops on its way simply never sends it).
    /// </summary>
    public void WatchSwitch(string profileName, IEnumerable<string> ids) => _switchWatch = new SwitchWatch(profileName, ids);

    /// <summary>
    /// Once per poll: a server the switch started counts as loaded once it answers with its model list (also if that was
    /// before the first poll); one that stopped, or isn't listed any more, is dropped after 30 s. When none are left the
    /// note goes out, if any loaded; after 15 minutes the watch is given up without one.
    /// </summary>
    private void CheckSwitchWatch(DateTime now)
    {
        if (_switchWatch is not { } sw) return;
        if (now - sw.Since > SwitchWatchLimit) { _switchWatch = null; return; }
        foreach (var id in sw.Ids.ToList())
        {
            var r = Rows.FirstOrDefault(x => x.Profile?.Id == id);
            if (r is { IsRunning: true, IsLoading: false } && r.ServedModel.Length > 0) { sw.Ids.Remove(id); sw.Loaded++; }
            else if ((r is null || !r.IsRunning) && now - sw.Since > TimeSpan.FromSeconds(30)) sw.Ids.Remove(id);
        }
        if (sw.Ids.Count > 0) return;
        _switchWatch = null;
        if (sw.Loaded > 0) _host.NotifyIfAway("Switched profile", $"\"{sw.Name}\" is ready: its servers loaded in {Format.Elapsed(now - sw.Since)}.", Pages.Server);
    }
    private readonly Func<ServerProfile> _textServer;

    public ObservableCollection<OtherServerRow> Rows { get; } = new();
    public bool HasRows => Rows.Count > 0;

    /// <summary>Ports other servers use (for the text server's port check).</summary>
    public IReadOnlyCollection<int> Ports => Rows.Select(r => r.Port).ToList();

    /// <summary>The engines changed in Settings: cards of servers they run show the new names.</summary>
    public void EnginesChanged() { foreach (var r in Rows) r.EngineChanged(); }

    public OtherServersViewModel(AppHost host, Func<ServerProfile> textServer)
    {
        _host = host;
        _textServer = textServer;
        Rows.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasRows));
        _host.ModelNoticesChanged += () => { foreach (var r in Rows) r.RefreshModelNote(); };
        _host.NicknamesChanged += () => { foreach (var r in Rows) r.NicknameChanged(); };
    }

    /// <summary>Updates the rows from a process list; GPU memory only when asked (it's a slower query).</summary>
    public void Update(IReadOnlyList<GufoProcess> procs, Dictionary<int, long>? gpu)
    {
        var s = _host.Settings;
        var inFolder = GufoProcesses.InFolder(procs, s.GufoDir);
        var wanted = new List<(int Port, ServerKind Kind, ServerProfile? Profile, OutsideServer? Outside, string Model, int? Pid)>();
        foreach (var p in s.Servers.Where(p => p != _textServer()))
            wanted.Add((p.Port, p.Kind, p, null, p.Model, ServerManager.FindProcess(p, procs)?.Pid));
        foreach (var o in OutsideServers.Find(inFolder, s.Servers))
            wanted.Add((o.Port, o.Kind, null, o, o.Model ?? "", o.Pid));

        // Rebuild only when the set of servers changed, so buttons don't flicker.
        var key = string.Join(",", wanted.Select(w => $"{w.Port}:{w.Profile?.Id}:{w.Outside?.Pid}"));
        if (key != _key)
        {
            _key = key;
            var clocks = Rows.Where(r => r.Profile is not null && r.LoadingSince is not null).ToDictionary(r => r.Profile!.Id, r => r.LoadingSince);
            Rows.Clear();
            foreach (var w in wanted.OrderBy(w => w.Port))
            {
                var row = new OtherServerRow { Port = w.Port, Kind = w.Kind, Profile = w.Profile, Outside = w.Outside, SaveSettings = _host.Save, NoticeFor = _host.ModelNoticeFor, NicknameFor = m => Core.Settings.ModelNicknames.For(_host.Settings, m) };
                if (w.Profile is not null && clocks.TryGetValue(w.Profile.Id, out var since)) row.CarryLoading(since);
                Rows.Add(row);
            }
        }
        foreach (var r in Rows)
        {
            var w = wanted.First(x => x.Port == r.Port && x.Profile == r.Profile);
            r.Model = w.Model;
            var before = r.Pid;
            r.Pid = w.Pid;
            if (r.Profile is not null && before is not null && w.Pid is null)
            {
                if (r.StopRequested) r.StopRequested = false;
                else OnStoppedUnexpectedly(r);
            }
            if (r.Outside is not null)
                r.StartedBy = ServerOrigins.Label(_host.Origins.For(r.Outside.Pid, procs.FirstOrDefault(p => p.Pid == r.Outside.Pid)?.StartedAt));
            if (!r.IsRunning) r.ServedModel = "";
            else if (r.Profile is not null && r.ServedModel.Length == 0) _ = ProbeServedAsync(r);
            r.UsedBy = r.IsRunning ? _host.Users.Text(r.Port, DateTime.Now) : "";
            bool wasLoading = r.LoadingSince is not null;   // its model list may have come in since (probed apart)
            var loadingSince = r.LoadingSince;
            r.TickLoading(before, DateTime.Now);
            // 0.65.0: a model that took a while to load: say so when Gufo Manager isn't in front (the text server does it itself).
            // Part of a profile switch: one note for the switch instead (CheckSwitchWatch), not one per server.
            if (r.Profile is { } started && _switchWatch is { } sw && sw.Ids.Contains(started.Id)) { }
            else if (wasLoading && !r.IsLoading && r.IsRunning && loadingSince is { } since && DateTime.Now - since > TimeSpan.FromSeconds(30))
                _host.NotifyIfAway($"{r.KindTitle} ready", $"{r.ModelDisplay} loaded in {Format.Elapsed(DateTime.Now - since)} and is answering on port {r.Port}.", Pages.Server);
            if (r.IsRunning) r.IdleNote = null;
            if (r.CanUndo && DateTime.Now > r.UndoUntil) r.CanUndo = false;
            if (gpu is not null) r.GpuText = w.Pid is { } pid && gpu.TryGetValue(pid, out var b) && b > 0 ? $"{Format.Size(b)} GPU memory" : "";
            r.LogPath = (r.Profile is { } prof && File.Exists(s.LogFileFor(prof)) && new FileInfo(s.LogFileFor(prof)).Length > 0)
                ? s.LogFileFor(prof)
                : OutsideServers.FindLog(s.LogDir, r.Port, r.Kind, r.Profile?.Id);
        }
        CheckSwitchWatch(DateTime.Now);
    }
    private string _key = "";
    /// <summary>Rebuilds the rows on the next update (after servers were added from elsewhere).</summary>
    public void Rebuild() => _key = "";

    private readonly Dictionary<int, DateTime> _checkedAt = new();
    private readonly HashSet<int> _answered = new();

    /// <summary>
    /// Asks each running server for its model list, at most once a minute while it answers (each check is a line in
    /// its log) and every 10 s while it doesn't, and shows on its card whether it answered. A server that hasn't
    /// answered since it started is still loading: "not answering yet".
    /// </summary>
    public async Task CheckHealthAsync(DateTime now)
    {
        foreach (var r in Rows.ToList())
        {
            if (!r.IsRunning) { r.Health = ""; _checkedAt.Remove(r.Port); _answered.Remove(r.Port); continue; }
            if (_checkedAt.TryGetValue(r.Port, out var at) && now - at < ServerManager.RecheckRunningAfter) continue;
            var (models, _) = await ServerManager.QueryModelsAsync(r.Port, r.Kind, r.Profile?.ApiPath ?? "/v1");
            if (models is null)
            {
                _checkedAt[r.Port] = now - ServerManager.RecheckRunningAfter + ServerManager.RecheckFailedAfter;
                r.Health = ServerManager.HealthText(false, _answered.Contains(r.Port), now);
            }
            else
            {
                _checkedAt[r.Port] = now;
                _answered.Add(r.Port);
                r.Health = ServerManager.HealthText(true, true, now);
            }
        }
    }


    private readonly Dictionary<string, (long Length, DateTime Written, List<GufoLogLine> Lines)> _logs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Each running server's activity line, from the end of its log (read again only when the log changed).</summary>
    public void UpdateActivity(DateTime now)
    {
        foreach (var r in Rows.ToList())
        {
            if (!r.IsRunning || r.LogPath is not { } path || !File.Exists(path)) { r.Activity = ""; continue; }
            var fi = new FileInfo(path);
            if (!_logs.TryGetValue(path, out var c) || c.Length != fi.Length || c.Written != fi.LastWriteTimeUtc)
            {
                var lines = FileTail.Read(path, 192 * 1024).Split('\n')
                    .Select(l => { l = l.TrimEnd('\r'); var i = l.LastIndexOf('\r'); return i >= 0 ? l[(i + 1)..] : l; })
                    .Where(l => l.Length > 0).Select(GufoLog.Parse).ToList();
                c = (fi.Length, fi.LastWriteTimeUtc, lines);
                _logs[path] = c;
            }
            r.Activity = GufoLog.Activity(GufoLog.OpenRequests(c.Lines), GufoLog.LastFinished(c.Lines), now);
        }
    }

    /// <summary>Stops managed servers that have been unused for longer than their setting (checked on each update).</summary>
    public void StopIdle(IReadOnlyList<GufoProcess> procs, DateTime now)
    {
        if (_host.PauseAutoRestart) return;
        foreach (var r in Rows.ToList())
        {
            if (r.Profile is not { StopWhenIdleMinutes: > 0 } p || r.Pid is not { } pid || r.StopRequested) continue;
            var started = procs.FirstOrDefault(x => x.Pid == pid)?.StartedAt;
            var log = _host.Settings.LogFileFor(p);
            DateTime? logWrite = File.Exists(log) ? File.GetLastWriteTime(log) : null;
            if (!IdleStop.Due(p.StopWhenIdleMinutes, now, _host.Users.Current(r.Port) is not null,
                              started, _host.Users.LastUsedAt(r.Port), logWrite)) continue;
            _ = StopIdleAsync(r, p, now);
        }
    }

    private async Task StopIdleAsync(OtherServerRow r, ServerProfile p, DateTime now)
    {
        r.StopRequested = true;
        var what = IdleStop.Describe(p.StopWhenIdleMinutes).ToLowerInvariant();
        try { await _host.Servers.StopAsync(p); }
        catch (Exception e)
        {
            r.StopRequested = false;   // so the next check can try again
            App.LogError($"Stopping the idle server on port {r.Port} failed", e);
            return;
        }
        r.IdleNote = $"stopped {what} ({now:HH:mm})";
        _host.RaiseNotify(p.IsOtherEngine ? "Server stopped" : "Gufo server stopped", $"The {r.Kind.DisplayName()} server on port {r.Port} was stopped {what}, to free its memory.", page: Pages.Server);
    }

    [RelayCommand]
    private void ViewLog(OtherServerRow? r)
    {
        if (r?.LogPath is { } path) Shell.OpenFile(path);
    }

    /// <summary>For a profile switch (the preview already asked): stops a managed server, with no question.</summary>
    public async Task StopForSwitchAsync(OtherServerRow r)
    {
        if (r.Profile is not { } p || !r.IsRunning) return;
        r.StopRequested = true;
        r.CanUndo = false;
        await _host.Servers.StopAsync(p);
    }

    /// <summary>Servers other apps started that run now (for "Stop all").</summary>
    /// <summary>
    /// 0.61.0: asks a running server which name it answers to (Gufo names a model its own way, "Qwen4-35B-A3B" for
    /// qwen4-35b-a3b-q8); true once it answers. A server still loading doesn't, so this also says when it's ready.
    /// </summary>
    public async Task<bool> ProbeServedAsync(OtherServerRow r)
    {
        if (r.Probing) return r.ServedModel.Length > 0;
        r.Probing = true;
        try
        {
            var (models, _) = await ServerManager.QueryModelsAsync(r.Port, r.Kind);
            if (models is null || !r.IsRunning) return false;
            // Servers without a model list (some kinds) answer to the model they were started with.
            r.ServedModel = models.Count > 0 ? models[0] : r.Model;
            return true;
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { return false; }
        finally { r.Probing = false; }
    }

    public List<OtherServerRow> OutsideRunning() => Rows.Where(r => r.Outside is not null && r.IsRunning).ToList();

    /// <summary>For "Stop all" (the user already agreed): stops a server another app started.</summary>
    public Task StopOutsideForAllAsync(OtherServerRow r) =>
        r.Outside is { } o ? GufoProcesses.KillAndWaitAsync(new[] { o.Pid }, new[] { o.ParentPid }) : Task.CompletedTask;

    /// <summary>For a profile switch: starts a managed server without the memory question; returns an error or null.</summary>
    public string? StartForSwitch(OtherServerRow r)
    {
        if (r.Profile is not { } p || r.IsRunning) return null;
        r.StopRequested = false;
        r.CanUndo = false;
        r.Guard.Reset();
        r.IdleNote = null;
        return _host.Servers.Start(p);
    }

    [RelayCommand]
    private async Task Stop(OtherServerRow? r)
    {
        if (r is null) return;
        if (r.Profile is { } p)
        {
            // Asks only when stopping cuts something off; otherwise the card offers Undo instead.
            var open = GufoLog.OpenRequestsIn(_host.Settings.LogFileFor(p));
            var users = _host.Users.Warning(r.Port);
            if ((open.Count > 0 || users is not null) &&
                !Shell.Confirm($"Stop the {r.Kind.DisplayName()} server on port {r.Port}? Apps using it lose it until it's started again." +
                           (open.Count > 0 ? $"\n\n{GufoLog.Describe(open)}: stopping now cuts {(open.Count == 1 ? "it" : "them")} off." : "") +
                           (users is not null ? "\n\n" + users : ""), "Stop server")) return;
            r.StopRequested = true;
            r.CanUndo = false;
            await _host.Servers.StopAsync(p);
            r.UndoUntil = DateTime.Now + ServerViewModel.UndoFor;
            r.CanUndo = true;
            return;
        }
        if (r.Outside is not { } o) return;
        if (!Shell.Confirm($"Stop the {r.Kind.DisplayName()} server on port {r.Port} ({r.Model})?\n\n" +
                           $"{char.ToUpperInvariant(r.StartedBy[0])}{r.StartedBy[1..]}." + (_host.Users.Warning(r.Port) is { } w ? " " + w : "") + "\n\n" +
                           "Another app started it (for example an agent) and may be using it. Gufo Manager can't start it again " +
                           "unless you choose \"Manage this server\" first.", "Stop a server started elsewhere")) return;
        await GufoProcesses.KillAndWaitAsync(new[] { o.Pid }, new[] { o.ParentPid });
    }

    /// <summary>A managed server ended without Gufo Manager stopping it: restart it if that's turned on, within limits.</summary>
    private void OnStoppedUnexpectedly(OtherServerRow r)
    {
        if (r.Profile is not { } p) return;
        var action = r.Guard.OnStopped(_host.PauseAutoRestart, p.RestartOnCrash, DateTime.UtcNow);
        if (action == CrashGuard.Action.Nothing) return;
        var name = p.IsOtherEngine ? $"{p.Name} server (port {r.Port})" : $"{r.Kind.DisplayName()} server (port {r.Port})";
        var noun = p.IsOtherEngine ? "Server" : "Gufo server";   // 0.36.0: another engine's stop isn't Gufo's
        var why = StopReasons.ExplainLog(_host.Settings.LogFileFor(p), p.IsOtherEngine ? Engines.Find(p.Engine)?.Name ?? "The engine" : null);
        if (action == CrashGuard.Action.Tell) { _host.RaiseNotify(noun + " stopped", $"The {name} stopped by itself. {StopReasons.Describe(why)}", problem: true, page: Pages.Server); return; }
        if (action == CrashGuard.Action.TooMany)
        {
            _host.RaiseNotify(noun + " keeps stopping",
                $"The {name} stopped {CrashGuard.MaxRestarts + 1} times in {CrashGuard.Window.TotalMinutes:0} minutes, so it wasn't restarted again. {StopReasons.Describe(why)}", problem: true, page: Pages.Server);
            return;
        }
        var err = _host.Servers.Start(p);
        _host.RaiseNotify(err is null ? noun + " restarted" : noun + " stopped",
            err is null ? $"The {name} stopped unexpectedly and was started again. {why.Cause}" : $"The {name} stopped and couldn't be restarted: {err}", problem: true, page: Pages.Server);
    }

    [RelayCommand]
    private void Start(OtherServerRow? r)
    {
        if (r?.Profile is not { } p) return;
        if (!_host.OkToStart(p)) return;
        r.StopRequested = false;
        r.CanUndo = false;
        r.Guard.Reset();
        r.IdleNote = null;
        if (_host.Servers.Start(p) is { } err) Shell.Error($"Couldn't start the {r.Kind.DisplayName()} server: {err}");
    }

    /// <summary>Whether this saved server is running (its row has a process).</summary>
    public bool IsRunning(ServerProfile p) => Rows.Any(r => r.Profile == p && r.IsRunning);

    /// <summary>Starts a saved server from its Settings page: through its card's row when there is one yet, else directly.</summary>
    public void StartSaved(ServerProfile p)
    {
        if (Rows.FirstOrDefault(r => r.Profile == p) is { } row) { Start(row); return; }
        if (!_host.OkToStart(p)) return;
        if (_host.Servers.Start(p) is { } err) Shell.Error($"Couldn't start the {p.Kind.DisplayName()} server: {err}");
        Rebuild();
    }

    /// <summary>"Undo" after a Stop: starts it again with the same settings.</summary>
    [RelayCommand]
    private void Undo(OtherServerRow? r)
    {
        if (r is null || r.IsRunning) return;
        Start(r);
    }

    /// <summary>Turns a server started elsewhere into one Gufo Manager manages; it keeps running.</summary>
    [RelayCommand]
    private void Manage(OtherServerRow? r)
    {
        if (r?.Outside is not { } o) return;
        var p = OutsideServers.ToProfile(o, _host.Settings.Servers);
        if (!Shell.Confirm($"Let Gufo Manager manage the {r.Kind.DisplayName()} server on port {r.Port}?\n\n" +
                           $"It keeps running as it is. Gufo Manager then starts and stops it here, and starts it again after Gufo updates, " +
                           $"with the same options:\n   gufo {ServerArgs.Join(ServerArgs.Build(p, null, null))}\n" +
                           $"From its next start its log is {_host.Settings.LogFileFor(p)}.", "Manage this server")) return;
        _host.Settings.Servers.Add(p);
        _host.Save();
        _key = "";   // rebuild the rows on the next update
    }

    /// <summary>Removes a managed server from Gufo Manager; a running one keeps running (and shows as started elsewhere).</summary>
    [RelayCommand]
    private void Forget(OtherServerRow? r)
    {
        if (r?.Profile is not { } p) return;
        if (!UndoBar.Instance.Proceed($"Stop managing the {r.Kind.DisplayName()} server on port {r.Port}? It keeps running if it is; " +
                           "Gufo Manager no longer starts or stops it here; it then shows as started elsewhere.", "Stop managing")) return;
        var servers = _host.Settings.Servers;
        int at = servers.IndexOf(p);
        // What Forget takes out of the profiles (memberships and aliases), to put back on Undo.
        var before = _host.Settings.Profiles.Select(t => (t, Servers: t.Servers.ToList(), Aliases: new Dictionary<string, string>(t.Aliases, StringComparer.OrdinalIgnoreCase))).ToList();
        servers.Remove(p);
        ProfileSwitch.Forget(_host.Settings.Profiles, p.Id);
        _host.Save();
        _key = "";
        UndoBar.Instance.Offer($"Gufo Manager no longer manages the {r.Kind.DisplayName()} server on port {r.Port}.", () =>
        {
            if (!servers.Contains(p)) servers.Insert(Math.Clamp(at, 0, servers.Count), p);
            foreach (var (t, s, a) in before)
            {
                t.Servers = s;
                t.Aliases.Clear();
                foreach (var kv in a) t.Aliases[kv.Key] = kv.Value;
            }
            _host.Save();
            _key = "";
        });
    }
}
