using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// Redesign: a row of the Server page's "Running" list, the same for the text server's place and every other setup
/// or outside server: line 1 the name and type, line 2 the key facts (state, memory, who uses it) or a note.
/// </summary>
public sealed partial class RunningItem : ObservableObject
{
    public RunningItem(string key, object card) { Key = key; Card = card; }
    public string Key { get; }
    /// <summary>The <see cref="ServerViewModel"/> or <see cref="OtherServerRow"/> the commands act on.</summary>
    public object Card { get; }
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _typeText = "";
    [ObservableProperty] private string _line = "";
    /// <summary>The line is a note to act on (newer model files): shown in the accent colour.</summary>
    [ObservableProperty] private bool _lineIsNote;
    [ObservableProperty] private StatusTone _tone;
    [ObservableProperty] private bool _isManaged = true;
    [ObservableProperty] private bool _canRestart;
    [ObservableProperty] private bool _hasNotice;
    [ObservableProperty] private string _noticeAction = "";
    [ObservableProperty] private bool _isText;
    /// <summary>More about the note (the model notice's detail); the line itself otherwise.</summary>
    [ObservableProperty] private string _lineTip = "";
    public string StopName => $"Stop {Title}";
    public string MoreName => $"More for {Title}";
    partial void OnTitleChanged(string value) { OnPropertyChanged(nameof(StopName)); OnPropertyChanged(nameof(MoreName)); }
    public override string ToString() => Title;
}

public sealed partial class MainViewModel
{
    private readonly Dictionary<string, RunningItem> _runningItems = new();
    /// <summary>When each setup was first seen loading, to measure how long its load takes.</summary>
    private readonly Dictionary<string, DateTime> _loadStarted = new();
    /// <summary>Ideas: when each Running row was first seen running (answering), for "Running for 2 h" in its tooltip.</summary>
    private readonly Dictionary<string, DateTime> _runningSince = new();

    /// <summary>The Running list's rows, updated in place (no flicker, focus kept).</summary>
    private List<RunningItem> RunningRowsNow()
    {
        var now = DateTime.Now;
        var list = new List<RunningItem>();
        bool saveNeeded = false;
        var t = TextServer;
        if (t.State != ServerState.Stopped)
        {
            var it = Item("text:" + t.Profile.Id, t);
            bool outside = t.State == ServerState.External;
            bool loading = t.State == ServerState.Starting;
            it.Title = outside ? (t.ServedModel.Length > 0 ? t.ServedModel : "Text server") : Name(t.Profile);
            it.TypeText = outside ? "Text, started by another app" : t.Profile.Kind.DisplayName();
            it.IsManaged = !outside;
            it.IsText = true;
            it.CanRestart = !outside && t.State == ServerState.Running;
            it.Tone = t.StateTone;
            it.HasNotice = t.HasModelNotice;
            it.NoticeAction = t.ModelNoticeAction;
            Facts(it, t.HasModelNotice ? t.ModelNoticeText : null,
                t.State == ServerState.Running ? "" : t.StateLabel + (loading ? LoadingFor(t.Profile) : ""),
                outside ? "" : ModelFact(t.Profile, it.Title), Short(t.GpuText) is { Length: > 0 } tg ? tg : outside ? "" : SizeFact(t.Profile), outside ? "" : ContextFact(t.Profile, t.LoadedContext), t.UsedByText, t.ContextMeterText, t.ShowStatusDetail ? t.StatusDetail : "");
            if (t.HasModelNotice && t.ModelNoticeDetail.Length > 0) it.LineTip = t.ModelNoticeDetail;
            Since(it, t.State is ServerState.Running or ServerState.External);
            if (!outside) saveNeeded |= Track(t.Profile, loading, t.State == ServerState.Running, now);
            list.Add(it);
        }
        foreach (var r in OtherServers.Rows.Where(r => r.IsRunning).ToList())
        {
            var it = Item(r.Profile is { } p ? "setup:" + p.Id : "pid:" + r.Outside?.Pid, r);
            it.IsManaged = r.IsManaged;
            it.IsText = r.Kind == ServerKind.Llm;
            it.Title = r.Profile is { } rp ? Name(rp) : r.ModelDisplay.Length > 0 ? r.ModelDisplay : r.KindTitle;
            it.TypeText = r.IsManaged ? (r.IsOtherEngine ? r.KindTitle : r.Kind.DisplayName()) : $"{r.Kind.DisplayName()}, started by another app";
            it.Tone = r.Tone;
            it.CanRestart = false;
            Facts(it, null, r.IsLoading ? "Loading" + (r.Profile is { } lp ? LoadingFor(lp) : "") : "",
                r.Profile is { } mp ? ModelFact(mp, it.Title) : "", r.OnNpu ? "on the NPU" : "",
                Short(r.GpuText) is { Length: > 0 } g ? g : r.Profile is { } sp ? SizeFact(sp) : "", r.Profile is { } cp ? ContextFact(cp, _extraServers.GetValueOrDefault(cp)?.LoadedContext) : "", r.UsedBy,
                r.Health.StartsWith("not answering", StringComparison.Ordinal) ? r.Health : "");
            Since(it, !r.IsLoading);
            if (r.Profile is { } tp) saveNeeded |= Track(tp, r.IsLoading, !r.IsLoading, now);
            list.Add(it);
        }
        foreach (var gone in _runningItems.Keys.Except(list.Select(i => i.Key)).ToList()) { _runningItems.Remove(gone); _runningSince.Remove(gone); }
        if (saveNeeded) _host.Save();
        return list;

        RunningItem Item(string key, object card)
        {
            if (!_runningItems.TryGetValue(key, out var it) || it.Card != card) _runningItems[key] = it = new RunningItem(key, card);
            return it;
        }
        // The tooltip's second line: how long it has run (counted from when this Gufo Manager first saw it answer)
        void Since(RunningItem it, bool running)
        {
            if (!running) { _runningSince.Remove(it.Key); return; }
            var since = _runningSince.TryGetValue(it.Key, out var s) ? s : _runningSince[it.Key] = now;
            if (now - since >= TimeSpan.FromMinutes(1)) it.LineTip += Environment.NewLine + "Running for " + Format.Span(now - since);
        }
        static string Short(string gpu) => gpu.Replace(" GPU memory", "", StringComparison.Ordinal);
        string LoadingFor(ServerProfile p) => _loadStarted.TryGetValue(p.Id, out var since) ? $" · {Format.Elapsed(now - since)}" + (p.LoadSeconds > 0 ? $" of about {Format.Elapsed(TimeSpan.FromSeconds(p.LoadSeconds))}" : "") : "";
    }

    private static string Name(ServerProfile p) => p.DisplayName;

    /// <summary>Line 2's facts: the model (when the setup has a name of its own), its size, and the context.</summary>
    private string ModelFact(ServerProfile p, string title) => ModelOf(p)?.Display is { } d && !string.Equals(d, title, StringComparison.OrdinalIgnoreCase) ? d : "";
    private string SizeFact(ServerProfile p) => ModelOf(p) is { Bytes: > 0 } m ? Format.Size(m.Bytes) : "";
    /// <summary>The context it runs with: what the log says it loaded, else what it was started with (0: the model's own, not known).</summary>
    private static string ContextFact(ServerProfile p, int? loaded = null) =>
        p.Kind != ServerKind.Llm ? "" : (loaded is > 0 ? loaded.Value : p.StartContext) is > 0 and var c ? Display.ContextShort(c) + " context" : "";

    private static void Facts(RunningItem it, string? note, params string[] facts)
    {
        it.LineIsNote = note is not null;
        var line = string.Join("  ·  ", facts.Where(f => f.Length > 0));
        it.Line = note ?? (line.Length > 0 ? line : "Running");
        it.LineTip = it.Line;
    }

    /// <summary>Measures a load (first seen loading → answering) and marks when it was last used; true when settings changed.</summary>
    private bool Track(ServerProfile p, bool loading, bool ready, DateTime now)
    {
        bool changed = false;
        if (loading) _loadStarted.TryAdd(p.Id, now);
        else if (ready && _loadStarted.Remove(p.Id, out var since))
        {
            int secs = (int)Math.Round((now - since).TotalSeconds);
            if (secs is > 0 and < 3600) { p.LoadSeconds = secs; changed = true; }
        }
        if (ready && (p.LastUsed is not { } last || now - last > TimeSpan.FromHours(1))) { p.LastUsed = now; changed = true; }
        return changed;
    }
}
