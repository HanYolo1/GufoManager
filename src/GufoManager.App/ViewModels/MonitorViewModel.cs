using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gateway;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>A running model on Monitor > Live.</summary>
public sealed record LiveRow(string Name, string Doing, string Speed, string Apps);

/// <summary>A model's speed over time; the line is scaled between its slowest and fastest day.</summary>
public sealed record TrendRow(string Server, string Speed, string Text, string Range, PointCollection Points);

/// <summary>A request on Monitor > Requests: one line, and what a click opens.</summary>
public sealed class RequestRow
{
    public RequestRow(MonitoredRequest r)
    {
        Of = r;
        var q = r.Request;
        Time = r.Ended.ToString(r.Ended.Date == DateTime.Today ? "HH:mm:ss" : "d MMM HH:mm", CultureInfo.CurrentCulture);
        Took = q.DurationMs is { } ms ? Seconds(ms) : "";
        Result = r.Failed ? "failed" : q.DecodeTps is > 0 and var tps ? $"{tps:0} tokens/s" : "done";
        if (r.Parts is { } p)
        {
            HasParts = true;
            // A part too short to see still gets a sliver, so the bar never looks as if it didn't happen.
            double least = (p.Waiting + p.Reading + p.Writing) * 0.004;
            (WaitingWidth, ReadingWidth, WritingWidth) = (new(Math.Max(p.Waiting, least), GridUnitType.Star), new(Math.Max(p.Reading, least), GridUnitType.Star), new(Math.Max(p.Writing, least), GridUnitType.Star));
            PartsText = $"Waited {Seconds(p.Waiting)}  →  read the prompt {Seconds(p.Reading)}  →  wrote {Seconds(p.Writing)}";
        }
        var d = new List<string>();
        if (q.PromptTokens is { } pt) d.Add($"{pt:N0} tokens in" + (q.CachedTokens is > 0 and var c ? $", {c:N0} of them remembered" : ""));
        if (q.GeneratedTokens is { } g) d.Add($"{g:N0} tokens out");
        if (q.PromptTps is > 0 and var pps) d.Add($"read at {pps:N0} tokens/s");
        if (q.Acceptance is { } a) d.Add($"speed-up: {a:0}% of its guesses were right");
        Detail = string.Join("  ·  ", d);
        Why = RequestMonitor.Explain(r);
    }

    public MonitoredRequest Of { get; }
    public string Time { get; }
    public string App => Of.App;
    public string Model => Of.Model;
    public string Took { get; }
    public string Result { get; }
    public bool Failed => Of.Failed;
    public bool HasParts { get; }
    public GridLength WaitingWidth { get; } = new(0);
    public GridLength ReadingWidth { get; } = new(0);
    public GridLength WritingWidth { get; } = new(0);
    public string PartsText { get; } = "";
    public string Detail { get; }
    public string Why { get; }
    public bool HasLog => Of is { ServerId: not null, LogId.Length: > 0 };
    public override string ToString() => $"{Time}, {App}, {Model}, {Took}, {Result}";

    private static string Seconds(double ms) => ms < 60_000 ? $"{ms / 1000:0.0} s" : GufoLog.Elapsed(TimeSpan.FromMilliseconds(ms));
}

/// <summary>
/// Monitor: what runs now, the last requests (names, times and counts only, in memory only) and each model's speed over time.
/// Filled by the two-second check from Gufo's logs, and by the Gateway for which app or connection asked.
/// </summary>
public sealed partial class MonitorViewModel(AppHost host, WorkViewModel work) : ObservableObject
{
    private const string AnyApp = "All apps", AnyModel = "All models", GroupPrefix = "Group: ";
    private readonly RequestMonitor _monitor = new();
    private readonly Dictionary<string, LiveRow> _live = new();
    private readonly Dictionary<string, string> _idOf = new();   // usage name -> model settings id, for "slower when shared"
    private bool _changed = true;

    public ObservableCollection<LiveRow> Live { get; } = new();
    public bool HasLive => Live.Count > 0;
    [ObservableProperty] private string _summary = "";

    public ObservableCollection<RequestRow> Rows { get; } = new();
    public ObservableCollection<string> AppChoices { get; } = new() { AnyApp };
    public ObservableCollection<string> ModelChoices { get; } = new() { AnyModel };
    [ObservableProperty] private string? _appChoice = AnyApp;
    [ObservableProperty] private string? _modelChoice = AnyModel;
    [ObservableProperty] private string _search = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AllRequests))] private bool _problemsOnly;
    public bool AllRequests { get => !ProblemsOnly; set { if (value) ProblemsOnly = false; } }
    [ObservableProperty] private RequestRow? _picked;
    [ObservableProperty] private string _emptyText = "";
    public bool HasAny => _monitor.All.Count > 0;

    public ObservableCollection<TrendRow> Trends { get; } = new();
    public bool HasTrends => Trends.Count > 0;

    partial void OnAppChoiceChanged(string? value) => FillRows();
    partial void OnModelChoiceChanged(string? value) => FillRows();
    partial void OnSearchChanged(string value) => FillRows();
    partial void OnProblemsOnlyChanged(bool value) => FillRows();

    /// <summary>A request ended in a server's log.</summary>
    public void Add(ServerProfile p, string server, CreditedRequest r, DateTime now)
    {
        var ended = RequestMonitor.EndedAt(r.Request, now);
        var by = _monitor.GatewayAnswerFor(p.Id, ended, r.Request.DurationMs);
        var request = new MonitoredRequest(ended, p.Id, p.Name, by?.App ?? AppNames.Display(r.Client), r.Request.Id, r.Request);
        _monitor.Add(request);
        if (by?.ConnectionId is { } connection) work.Add(connection, request);
        _idOf[server] = p.Id;
        _changed = true;
    }

    /// <summary>The Gateway answered or turned away a request: who asked, and why it failed when no server saw it.</summary>
    public void FromGateway(GatewayRecord r, string app)
    {
        if (r.ServerId is { } id && r.Status < 400) { _monitor.Note(new GatewayAnswer(r.Time, id, app, r.Milliseconds, r.ConnectionId)); return; }
        // Looking at the model list, and strangers (counted on Connect), aren't requests to a model.
        if (r.Error is null || r.Asked.Length == 0 || r.Method != "POST" || r.Status is 401 or 403 || r.Path == "/mcp" || r.Path.StartsWith("/gufo/", StringComparison.Ordinal)) return;
        // The model answered, so its log has the failure. What the Gateway refused itself is in no log.
        if (r.ServerId is { } served && r.FirstByteMilliseconds is not null) { _monitor.Note(new GatewayAnswer(r.Time, served, app, r.Milliseconds, r.ConnectionId)); return; }
        var refused = new MonitoredRequest(r.Time, r.ServerId, (r.ServerId is { } sid ? host.Settings.FindServer(sid)?.Name : null) ?? r.Asked, app, "", new FinishedRequest(null, r.Path, null, null, r.Milliseconds) { Ok = false, Status = r.Status }, r.Error);
        _monitor.Add(refused);
        if (r.ConnectionId is { } connection) work.Add(connection, refused);
        _changed = true;
    }

    /// <summary>What a server does now, from its log's end.</summary>
    public void Look(ServerProfile p, string server, IReadOnlyList<GufoLogLine> lines, IReadOnlyCollection<string> apps, bool up, DateTime now)
    {
        _idOf[server] = p.Id;
        if (!up) { _live.Remove(p.Id); return; }
        int open = GufoLog.OpenRequests(lines).Count, atOnce = GufoLog.LastLoad(lines)?.Sessions ?? p.Sessions;
        int waiting = atOnce > 0 ? Math.Max(0, open - atOnce) : 0;
        var last = GufoLog.LastFinished(lines);
        _live[p.Id] = new LiveRow(p.DisplayName,
            lines.Count == 0 ? "Running" : open == 0 ? "Idle" : $"Answering {open - waiting}" + (waiting > 0 ? $", {waiting} waiting" : ""),
            last?.DecodeTps is > 0 and var tps ? $"{tps:0} tokens/s in its last answer" : lines.Count == 0 ? "Started elsewhere, so its requests aren't known" : last is null ? open > 0 ? "None finished yet" : "No request yet" : "",
            apps.Count == 0 ? "" : "Used by " + string.Join(", ", apps.Select(AppNames.Display).Order(StringComparer.CurrentCultureIgnoreCase)));
    }

    /// <summary>Brings the views up to date, when one of them shows.</summary>
    public void Refresh(bool shown)
    {
        foreach (var gone in _live.Keys.Where(id => host.Settings.FindServer(id) is null).ToList()) _live.Remove(gone);
        if (!shown) return;
        var live = _live.Values.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (!live.SequenceEqual(Live)) { Live.Clear(); foreach (var r in live) Live.Add(r); OnPropertyChanged(nameof(HasLive)); }
        var hour = _monitor.All.Where(r => r.Ended > DateTime.Now.AddHours(-1)).ToList();
        int bad = hour.Count(r => r.Failed);
        Summary = hour.Count == 0 ? _live.Values.Any(r => r.Doing.StartsWith("Answering", StringComparison.Ordinal)) ? "No requests finished in the last hour" : "No requests in the last hour" : $"{hour.Count:N0} request{(hour.Count == 1 ? "" : "s")} in the last hour" + (bad == 0 ? "" : $", {bad} failed");
        if (!_changed) return;
        _changed = false;
        FillChoices(AppChoices, AnyApp, _monitor.All.Select(r => r.App));
        FillChoices(ModelChoices, AnyModel, _monitor.All.Select(r => r.Model), host.Settings.Groups.Select(g => GroupPrefix + g.Name));
        FillRows();
        FillTrends();
    }

    /// <summary>Adds and removes only what changed, so the picked choice stays picked.</summary>
    private static void FillChoices(ObservableCollection<string> list, string any, params IEnumerable<string>[] names)
    {
        var want = names.SelectMany(n => n.Distinct().Order(StringComparer.CurrentCultureIgnoreCase)).Prepend(any).Distinct().ToList();
        foreach (var gone in list.Except(want).ToList()) list.Remove(gone);
        for (int i = 0; i < want.Count; i++)
            if (i >= list.Count || list[i] != want[i]) { list.Remove(want[i]); list.Insert(Math.Min(i, list.Count), want[i]); }
    }

    private void FillRows()
    {
        var group = ModelChoice?.StartsWith(GroupPrefix, StringComparison.Ordinal) == true ? host.Settings.Groups.FirstOrDefault(g => g.Name == ModelChoice[GroupPrefix.Length..]) : null;
        var q = Search.Trim();
        var show = _monitor.All.Where(r => (!ProblemsOnly || r.Failed)
            && (AppChoice is null or AnyApp || r.App == AppChoice)
            && (ModelChoice is null or AnyModel || (group is not null ? r.ServerId is { } id && group.Models.Contains(id) : r.Model == ModelChoice))
            && (q.Length == 0 || new[] { r.App, r.Model, r.LogId, r.Request.Path, RequestMonitor.Explain(r) }.Any(s => s.Contains(q, StringComparison.CurrentCultureIgnoreCase)))).ToList();
        if (!show.SequenceEqual(Rows.Select(r => r.Of)))
        {
            var picked = Picked?.Of;
            Rows.Clear();
            foreach (var r in show) Rows.Add(new RequestRow(r));
            Picked = picked is null ? null : Rows.FirstOrDefault(r => r.Of == picked);
        }
        EmptyText = Rows.Count > 0 ? "" : HasAny ? "Nothing matches." : "No requests yet. They show here as apps use your models.";
        OnPropertyChanged(nameof(HasAny));
    }

    private void FillTrends()
    {
        Trends.Clear();
        foreach (var t in SpeedTrend.Build(host.UsageBook.Rows, DateTime.Today).Take(12))
        {
            double low = t.Days.Min(d => d.TokensPerSecond), high = t.Days.Max(d => d.TokensPerSecond), span = Math.Max(high - low, high * 0.1);
            var first = t.Days[0].Day;
            double days = Math.Max(1, (t.Days[^1].Day - first).TotalDays);
            var line = new PointCollection(t.Days.Select(d => new Point(2 + (d.Day - first).TotalDays / days * 156, 26 - (d.TokensPerSecond - low) / span * 24)));
            if (line.Count == 1) line = new(new[] { new Point(2, 14), new Point(158, 14) });
            line.Freeze();
            var slower = _idOf.TryGetValue(t.Server, out var id) ? _monitor.SlowerWhenShared(id) : null;
            var text = string.Join("; ", new[] { t.Text, slower is { } s ? $"{s * 100:0}% slower when it answers two or more at once" : "" }.Where(x => x.Length > 0));
            Trends.Add(new TrendRow(t.Server, $"{t.Days[^1].TokensPerSecond:0} tokens/s", text, $"{low:0} to {high:0} tokens/s since {first:d MMM}", line));
        }
        OnPropertyChanged(nameof(HasTrends));
    }

    /// <summary>One app's requests, from the Work page.</summary>
    public void ShowApp(string app)
    {
        ProblemsOnly = false; Search = ""; ModelChoice = AnyModel;
        if (!AppChoices.Contains(app)) AppChoices.Add(app);
        AppChoice = app;
    }

    [RelayCommand]
    private void ClearRequests()
    {
        _monitor.Clear();
        _changed = true;
        Refresh(true);
        host.Activity.Record("Monitor: the list of requests was cleared");
    }
}
