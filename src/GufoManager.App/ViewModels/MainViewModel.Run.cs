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
    public string Name => Model.Display;
    public string KindText => Model.Kind.DisplayName();
    public string Detail => string.Join("  ·  ", new[] { KindText, Model.Bytes > 0 ? Format.Size(Model.Bytes) : "", Model.IsOwn ? "your model" : "" }.Where(x => x.Length > 0));
    /// <summary>"Fits", "Stop Voice first to fit", or empty when the memory isn't known.</summary>
    [ObservableProperty] private string _fitText = "";
    [ObservableProperty] private bool _fits = true;
    public string Key => Model.Key + "|" + string.Join(",", Setups.Select(p => p.Id));
    public string RunName => $"Run {Name}";
    public override string ToString() => Name;
}

public sealed partial class MainViewModel
{
    /// <summary>Redesign: what runs now (Gufo Manager's servers and ones started elsewhere), as their own cards.</summary>
    public ObservableCollection<object> RunningCards { get; } = new();
    public bool HasRunning => RunningCards.Count > 0;
    private readonly List<ReadyRow> _ready = new();
    /// <summary>Redesign: installed models not running, filtered by <see cref="ReadySearch"/> and <see cref="ReadyKind"/>.</summary>
    public ObservableCollection<ReadyRow> ReadyRows { get; } = new();
    [ObservableProperty] private string _readySearch = "";
    [ObservableProperty] private string _readyKind = AllKinds;
    public const string AllKinds = "All types";
    public ObservableCollection<string> ReadyKinds { get; } = new() { AllKinds };
    public string ReadyEmptyText => _ready.Count == 0
        ? (RunningCards.Count > 0 ? "Every installed model is running." : "No models installed yet. Get one on the Models page.")
        : "No installed model matches.";
    public bool ReadyEmpty => ReadyRows.Count == 0;
    partial void OnReadySearchChanged(string value) => FilterReady();
    partial void OnReadyKindChanged(string value) => FilterReady();

    /// <summary>The installed models Gufo Manager can run: Gufo's (with a kind it serves) and the user's own GGUF files.</summary>
    public IReadOnlyList<RunnableModel> Runnable()
    {
        var list = new List<RunnableModel>();
        foreach (var r in Models.Rows.Where(r => r.Installed))
            if (r.Model.ServerKind is { } k)
                list.Add(new RunnableModel(r.Id, r.Name, k, r.Id, r.OnDiskBytes is > 0 ? r.OnDiskBytes.Value : r.Model.DefaultBytes));
        foreach (var m in _host.Settings.OwnModels)
            list.Add(new RunnableModel(m.Id, m.Name, ServerKind.Llm, m.Path, SafeLength(m.Path), m.Id, m.Engine));
        return list;
        static long SafeLength(string f) { try { return File.Exists(f) ? new FileInfo(f).Length : 0; } catch (IOException) { return 0; } }
    }

    /// <summary>Gives each installed model its default setup (saved, written to Activity when any are added).</summary>
    private void EnsureSetups()
    {
        if (Models.Rows.Count == 0) return;   // the model list isn't read yet
        var added = Setups.Ensure(_host.Settings, Runnable(), OtherServers.Ports, ServerManager.PortInUse);
        if (added.Count == 0) return;
        _host.Save();
        OtherServers.Rebuild();
        _host.Activity.Record($"Ready to run: {string.Join(", ", added.Select(p => $"{p.Name} (port {p.Port})"))}");
    }

    /// <summary>Keeps the Running and Ready to run lists in step with what runs (called on each poll).</summary>
    private void UpdateRunLists()
    {
        var want = new List<object>();
        if (TextServer.State != ServerState.Stopped) want.Add(TextServer);
        want.AddRange(OtherServers.Rows.Where(r => r.IsRunning));
        Sync(RunningCards, want);
        OnPropertyChanged(nameof(HasRunning));

        var running = new HashSet<ServerProfile>(want.OfType<OtherServerRow>().Select(r => r.Profile).OfType<ServerProfile>());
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
        if (!rows.Select(r => r.Key).SequenceEqual(_ready.Select(r => r.Key)) || rows.Where((r, i) => !ReferenceEquals(r, _ready[i])).Any())
        {
            _ready.Clear();
            _ready.AddRange(rows.OrderBy(r => r.Model.Kind).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase));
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
        foreach (var r in _ready) UpdateFit(r);
    }

    private void FilterReady()
    {
        var q = ReadySearch.Trim();
        var shown = _ready.Where(r => (ReadyKind == AllKinds || r.KindText == ReadyKind) &&
            (q.Length == 0 || r.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || r.Model.Key.Contains(q, StringComparison.OrdinalIgnoreCase)
             || r.Setups.Any(p => p.Nickname.Contains(q, StringComparison.OrdinalIgnoreCase)))).ToList();
        Sync(ReadyRows, shown);
        OnPropertyChanged(nameof(ReadyEmpty));
        OnPropertyChanged(nameof(ReadyEmptyText));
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
            stop.Add(_host.Settings.FindServer(n.Id)?.Name ?? n.Name);
        }
        row.FitText = free >= est.Bytes && stop.Count > 0 ? $"Stop {string.Join(" and ", stop)} first to fit" : $"Needs about {MemoryPlan.Gb(est.Bytes)}; {MemoryPlan.Gb(m.Free)} is free";
    }

    /// <summary>
    /// The first-run step after finding Gufo and checking the PC (redesign: the starter profiles are gone): the Models
    /// page, where any model can be got; it then shows on the Server page under Ready to run. Nothing downloads by itself.
    /// </summary>
    public void PickFirstUse()
    {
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
        _host.Activity.Record($"Run: {p.Name} ({p.Nickname}, port {p.Port})");
        p.RunContext = 0;   // run by hand: its own settings
        if (p == TextServer.Profile) { if (TextServer.State == ServerState.Stopped) await TextServer.ToggleAsync(); }
        else OtherServers.StartSaved(p);
        await PollAsync();
    }

    /// <summary>Redesign: Stop on a "Running" card (asks first only when stopping cuts something off, as before).</summary>
    [RelayCommand]
    private async Task StopCard(object? card)
    {
        switch (card)
        {
            case ServerViewModel vm when vm.State != ServerState.Stopped: await vm.ToggleAsync(); break;
            case OtherServerRow r: await OtherServers.StopCommand.ExecuteAsync(r); break;
        }
        await PollAsync();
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
            default: OpenSettingsFor(item); break;
        }
    }
}
