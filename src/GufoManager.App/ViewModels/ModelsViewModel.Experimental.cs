using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Models;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>Which view of the Models page shows.</summary>
public enum ModelsView { Installed, Catalog, Experimental }

/// <summary>
/// One row of the Experimental view (0.26.0): a model that isn't in Gufo's catalog, tested by Gufo Manager to
/// load with a Gufo version. Downloaded by Gufo Manager itself and checked against its SHA-256.
/// </summary>
public sealed partial class ExperimentalRowViewModel : ObservableObject
{
    public ExperimentalModel Model { get; }
    public ExperimentalRowViewModel(ExperimentalModel m) => Model = m;

    public string Name => Model.Name;
    /// <summary>For screen readers: WPF reads one underscore as an access key and drops it ("Q8_0" would be "Q80").</summary>
    public string SpokenName => Model.Name.Replace("_", "__", StringComparison.Ordinal);
    public string Description => Model.Description;
    public string Label => ExperimentalModels.Label;
    public string Source => $"From {Model.Repo} (Hugging Face) · {Model.Files.Count} file{(Model.Files.Count == 1 ? "" : "s")} · {Format.Size(Model.Bytes)}";
    public string Tested => $"Tested by Gufo Manager with Gufo {Model.TestedWith}, not by Gufo. {Model.Tested}";
    public string Notes => Model.Notes;
    public bool HasNotes => Notes.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDownloaded), nameof(CanDownload), nameof(StateText), nameof(CanAddServer))]
    private ExperimentalState _state;

    /// <summary>
    /// Gufo's own build of this model, when the catalog has it (0.29.0): then this one isn't offered any more (no
    /// Download, no Add a server); a copy on disk stays usable and can be removed.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSuperseded), nameof(SupersededText), nameof(CanDownload), nameof(CanAddServer))]
    private CatalogModel? _official;
    public bool IsSuperseded => Official is not null;
    public string SupersededText => Official is not { } o ? "" :
        $"Gufo's catalog now has its own build of this model: {o.Id} ({Format.Size(o.DefaultBytes)}{(o.IsInstalled ? ", installed" : "")}), " +
        "provided and quality-checked by Gufo. This experimental copy is no longer offered; servers set up with it still run, " +
        "and Remove... deletes its files.";

    /// <summary>A download or check in progress ("Downloading 42%", "Checking..."), or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanDownload), nameof(StateText), nameof(CanAddServer))]
    private string _task = "";

    /// <summary>The last result of a download or check, kept on the row.</summary>
    [ObservableProperty] private string _result = "";
    [ObservableProperty] private bool _resultIsProblem;

    /// <summary>"Used by Text model 2": the servers set up to run it.</summary>
    [ObservableProperty] private string _usedBy = "";

    public bool IsBusy => Task.Length > 0;
    public bool IsDownloaded => State == ExperimentalState.Downloaded;
    public bool CanDownload => !IsDownloaded && !IsBusy && !IsSuperseded;
    public bool CanAddServer => IsDownloaded && !IsBusy && !IsSuperseded;
    public string DownloadText => State == ExperimentalState.Partial ? "Resume download" : "Download";
    partial void OnStateChanged(ExperimentalState value) => OnPropertyChanged(nameof(DownloadText));
    public string StateText => IsBusy ? Task : State switch
    {
        ExperimentalState.Downloaded => "Downloaded",
        ExperimentalState.Partial => "Partly downloaded",
        _ => "",
    };

    internal CancellationTokenSource? Cancel;
}

public sealed partial class ModelsViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInstalled), nameof(ShowCatalog), nameof(ShowExperimental), nameof(ShowOwn))]
    private ModelsView _view = ModelsView.Installed;
    partial void OnViewChanged(ModelsView value)
    {
        _viewChosen = true;
        if (value == ModelsView.Experimental) { RefreshExperimental(); _ = RefreshOwnAsync(); }
    }

    /// <summary>The views' radio buttons: setting one to true shows it (an unticked one is ignored).</summary>
    public bool ShowInstalled { get => View == ModelsView.Installed; set { if (value) View = ModelsView.Installed; } }
    public bool ShowCatalog { get => View == ModelsView.Catalog; set { if (value) View = ModelsView.Catalog; } }
    public bool ShowExperimental { get => View == ModelsView.Experimental; set { if (value) View = ModelsView.Experimental; } }

    /// <summary>The Experimental view: models tested to load with Gufo that aren't in its catalog.</summary>
    public ObservableCollection<ExperimentalRowViewModel> ExperimentalRows { get; } = new();

    public string ExperimentalIntro =>
        "These models are not in Gufo's catalog and are not provided, supported or quality-checked by Gufo. " +
        "Gufo Manager tested each one to load with the Gufo version named on it; a newer Gufo may not load it. " +
        "Gufo Manager downloads the files itself from Hugging Face, checks them against their published SHA-256, " +
        "and keeps them in your GGUF folder (Settings), not in Gufo's models folder. Each one runs on a server of its " +
        "own, so your servers for Gufo's models stay as they are.";

    public string GgufDir => _host.Settings.GgufDir;

    public bool HasExperimentalRows => ExperimentalRows.Count > 0;
    public string ExperimentalEmptyText =>
        "No experimental models to offer: Gufo's catalog now has its own builds of the ones tested so far (see Get models).";

    /// <summary>"Show it" on a superseded row: Gufo's own build, in the Installed view or Get models.</summary>
    [RelayCommand]
    private void ShowOfficial(ExperimentalRowViewModel? row)
    {
        if (row?.Official is { } o) ActOn(new ModelNotice("", "", "", o.Id, IsUpdate: false));
    }

    /// <summary>Set by the main view model: adds a server for a downloaded experimental model and opens its settings.</summary>
    public Action<ExperimentalModel>? AddServerFor { get; set; }

    private static readonly Lazy<HttpClient> DownloadHttp = new(() =>
    {
        var h = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("GufoManager/" + (typeof(ModelsViewModel).Assembly.GetName().Version?.ToString(3) ?? "0"));
        return h;
    });

    /// <summary>
    /// Reads the list and which files are on disk; keeps rows that are busy. An entry Gufo's catalog has its own build
    /// of is listed only while its files are on disk.
    /// </summary>
    public void RefreshExperimental()
    {
        var cat = _host.Servers.Catalog;
        foreach (var m in ExperimentalModels.All)
        {
            var row = ExperimentalRows.FirstOrDefault(r => r.Model.Id == m.Id);
            var official = m.OfficialIn(cat);
            bool show = official is null || row?.IsBusy == true || ExperimentalModels.State(m, GgufDir) != ExperimentalState.NotDownloaded;
            if (!show) { if (row is not null) ExperimentalRows.Remove(row); continue; }
            if (row is null) ExperimentalRows.Add(row = new ExperimentalRowViewModel(m));
            row.Official = official;
        }
        OnPropertyChanged(nameof(HasExperimentalRows));
        var servers = _host.Settings.Servers.Select(p => (p.Name, p.Model)).ToList();
        foreach (var r in ExperimentalRows)
        {
            if (!r.IsBusy) r.State = ExperimentalModels.State(r.Model, GgufDir);
            var users = servers.Where(s => ExperimentalModels.ForModelPath(s.Model, GgufDir, new[] { r.Model }) is not null).Select(s => s.Name).ToList();
            r.UsedBy = users.Count == 0 ? "" : "Used by " + string.Join(", ", users);
        }
        OnPropertyChanged(nameof(GgufDir));
    }

    [RelayCommand]
    private async Task DownloadExperimentalAsync(ExperimentalRowViewModel? row)
    {
        if (row is not { CanDownload: true }) return;
        var m = row.Model;
        var dir = m.Dir(GgufDir);
        var have = m.Files.Sum(f => { var fi = new FileInfo(m.FilePath(GgufDir, f)); return fi.Exists && fi.Length == f.Bytes ? f.Bytes : 0L; });
        var need = m.Bytes - have;
        if (DiskSpace.FreeBytes(GgufDir) is { } free && free < need + DiskSpace.Margin)
        {
            Shell.Error($"There isn't room for {m.Name}: {DiskSpace.DriveOf(GgufDir)} has {Format.Size(free)} free and it needs about {Format.Size(need)} (plus 1 GB to spare).");
            return;
        }
        var files = string.Concat(m.Files.Select(f => $"\n   {f.Name} ({Format.Size(f.Bytes)})"));
        var fit = GpuRoom?.Invoke() is { } room ? MemoryPlan.FitLine(room.Total, room.Free, new[] { (m.Id, m.Bytes) }) : null;
        if (!Shell.ConfirmRisky($"Download the experimental model {m.Name} (about {Format.Size(need)})?\n\n" +
            "It is not in Gufo's catalog and is not provided, supported or quality-checked by Gufo. Gufo Manager tested it " +
            $"to load with Gufo {m.TestedWith}; a newer Gufo may not load it.\n\n" +
            $"From huggingface.co/{m.Repo} at revision {m.Revision[..7]}:{files}\n\nInto {dir}\n\n" +
            "Each file is checked against its published SHA-256 before it's used." + (fit is null ? "" : "\n\n" + fit),
            "Download an experimental model")) return;

        row.Cancel = new CancellationTokenSource();
        row.Result = ""; row.ResultIsProblem = false;
        row.Task = "Starting the download...";
        long lastDone = 0; var lastAt = DateTime.Now; double speed = 0;
        var progress = new Progress<ExperimentalModels.Progress>(p =>
        {
            var pct = p.Total > 0 ? (int)(p.Done * 100 / p.Total) : 0;
            if (p.Checking) { row.Task = $"Checking {p.File}... {pct}%"; return; }
            var now = DateTime.Now;
            if ((now - lastAt).TotalSeconds >= 2) { speed = (p.Done - lastDone) / (now - lastAt).TotalSeconds; lastDone = p.Done; lastAt = now; }
            var left = speed > 0 ? ", " + Format.Duration(TimeSpan.FromSeconds((p.Total - p.Done) / speed)) + " left" : "";
            row.Task = $"Downloading {pct}% ({p.Done / 1e9:N1} of {Format.Size(p.Total)}{left})";
            ProgressText = $"Downloading {m.Name}: {pct}%{left}";
        });
        try
        {
            await ExperimentalModels.DownloadAsync(m, GgufDir, DownloadHttp.Value, progress, row.Cancel.Token);
            row.Result = $"Downloaded and checked against the published SHA-256 ({Format.When(DateTime.Now)}).";
            _host.Activity.Record($"Downloaded the experimental model {m.Name}");
            _host.RaiseNotify("Download finished", $"{m.Name} (experimental) is downloaded and checked.", page: Pages.Models);
        }
        catch (OperationCanceledException)
        {
            row.Result = "Download stopped. What was downloaded is kept; Resume download carries on from there.";
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            row.Result = "The download failed: " + e.Message;
            row.ResultIsProblem = true;
            _host.Activity.Record($"Downloading the experimental model {m.Name} failed: {e.Message}");
        }
        finally
        {
            row.Cancel.Dispose(); row.Cancel = null;
            row.Task = "";
            ProgressText = "";
            RefreshExperimental();
        }
    }

    [RelayCommand]
    private void StopExperimental(ExperimentalRowViewModel? row) => row?.Cancel?.Cancel();

    [RelayCommand]
    private async Task CheckExperimentalAsync(ExperimentalRowViewModel? row)
    {
        if (row is not { IsDownloaded: true, IsBusy: false }) return;
        row.Cancel = new CancellationTokenSource();
        row.Task = "Checking...";
        var progress = new Progress<ExperimentalModels.Progress>(p => row.Task = $"Checking {p.File}... {(p.Total > 0 ? p.Done * 100 / p.Total : 0)}%");
        try
        {
            var problems = await ExperimentalModels.CheckAsync(row.Model, GgufDir, progress, row.Cancel.Token);
            row.ResultIsProblem = problems.Count > 0;
            row.Result = problems.Count == 0
                ? $"Every file matches its published SHA-256 (checked {Format.When(DateTime.Now)})."
                : "Damaged: " + string.Join("; ", problems) + ". Remove it and download it again.";
        }
        catch (OperationCanceledException) { row.Result = "Check stopped."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { row.Result = "Couldn't read the files: " + e.Message; row.ResultIsProblem = true; }
        finally { row.Cancel.Dispose(); row.Cancel = null; row.Task = ""; RefreshExperimental(); }
    }

    [RelayCommand]
    private void AddExperimentalServer(ExperimentalRowViewModel? row)
    {
        if (row is not { CanAddServer: true }) return;
        AddServerFor?.Invoke(row.Model);
        RefreshExperimental();
    }

    [RelayCommand]
    private async Task RemoveExperimentalAsync(ExperimentalRowViewModel? row)
    {
        if (row is null || row.IsBusy || row.State == ExperimentalState.NotDownloaded) return;
        var m = row.Model;
        var users = _host.Settings.Servers.Where(p => ExperimentalModels.ForModelPath(p.Model, GgufDir, new[] { m }) is not null).ToList();
        if (!Shell.ConfirmRisky($"Delete the files of {m.Name} ({Format.Size(m.Bytes)}) from {m.Dir(GgufDir)}?\n\nThis can't be undone; you'd have to download it again." +
            (users.Count > 0 ? $"\n\n{string.Join(", ", users.Select(u => u.Name))} is set up to run it and won't start until you pick another model." : ""),
            "Remove an experimental model")) return;
        var procs = await System.Threading.Tasks.Task.Run(GufoProcesses.List);
        var serving = users.Where(p => Core.Servers.ServerManager.FindProcess(p, procs) is not null).ToList();
        if (serving.Count > 0)
        {
            if (!Shell.Confirm($"{string.Join(", ", serving.Select(s => s.Name))} is running {m.Name}. Stop it first?")) return;
            foreach (var p in serving) await _host.Servers.StopAsync(p);
        }
        try
        {
            ExperimentalModels.Remove(m, GgufDir);
            row.Result = ""; row.ResultIsProblem = false;
            _host.Activity.Record($"Removed the experimental model {m.Name}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error($"Couldn't delete every file of {m.Name}: {e.Message}"); }
        RefreshExperimental();
    }

    [RelayCommand]
    private void OpenExperimentalFolder(ExperimentalRowViewModel? row)
    {
        if (row is null) return;
        var dir = row.Model.Dir(GgufDir);
        Shell.OpenFolder(Directory.Exists(dir) ? dir : GgufDir);
    }

    [RelayCommand]
    private void OpenExperimentalSource(ExperimentalRowViewModel? row) { if (row is not null) Shell.OpenUrl(row.Model.PageUrl); }
}
