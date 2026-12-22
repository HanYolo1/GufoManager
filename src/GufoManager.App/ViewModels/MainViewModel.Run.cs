using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>Redesign: an installed model on the Server page's "Ready to run" list, with the setups it can run as.</summary>
public sealed partial class ReadyRow : ObservableObject
{
    public ReadyRow(RunnableModel model, IReadOnlyList<ServerProfile> setups)
    {
        Model = model;
        Setups = setups;
        _selectedSetup = setups[0];
    }

    public RunnableModel Model { get; }
    /// <summary>Its setups that aren't running, the default first.</summary>
    public IReadOnlyList<ServerProfile> Setups { get; }
    public bool HasSetupChoice => Setups.Count > 1;
    [ObservableProperty] private ServerProfile _selectedSetup;
    /// <summary>UX round 2: the picked setup's own name when the user gave it one (the model then leads line 2), else the model's.</summary>
    public string Name => SelectedSetup.NicknameChosen && SelectedSetup.Nickname.Length > 0 ? SelectedSetup.Nickname : Model.Display;
    public string KindText => Model.Kind.DisplayName();
    /// <summary>Line 1's type: "Text (LLM)", "Embeddings"...; "your model" for one of the user's own.</summary>
    public string TypeText => KindText + (Model.IsOwn ? ", your model" : "");
    /// <summary>Line 2: size, then the fit note and the load time (both for the picked setup).</summary>
    public string Detail => string.Join("  ·  ", new[] { Name != Model.Display ? Model.Display : "", Model.Bytes > 0 ? Format.Size(Model.Bytes) : "", Measured, FitText, LoadText }.Where(x => x.Length > 0));
    /// <summary>Ideas: its latest speed on this PC ("52 tok/s"), or "". Review: the score is in the tooltip, to keep line 2 short.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Detail), nameof(DetailTip))] private string _measured = "";
    /// <summary>"Quality check: scored 41/50", for the tooltip; "" when it was never checked.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(DetailTip))] private string _scoreText = "";
    /// <summary>"Fits", "Stop Voice first to fit", or empty when the memory isn't known.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Detail), nameof(DetailTip))] private string _fitText = "";
    [ObservableProperty] private bool _fits = true;
    /// <summary>Ideas: the picked setup's load time, measured or estimated from the others ("roughly"); "" when unknown.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Detail), nameof(DetailTip))] private string _loadText = "";
    partial void OnSelectedSetupChanged(ServerProfile value) { OnPropertyChanged(nameof(Detail)); OnPropertyChanged(nameof(DetailTip)); OnPropertyChanged(nameof(Name)); OnPropertyChanged(nameof(RunName)); }
    /// <summary>It stopped by itself: why, in plain words (replaces line 2, in the problem colour).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasNote))] private string _note = "";
    public bool HasNote => Note.Length > 0;
    /// <summary>The server that stopped by itself, for "What this means" and "Check the model's files".</summary>
    [ObservableProperty] private ServerViewModel? _crash;
    /// <summary>When any of its setups last ran (for the recently used order).</summary>
    public DateTime? LastUsed => Setups.Max(p => p.LastUsed);
    public string Key => Model.Key + "|" + string.Join(",", Setups.Select(p => p.Id));
    public string RunName => $"Run {Name}";
    /// <summary>Ideas: line 2's tooltip: the line, then when it was last used ("Last used 3 days ago").</summary>
    public string DetailTip => Detail + (ScoreText.Length > 0 ? Environment.NewLine + ScoreText : "") + Environment.NewLine + (SelectedSetup.LastUsed is not { } t ? "Not used here yet"
        : DateTime.Now - t < TimeSpan.FromHours(1) ? "Last used within the hour" : $"Last used {Format.Span(DateTime.Now - t)} ago");
    public override string ToString() => Name;
}

/// <summary>Ideas: a first-run tile: something to do, and the kind of model it needs (null: every model).</summary>
public sealed record FirstTile(string Title, string Detail, string Glyph, ServerKind? Kind)
{
    public string Name => $"{Title}: {Detail}";
}

public sealed partial class MainViewModel
{
    /// <summary>Ideas: the tiles on the Server page before any model is installed. Each opens Get models for that kind; nothing downloads.</summary>
    public IReadOnlyList<FirstTile> FirstTiles { get; } = new FirstTile[]
    {
        new("Chat", "Ask questions, write and code", "\uE8BD", ServerKind.Llm),
        new("Voice to text", "Dictate, or transcribe recordings", "\uE720", ServerKind.Asr),
        new("Read aloud", "Turn text into speech", "\uE767", ServerKind.Tts),
        new("Pictures", "Make images from a description", "\uEB9F", ServerKind.Image),
        new("Search documents", "Embeddings for your own files", "\uE721", ServerKind.Embedding),
        new("See every model", "Browse them all", "\uE71D", null),
    };

    [RelayCommand]
    private void StartWith(FirstTile? tile)
    {
        SelectedTab = Pages.Models;
        Models.View = ModelsView.Catalog;
        if (tile?.Kind is { } k) Models.ShowKind(k);
    }

    /// <summary>Redesign: what runs now (Gufo Manager's servers and ones started elsewhere), two lines each.</summary>
    public ObservableCollection<RunningItem> RunningCards { get; } = new();
    public bool HasRunning => RunningCards.Count > 0;
    private readonly List<ReadyRow> _ready = new();
    /// <summary>Redesign: installed models not running, filtered by <see cref="ReadySearch"/> and <see cref="ReadyKind"/>.</summary>
    public ObservableCollection<ReadyRow> ReadyRows { get; } = new();
    [ObservableProperty] private string _readySearch = "";
    [ObservableProperty] private string _readyKind = AllKinds;
    public const string AllKinds = "All types";
    public ObservableCollection<string> ReadyKinds { get; } = new() { AllKinds };
    public string ReadyEmptyText => _ready.Count == 0
        ? (RunningCards.Count > 0 ? "Every installed model is running." : "No models installed yet.")
        : "No installed model matches.";
    public bool ReadyEmpty => ReadyRows.Count == 0;
    /// <summary>No models at all: the empty state offers Get a model.</summary>
    public bool NoModels => _ready.Count == 0 && RunningCards.Count == 0;
    partial void OnReadySearchChanged(string value) => FilterReady();
    partial void OnReadyKindChanged(string value) => FilterReady();

    /// <summary>How many rows show before "Show all": the recently used ones first.</summary>
    public const int ReadyShown = 6;
    [ObservableProperty] private bool _readyShowAll;
    partial void OnReadyShowAllChanged(bool value) => FilterReady();
    /// <summary>"Show all 14" when rows are hidden; "" otherwise.</summary>
    [ObservableProperty] private string _readyMoreText = "";
    public bool HasReadyMore => ReadyMoreText.Length > 0;
    [RelayCommand] private void ShowAllReady() => ReadyShowAll = true;
    [RelayCommand] private void GetModels() { SelectedTab = Pages.Models; Models.View = ModelsView.Catalog; }

    /// <summary>
    /// The installed models Gufo Manager can run: Gufo's (with a kind it serves and the extension it needs) and the
    /// user's own GGUF files that are still there.
    /// </summary>
    public IReadOnlyList<RunnableModel> Runnable()
    {
        var list = new List<RunnableModel>();
        foreach (var r in Models.Rows.Where(r => r.Installed && !r.Model.NeedsExtension))
            if (r.Model.ServerKind is { } k)
                list.Add(new RunnableModel(r.Id, r.Name, k, r.Id, r.OnDiskBytes is > 0 ? r.OnDiskBytes.Value : r.Model.DefaultBytes));
        foreach (var m in _host.Settings.OwnModels)
            if (SafeLength(m.Path) is > 0 and var bytes) list.Add(new RunnableModel(m.Id, m.Name, ServerKind.Llm, m.Path, bytes, m.Id, m.Engine));
        return list;
        static long SafeLength(string f) { try { return File.Exists(f) ? new FileInfo(f).Length : 0; } catch (IOException) { return 0; } }
    }

    /// <summary>Gives each installed model its default setup (saved, written to Activity when any are added).</summary>
    private void EnsureSetups()
    {
        if (Models.Rows.Count == 0) return;   // the model list isn't read yet
        var added = Setups.Ensure(_host.Settings, Runnable(), OtherServers.Ports, ServerManager.PortInUse);
        // The old model nicknames become their default setups' names (one name per setup).
        var moved = Core.Settings.ModelNicknames.Migrate(_host.Settings, Runnable(), out var dropped);
        if (moved.Count > 0) _host.Activity.Record($"Model nicknames are now setup names: {string.Join(", ", moved)}");
        if (dropped.Count > 0) _host.Activity.Record($"Old model nicknames not kept (taken by another name, or not allowed in a name apps send): {string.Join(", ", dropped)}. Give the setup a name with Name... on its page.");
        if (moved.Count + dropped.Count > 0) _host.SaveRecorded();
        if (added.Count == 0) return;
        _host.SaveRecorded();
        OtherServers.Rebuild();
        _host.Activity.Record(added.Count <= 4 ? $"Ready to run: {string.Join(", ", added.Select(p => p.DisplayName))}" : $"{added.Count} models ready to run");
    }

    /// <summary>Keeps the Running and Ready to run lists in step with what runs (called on each poll).</summary>
    private void UpdateRunLists()
    {
        var want = RunningRowsNow();
        Sync(RunningCards, want);
        OnPropertyChanged(nameof(HasRunning));

        var running = new HashSet<ServerProfile>(OtherServers.Rows.Where(r => r.IsRunning).Select(r => r.Profile).OfType<ServerProfile>());
        if (TextServer.State != ServerState.Stopped) running.Add(TextServer.Profile);
        var rows = new List<ReadyRow>();
        foreach (var m in Runnable())
        {
            var stopped = Setups.For(_host.Settings, m).Where(p => !running.Contains(p)).ToList();
            if (stopped.Count == 0) continue;
            var old = _ready.FirstOrDefault(r => r.Model.Key == m.Key);
            var row = new ReadyRow(m, stopped);
            rows.Add(old is not null && old.Key == row.Key ? old : row);
        }
        // Recently used first, then by type and name
        var sorted = rows.OrderByDescending(r => r.LastUsed ?? DateTime.MinValue).ThenBy(r => r.Model.Kind).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (!sorted.SequenceEqual(_ready))
        {
            _ready.Clear();
            _ready.AddRange(sorted);
            var kinds = _ready.Select(r => r.KindText).Distinct().ToList();
            if (!kinds.SequenceEqual(ReadyKinds.Skip(1)))
            {
                var keep = ReadyKind;
                while (ReadyKinds.Count > 1) ReadyKinds.RemoveAt(1);
                foreach (var k in kinds) ReadyKinds.Add(k);
                ReadyKind = ReadyKinds.Contains(keep) ? keep : AllKinds;
            }
            FilterReady();
        }
        var runs = BenchmarkRunsCached();
        var rate = LoadRate();
        foreach (var r in _ready)
        {
            UpdateFit(r);
            r.Measured = Benchmarks.RowSpeed(runs, r.Model.Model);
            r.ScoreText = Benchmarks.RowScore(runs, r.Model.Model) is { Length: > 0 } sc ? "Latest quality check: " + sc : "";
            var (secs, est) = LoadTimes.One(Models.FileBytes(r.SelectedSetup.Model) ?? 0, r.SelectedSetup.LoadSeconds, rate);
            r.LoadText = LoadTimes.Text(secs, est);
            // The text server's place stopped by itself: why, the guide and the file check move here from the old card
            bool crashed = r.Setups.Contains(TextServer.Profile) && TextServer.State == ServerState.Stopped && TextServer.StateTone == StatusTone.Bad;
            r.Crash = crashed ? TextServer : null;
            r.Note = crashed ? TextServer.StatusDetail : "";
        }
    }

    /// <summary>Ideas: seconds per GB of the setups that loaded here, for the estimates (null before any load).</summary>
    private double? LoadRate() => LoadTimes.SecondsPerGb(_host.Settings.Servers.Where(p => p.LoadSeconds > 0).Select(p => (Models.FileBytes(p.Model) ?? 0, p.LoadSeconds)));

    /// <summary>The speed and quality history, read from disk at most once a minute (the lists update on each poll).</summary>
    private List<BenchmarkRun> BenchmarkRunsCached()
    {
        if (_runs is null || DateTime.UtcNow - _runsAt > TimeSpan.FromMinutes(1)) { _runs = TextServer.AllBenchmarkRuns(); _runsAt = DateTime.UtcNow; }
        return _runs;
    }
    private List<BenchmarkRun>? _runs;
    private DateTime _runsAt;

    private void FilterReady()
    {
        var q = ReadySearch.Trim();
        var shown = _ready.Where(r => (ReadyKind == AllKinds || r.KindText == ReadyKind) &&
            (q.Length == 0 || r.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || r.Model.Key.Contains(q, StringComparison.OrdinalIgnoreCase)
             || r.Setups.Any(p => p.Nickname.Contains(q, StringComparison.OrdinalIgnoreCase)))).ToList();
        // Searching or filtering shows every match; otherwise the first few, the rest behind "Show all N"
        bool all = ReadyShowAll || q.Length > 0 || ReadyKind != AllKinds || shown.Count <= ReadyShown + 1;
        ReadyMoreText = all ? "" : $"Show all {shown.Count}";
        OnPropertyChanged(nameof(HasReadyMore));
        Sync(ReadyRows, all ? shown : shown.Take(ReadyShown).ToList());
        OnPropertyChanged(nameof(ReadyEmpty));
        OnPropertyChanged(nameof(ReadyEmptyText));
        OnPropertyChanged(nameof(NoModels));
    }

    /// <summary>Makes a collection hold these items in this order, moving as little as it can (no flicker, focus kept).</summary>
    private static void Sync<T>(ObservableCollection<T> items, IReadOnlyList<T> want)
    {
        for (int i = items.Count - 1; i >= 0; i--) if (!want.Contains(items[i])) items.RemoveAt(i);
        for (int i = 0; i < want.Count; i++)
        {
            int at = items.IndexOf(want[i]);
            if (at == i) continue;
            if (at >= 0) items.Move(at, i); else items.Insert(i, want[i]);
        }
    }

    /// <summary>"Fits" when the setup's expected memory is free; else which running servers to stop first.</summary>
    private void UpdateFit(ReadyRow row)
    {
        var p = row.SelectedSetup;
        var s = _host.Settings;
        if (_memory is not { Total: > 0 } m || MemoryPlan.Estimate(p.Model, s.MeasuredGpuBytes, Models.FileBytes(p.Model), Models.Streams(p.Model)) is not { } est)
        {
            row.FitText = ""; row.Fits = true; return;
        }
        if (est.Bytes <= m.Free) { row.FitText = "Fits"; row.Fits = true; return; }
        row.Fits = false;
        if (est.Bytes > m.Total) { row.FitText = $"Needs about {MemoryPlan.Gb(est.Bytes)}, more than this GPU has"; return; }
        long free = m.Free;
        var stop = new List<string>();
        foreach (var n in ServersNow(details: false).Where(x => x.Running && x.GpuBytes > 0).OrderByDescending(x => x.GpuBytes))
        {
            if (free >= est.Bytes) break;
            free += n.GpuBytes;
            stop.Add(_host.Settings.FindServer(n.Id)?.DisplayName ?? n.Name);
        }
        row.FitText = free >= est.Bytes && stop.Count > 0 ? $"Stop {string.Join(" and ", stop)} first to fit" : $"Needs about {MemoryPlan.Gb(est.Bytes)}; {MemoryPlan.Gb(m.Free)} is free";
    }

    /// <summary>
    /// The first-run step after finding Gufo and checking the PC (redesign: the starter profiles are gone): the Models
    /// page, where any model can be got; it then shows on the Server page under Ready to run. Nothing downloads by itself.
    /// </summary>
    public void PickFirstUse()
    {
        // Review: a page opened meanwhile (from the tray or a notification) stays; only the start page moves on
        if (SelectedTab != Pages.Server) return;
        // Ideas: with nothing installed, the Server page's tiles ask what to do first (each opens Get models for it)
        if (NoModels && Models.Rows.Count > 0) { SelectedTab = Pages.Server; return; }
        SelectedTab = Pages.Models;
        Models.View = ModelsView.Catalog;
        Shell.Info("Gufo Manager runs the models you install. Get one on this page (its size shows first). It then shows on the Server page " +
                   "under Ready to run, and Profiles > New profile > Help me pick makes a set of them for chatting, coding, voice and more.", "Get started");
    }

    /// <summary>Redesign: Run on a "Ready to run" row starts its chosen setup (made automatically; nothing to set up by hand).</summary>
    [RelayCommand]
    private async Task RunReady(ReadyRow? row)
    {
        if (row?.SelectedSetup is not { } p) return;
        _host.Activity.Record($"Run: {p.DisplayName}");
        if (p == TextServer.Profile) { if (TextServer.State == ServerState.Stopped) await TextServer.ToggleAsync(); }
        else OtherServers.StartSaved(p);
        await PollAsync();
    }

    /// <summary>Redesign: Stop on a "Running" card (asks first only when stopping cuts something off, as before).</summary>
    [RelayCommand]
    private async Task StopCard(object? card)
    {
        if (card is RunningItem item) card = item.Card;
        switch (card)
        {
            case ServerViewModel vm when vm.State != ServerState.Stopped: await vm.ToggleAsync(); break;
            case OtherServerRow r: await OtherServers.StopCommand.ExecuteAsync(r); break;
        }
        await PollAsync();
    }

    /// <summary>
    /// A Running row's "..." menu. The menu item comes as the parameter: its Tag says what (a page of the setup, or
    /// Connect, Copy, Manage, Notice, Restart, Slow), its DataContext is the row.
    /// </summary>
    [RelayCommand]
    private void OpenRunning(object? arg)
    {
        if (arg is System.Windows.FrameworkElement { DataContext: ReadyRow ready, Tag: string readyPage })
        {
            var vm = ready.SelectedSetup == TextServer.Profile ? TextServer : ExtraServer(ready.SelectedSetup);
            if (readyPage == "Name") { _host.AskSetupName(vm.Profile, vm.FullModelName); return; }
            if (readyPage == "Copy") { CopySetupCommand.Execute(vm); return; }
            SelectedOutside = null;
            SelectedServer = vm;
            ServerPage = Enum.TryParse<ServerPage>(readyPage, out var rp) ? rp : ServerPage.Settings;
            return;
        }
        if (arg is not System.Windows.FrameworkElement { DataContext: RunningItem item, Tag: string page }) return;
        if (page == "Connect") { SelectedTab = Pages.Connect; return; }
        if (page == "Copy") { CopyUrl(item.Card); return; }
        if (page == "Manage" && item.Card is OtherServerRow o) { OtherServers.ManageCommand.Execute(o); return; }
        if (page == "Notice" && item.Card is ServerViewModel n) { n.ActOnModelNoticeCommand.Execute(null); return; }
        if (page == "Restart" && item.Card is ServerViewModel rs) { rs.RestartCommand.Execute(null); return; }
        if (page == "Slow") { WhySlowCommand.Execute(item.Card); return; }
        SelectServer(item.Card);
        ServerPage = Enum.TryParse<ServerPage>(page, out var sp) ? sp : ServerPage.Settings;
    }

    /// <summary>Redesign: › on a row opens that setup's own page (settings, log, benchmarks, test chat).</summary>
    [RelayCommand]
    private void OpenSetup(object? item)
    {
        switch (item)
        {
            case ReadyRow r:
                SelectedOutside = null;
                SelectedServer = r.SelectedSetup == TextServer.Profile ? TextServer : ExtraServer(r.SelectedSetup);
                ServerPage = ServerPage.Settings;
                break;
            case RunningItem ri: OpenSettingsFor(ri.Card); break;
            default: OpenSettingsFor(item); break;
        }
    }
}
