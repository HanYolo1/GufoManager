using System.Collections.ObjectModel;
using GufoManager.Core.Gateway;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// Starts nobody clicked: one queue for apps, agents and groups, each group's own rules, and the questions they ask on
/// the Run page. Only models of the same group are stopped for one, and never one that's answering, that another
/// group in use has, or that the user started (unless they allowed it).
/// </summary>
public sealed partial class MainViewModel
{
    private readonly StartQueue _starts = new();
    private readonly Dictionary<string, DateTime> _reservedAt = new();
    /// <summary>Models an app or agent started; every other running one counts as started by hand.</summary>
    private readonly HashSet<string> _autoStarted = new();
    /// <summary>Groups started since Gufo Manager opened, by a click or for an app.</summary>
    private readonly HashSet<string> _startedGroups = new();
    /// <summary>When the Gateway last passed each model a request.</summary>
    private readonly Dictionary<string, DateTime> _lastRequest = new();

    public ObservableCollection<StartQuestion> StartQuestions { get; } = new();

    private List<ModelGroup> GroupsInUse(IReadOnlyList<ServerNow> now) =>
        ModelGroups.InUse(_host.Settings.Groups, now, StartedGroups(), _host.Settings.LastGroupId);

    /// <summary>The groups started and not ended since: one whose models all stopped no longer counts.</summary>
    private HashSet<string> StartedGroups()
    {
        if (!_switching)
            _startedGroups.RemoveWhere(id => _host.Settings.Groups.FirstOrDefault(g => g.Id == id) is not { } g
                || !g.Models.Any(m => IsUp(m) || DateTime.Now - _lastRequest.GetValueOrDefault(m) < TimeSpan.FromSeconds(15)));
        return _startedGroups;
    }

    private const string OthersStarting = "Other models are being started or stopped in Gufo Manager. Try again shortly.";

    /// <summary>This start's turn, or null when it doesn't come in time.</summary>
    private async Task<IDisposable?> TurnWithinAsync(TimeSpan wait, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(wait);
        try { return await _starts.TurnAsync(limit.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }

    /// <summary>Notes a start: its memory is kept aside until it has loaded, and who started it.</summary>
    private void NoteStart(ServerProfile p, bool auto)
    {
        if (NeedOf(p) is > 0 and var need) { _starts.Reserve(p.Id, need); _reservedAt[p.Id] = DateTime.Now; }
        if (auto) _autoStarted.Add(p.Id); else _autoStarted.Remove(p.Id);
        _lastRequest[p.Id] = DateTime.Now;
    }

    /// <summary>GPU memory a model uses now, by Windows' numbers.</summary>
    private long UsedBy(string id) =>
        (id == TextServer.Profile.Id ? TextServer.Pid : OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == id)?.Pid) is { } pid ? _lastGpu.GetValueOrDefault(pid) : 0;

    private bool IsReady(string id) => id == TextServer.Profile.Id
        ? TextServer.State == ServerState.Running && TextServer.ServedModel.Length > 0
        : OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == id) is { IsRunning: true, ServedModel.Length: > 0 };

    private bool IsUp(string id) => id == TextServer.Profile.Id ? TextServer.IsManagedRunning : OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == id)?.IsRunning == true;

    /// <summary>Memory kept aside for models still loading, less what they already use. Ones that loaded or ended are let go.</summary>
    private long PendingBytes()
    {
        foreach (var (id, at) in _reservedAt.ToList())
        {
            var age = DateTime.Now - at;
            if (IsReady(id) || (age > TimeSpan.FromSeconds(15) && !IsUp(id)) || age > TimeSpan.FromMinutes(10)) { _starts.Release(id); _reservedAt.Remove(id); }
        }
        return _starts.Outstanding(UsedBy);
    }

    /// <summary>The memory picture with what loading models will still take.</summary>
    private MemoryPlan WithPending(MemoryPlan m) =>
        PendingBytes() is > 0 and var more ? new MemoryPlan(m.Total, Math.Max(m.Used, m.ServersBytes) + more, m.Servers, m.WarnPercent) : m;

    /// <summary>GPU memory that may still be used before the warning, from numbers at most 2 seconds old; null when the GPU's size isn't known.</summary>
    /// <param name="fresh">Read them again now, such as after a stop.</param>
    private async Task<long?> RoomNowAsync(bool fresh = false)
    {
        if (_host.Settings.GpuTotalBytes <= 0) return null;
        if (fresh || Environment.TickCount64 - _memoryTick > 2000) await ReadMemoryAsync();
        return _memory is { Total: > 0 } m ? (long)(m.Total * (m.WarnPercent / 100.0)) - Math.Max(m.Used, m.ServersBytes) - PendingBytes() : null;
    }

    /// <summary>What a model needs: 0 for one Gufo streams from the SSD (it fits in what's free), null when it isn't known.</summary>
    private long? NeedOf(ServerProfile p) => !p.IsOtherEngine && Models.Streams(p.Model) ? 0 : EstimateFor(p)?.Bytes;

    /// <summary>The group's other running models, as the rules see them.</summary>
    private List<RunningModel> RunningIn(ModelGroup? group, string exceptId, IReadOnlyList<ServerNow> now)
    {
        if (group is null) return new();
        var others = GroupsInUse(now).Where(g => g != group).ToList();
        return ModelGroups.Members(group, now).Where(m => m.Running && m.Id != exceptId).Select(m =>
        {
            var p = _host.Settings.FindServer(m.Id);
            var last = new[] { _lastRequest.GetValueOrDefault(m.Id), p is null ? default : _host.Users.LastUsedAt(p.Port) ?? default }.Max();
            return new RunningModel(m.Id, m.Name, m.GpuBytes, last, StartingForApp(m.Id) || m.Busy is not null || Gateway.InFlightFor(m.Id) > 0,
                !_autoStarted.Contains(m.Id), others.Any(g => g.Models.Contains(m.Id)));
        }).ToList();
    }

    /// <summary>
    /// Decides and makes one start an app asked for: waits its turn, follows the group's rules, asks when they say so,
    /// and stops only what they allow. Null once the model is starting (or already runs), else why not.
    /// </summary>
    /// <param name="by">The connection that asks, which is held to its own groups; null for a program without one.</param>
    /// <param name="ct">Nobody waits for it any more: the question goes, and nothing is stopped or started.</param>
    private async Task<string?> StartByRulesAsync(ServerProfile p, string name, string app, TimeSpan wait, Connection? by, CancellationToken ct)
    {
        bool agreed = false, unanswered = false, said = false;
        IReadOnlyList<string>? mayStop = null;   // what the user agreed to stop
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            StartQuestion? question = null;
            StartDecision d;
            GroupRules rules;
            using (var turn = await TurnWithinAsync(wait, ct))
            {
                if (turn is null) return $"{name} can't start yet. {OthersStarting}";
                ct.ThrowIfCancellationRequested();
                // Before the rest is read, so nothing changes between that and the decision.
                var room = IsUp(p.Id) ? null : await RoomNowAsync();
                ct.ThrowIfCancellationRequested();
                // Read again at each turn: the connection may have been removed or changed while this waited.
                var scope = by is null ? null : ScopeNow(by);
                if (by is not null && !(scope is { MayStart: true } && scope.Models.Contains(p.Id))) return $"{name} wasn't started: {by.Name} may no longer start it.";
                if (IsUp(p.Id)) return null;
                if (!p.IsOtherEngine && _host.Servers.StartsHeld) return $"{name} can't start yet: {ServerManager.StartsHeldText}";
                var now = ServersNow();
                var group = ModelGroups.ForStart(p.Id, GroupsInUse(now), scope?.Groups ?? _host.Settings.Groups);
                rules = group?.Rules ?? _host.Settings.NewGroupRules;
                var others = RunningIn(group, p.Id, now);
                var need = NeedOf(p);
                bool byHand = _host.Settings.MayStopHandStarted;
                if (mayStop is not null)
                {
                    // The user agreed to stop these and no others; one that got busy, or that a group started meanwhile uses, stays.
                    var agreedTo = others.Where(m => mayStop.Contains(m.Id)).ToList();
                    d = need is null ? StartDecision.Go : StartRules.Decide(name, need, room, agreedTo, WhenFull.StopLeastRecentlyUsed, true);
                }
                else d = unanswered ? StartRules.Unanswered(name, need, room, others, rules.NoAnswer, byHand)
                                    : StartRules.Decide(name, need, room, others, rules.WhenFull, byHand);

                if (!agreed && !unanswered && (d.Verdict == StartVerdict.Ask || (rules.OnDemand == OnDemand.AskFirst && d.Verdict != StartVerdict.Refuse)))
                {
                    // What a yes would stop: nothing, or the least recently used that make room (hand-started ones too: the user decides).
                    var stop = need is { } n && room is { } r && n > r
                        ? d.Verdict == StartVerdict.StopThenStart ? d.Stop : StartRules.MakeRoom(n - r, others, true) : Array.Empty<RunningModel>();
                    if (stop is null) d = StartRules.Decide(name, need, room, others, WhenFull.StopLeastRecentlyUsed, true);   // a yes couldn't make room: say why
                    else
                    {
                        mayStop = stop.Select(m => m.Id).ToList();
                        question = Ask(name, app, d.Reason, stop, rules);
                    }
                }
                if (question is null && d.Verdict is StartVerdict.Start or StartVerdict.StopThenStart)
                {
                    if (d.Stop.Count == 0 || await MakeRoomAsync(d.Stop, name, need ?? 0))
                    {
                        if (ct.IsCancellationRequested) return $"{name} wasn't started: nobody waits for it any more.";
                        if (await StartNowAsync(p) is { } err) return $"{name} didn't start: {err}";
                        NoteStart(p, auto: true);
                        if (group is not null) { _startedGroups.Add(group.Id); _chipsKey = ""; }
                        return null;
                    }
                    d = new(StartVerdict.Refuse, Array.Empty<RunningModel>(), $"{name} needs more GPU memory than could be freed.");
                }
            }
            if (question is not null)
            {
                var yes = await AnswerAsync(question, ct);
                if (yes == false) return $"{name} wasn't started: declined in Gufo Manager.";
                agreed = yes == true; unanswered = yes is null;
                if (unanswered)
                {
                    mayStop = null;
                    if (rules.OnDemand == OnDemand.AskFirst)
                        return $"{name} wasn't started: Gufo Manager asks first, and nobody answered.";
                }
                waited.Restart();   // the wait for memory starts after the answer
                continue;
            }
            // It doesn't fit and nothing may stop: wait for memory to free up, unless the group says to refuse.
            if (waited.Elapsed >= wait || rules.WhenFull == WhenFull.Refuse)
                return $"{d.Reason} Stop a model in Gufo Manager, or change the group's rules.";
            if (!said) { _host.Activity.Record($"Gateway: {app} asked for {name}; waiting for GPU memory to free up"); said = true; }
            await Task.Delay(2000, ct);
        }
    }

    private async Task<string?> StartNowAsync(ServerProfile p)
    {
        if (p.Id != TextServer.Profile.Id)
            return OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == p.Id) is { } row ? await OtherServers.StartForSwitchAsync(row) : "it no longer exists in Gufo Manager";
        for (int i = 0; TextServer.Busy && i < 60; i++) await Task.Delay(500);
        return await TextServer.StartForSwitchAsync(ask: false);
    }

    /// <summary>Stops these, each only if it answers nothing at that moment, then waits for Windows to report the memory free.</summary>
    private async Task<bool> MakeRoomAsync(IReadOnlyList<RunningModel> stop, string forName, long need)
    {
        var held = new List<string>();
        var stopped = new HashSet<string>();
        try
        {
            // All or nothing: hold every one first, so a request that arrives now waits instead of being cut off.
            foreach (var m in stop)
            {
                if (!Gateway.TryHold(m.Id)) return false;
                held.Add(m.Id);
            }
            // Checked for all before the first one stops: an app may also use a model at its own address, past the Gateway.
            if (ServersNow().FirstOrDefault(x => held.Contains(x.Id) && x.Busy is not null) is { } busy)
            {
                _host.Activity.Record($"Stopped nothing for {forName}: {busy.Name} is busy ({busy.Busy})");
                return false;
            }
            foreach (var m in stop)
            {
                var r = await McpStopAsync(m.Id, notify: false);
                if (r.IsError) { _host.Activity.Record($"Didn't stop {m.Name} for {forName}: {r.Text}"); return false; }
                stopped.Add(m.Id);
                _gatewayStarted.Remove(m.Id); _autoStarted.Remove(m.Id);
                _host.Activity.Record($"Stopped {m.Name} to make room for {forName}");
            }
        }
        finally { foreach (var id in held) Gateway.Unhold(id, stopped.Contains(id) ? forName : null); }
        for (int i = 0; i < 15; i++)
        {
            if (await RoomNowAsync(fresh: true) is not { } room || room >= need) return true;
            await Task.Delay(1000);
        }
        return false;
    }

    private StartQuestion Ask(string name, string app, string reason, IReadOnlyList<RunningModel> stop, GroupRules rules)
    {
        var by = DateTime.Now.AddSeconds(AnswerSeconds).ToShortTimeString();
        var names = GroupSwitch.Join(stop.Select(m => m.Name).ToList());
        bool backup = rules.OnDemand == OnDemand.Start && rules.NoAnswer == WhenFull.StopLeastRecentlyUsed && stop.Count > 0;
        return new StartQuestion
        {
            Title = $"{app} asks for {name}",
            Reason = stop.Count > 0 ? $"{reason} Starting it stops {names}.".Trim() : reason.Length > 0 ? reason : "It fits beside what runs now.",
            YesText = stop.Count == 0 ? "Start it" : stop.Count == 1 ? $"Stop {names} and start it" : $"Stop {stop.Count} models and start it",
            NoAnswerText = $"No answer by {by}: " + (backup ? "the group's least recently used model stops, unless you started it." : "it isn't started."),
        };
    }

    private async Task<bool?> AnswerAsync(StartQuestion q, CancellationToken ct)
    {
        StartQuestions.Add(q);
        _host.RaiseNotify(q.Title, "Answer on the Run page. " + q.NoAnswerText, page: Pages.Server);
        try
        {
            var yes = await q.WaitAsync(TimeSpan.FromSeconds(AnswerSeconds), ct);
            _host.Activity.Record($"{q.Title}: " + (yes switch { true => q.YesText, false => "not started, as you chose", _ => "no answer" }));
            return yes;
        }
        catch (OperationCanceledException) { _host.Activity.Record($"{q.Title}: it stopped waiting, so the question went"); throw; }
        finally { StartQuestions.Remove(q); }
    }

    // ---- Run page, the groups' options menu
    private int AnswerSeconds => Math.Clamp(_host.Settings.StartAnswerSeconds, 15, 600);
    public bool AnswerIn30 { get => AnswerSeconds == 30; set => SetAnswer(30); }
    public bool AnswerIn60 { get => AnswerSeconds == 60; set => SetAnswer(60); }
    public bool AnswerIn120 { get => AnswerSeconds == 120; set => SetAnswer(120); }
    public bool AnswerIn300 { get => AnswerSeconds == 300; set => SetAnswer(300); }
    private void SetAnswer(int seconds)
    {
        if (_host.Settings.StartAnswerSeconds != seconds)
        {
            _host.Settings.StartAnswerSeconds = seconds; _host.Save();
            _host.Activity.Record($"Questions about a start wait {seconds} s for an answer");
        }
        foreach (var n in new[] { nameof(AnswerIn30), nameof(AnswerIn60), nameof(AnswerIn120), nameof(AnswerIn300) }) OnPropertyChanged(n);
    }

    public bool MayStopHandStarted
    {
        get => _host.Settings.MayStopHandStarted;
        set
        {
            if (_host.Settings.MayStopHandStarted == value) return;
            _host.Settings.MayStopHandStarted = value; _host.Save();
            _host.Activity.Record(value ? "Starts for apps and agents may stop models you started" : "Starts for apps and agents never stop models you started");
            OnPropertyChanged();
        }
    }
}
