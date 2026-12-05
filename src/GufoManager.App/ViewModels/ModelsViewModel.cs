using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Models;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

public sealed partial class ModelRowViewModel : ObservableObject
{
    public CatalogModel Model { get; }
    public ModelRowViewModel(CatalogModel m, string status)
    {
        Model = m;
        _status = status;
    }

    public string Id => Model.Id;
    public string Name => GufoManager.Core.Util.Display.ModelName(Model.Id, Model.Description);
    public string Variant => GufoManager.Core.Util.Display.ModelVariant(Model.Description);
    public string Kind => Model.Kind;
    public string Size => Format.Size(Model.DefaultBytes);
    public string Description => Model.Description;
    public bool Installed => Model.IsInstalled;
    public bool CanTick => Installed || Model.CanDownload;
    public string Group => Installed ? "Installed" : Model.NeedsExtension ? "Need an extra extension (not downloadable here)" : "Available to download";
    public int GroupOrder => Installed ? 0 : Model.NeedsExtension ? 2 : 1;

    [ObservableProperty] private string _status;
    [ObservableProperty] private bool _isChecked;

    // Rows that can't be downloaded (they need an extension) never stay ticked.
    partial void OnIsCheckedChanged(bool value)
    {
        if (value && !CanTick) IsChecked = false;
    }
}

public sealed partial class ModelsViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly DownloadMonitor _monitor = new();
    private readonly Dictionary<string, long> _sizes = new();
    private bool _wasDownloading;

    public JobQueue Jobs { get; }
    public ObservableCollection<ModelRowViewModel> Rows { get; } = new();

    /// <summary>Raised after the installed models may have changed.</summary>
    public event Action? ModelsChanged;
    /// <summary>Raised after Gufo's catalog has been read again.</summary>
    public event Action? CatalogChanged;

    [ObservableProperty] private bool _showRegistry;
    [ObservableProperty] private string _selectionText = "Tick models to download, remove or verify them.";
    [ObservableProperty] private string _progressText = "";
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private bool _progressVisible;
    [ObservableProperty] private bool _loading;
    /// <summary>The task output panel: shown when a task starts, kept until hidden so results can be read.</summary>
    [ObservableProperty] private bool _outputVisible;

    public string ModelsDir => _host.Settings.ModelsDir;

    public ModelsViewModel(AppHost host)
    {
        _host = host;
        Jobs = new JobQueue(host.Cli);
        Jobs.JobFinished += async (job, _) => { await RefreshAsync(); ModelsChanged?.Invoke(); };
        Jobs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(JobQueue.StatusText) && !_wasDownloading) ProgressText = Jobs.StatusText;
            if (e.PropertyName == nameof(JobQueue.Current) && Jobs.IsBusy) OutputVisible = true;
        };
    }

    partial void OnShowRegistryChanged(bool value) => _ = RefreshAsync();

    [RelayCommand]
    public async Task RefreshAsync()
    {
        Loading = true;
        try
        {
            var ticked = Rows.Where(r => r.IsChecked).Select(r => r.Id).ToHashSet();
            var cat = await _host.Cli.GetCatalogAsync(ShowRegistry);
            if (cat is not null) { _host.Servers.Catalog = cat; CatalogChanged?.Invoke(); }
            Rows.Clear();
            OnPropertyChanged(nameof(ModelsDir));
            if (cat is null) { SelectionText = _host.Cli.Exists ? "Couldn't run gufo to list models." : $"gufo.exe isn't at {_host.Settings.GufoExe}. Install Gufo on the Updates tab."; return; }
            foreach (var m in cat.Models.OrderBy(m => m.IsInstalled ? 0 : m.NeedsExtension ? 2 : 1).ThenBy(m => m.Kind).ThenBy(m => m.Id))
            {
                _sizes[m.Id] = m.DefaultBytes;
                var status = m.Status;
                if (Jobs.Current?.ModelId == m.Id) status = "working on it...";
                else if (Jobs.Pending.Any(j => j.ModelId == m.Id)) status = "queued";
                var row = new ModelRowViewModel(m, status);
                if (ticked.Contains(m.Id) && row.CanTick) row.IsChecked = true;
                row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ModelRowViewModel.IsChecked)) UpdateSelectionText(); };
                Rows.Add(row);
            }
            UpdateSelectionText();
        }
        finally { Loading = false; }
    }

    [RelayCommand] private void HideOutput() => OutputVisible = false;

    private bool CanDownload() => Rows.Any(r => r.IsChecked && !r.Installed && r.Model.CanDownload);
    private bool AnyInstalledTicked() => Rows.Any(r => r.IsChecked && r.Installed);

    private void UpdateSelectionText()
    {
        DownloadCheckedCommand.NotifyCanExecuteChanged();
        RemoveCheckedCommand.NotifyCanExecuteChanged();
        VerifyCheckedCommand.NotifyCanExecuteChanged();
        var ticked = Rows.Where(r => r.IsChecked).ToList();
        if (ticked.Count == 0) { SelectionText = "Tick models to download, remove or verify them."; return; }
        var missing = ticked.Where(r => !r.Installed).ToList();
        SelectionText = $"{ticked.Count} ticked" + (missing.Count > 0 ? $"; downloading them fetches about {Format.Size(missing.Sum(r => (double)r.Model.DefaultBytes))}" : "");
    }

    private void SetRowStatus(string id, string status)
    {
        var r = Rows.FirstOrDefault(x => x.Id == id);
        if (r is not null) r.Status = status;
    }

    [RelayCommand(CanExecute = nameof(CanDownload))]
    private void DownloadChecked()
    {
        var rows = Rows.Where(r => r.IsChecked && !r.Installed && r.Model.CanDownload).ToList();
        if (rows.Count == 0) { Shell.Info("Tick one or more models that are not installed yet."); return; }
        var total = rows.Sum(r => (double)r.Model.DefaultBytes);
        var list = string.Join("\n", rows.Select(r => $"   {r.Id}  ({r.Size})"));
        if (!Shell.Confirm($"Download these models (about {Format.Size(total)} in all)?\n\n{list}\n\nThey download one at a time; you can keep using Gufo Manager.")) return;
        foreach (var r in rows)
        {
            Jobs.Enqueue(new GufoJob($"Downloading {r.Id}", new[] { "model", "install", r.Id }, r.Id));
            r.Status = Jobs.Current?.ModelId == r.Id ? "working on it..." : "queued";
            r.IsChecked = false;
        }
    }

    [RelayCommand(CanExecute = nameof(AnyInstalledTicked))]
    private async Task RemoveCheckedAsync()
    {
        var rows = Rows.Where(r => r.IsChecked && r.Installed).ToList();
        if (rows.Count == 0) { Shell.Info("Tick one or more installed models to remove."); return; }
        var list = string.Join("\n", rows.Select(r => $"   {r.Id}"));
        if (!Shell.Confirm($"Delete the files of these models from {ModelsDir}?\n\n{list}\n\nThis can't be undone; you'd have to download them again.")) return;
        var procs = await Task.Run(GufoProcesses.List);
        var serving = _host.Settings.Servers.Where(p => rows.Any(r => r.Id == p.Model) && Core.Servers.ServerManager.FindProcess(p, procs) is not null).ToList();
        if (serving.Count > 0)
        {
            if (!Shell.Confirm($"{string.Join(", ", serving.Select(s => s.Name))} is using one of these models. Stop it first?")) return;
            foreach (var p in serving) await _host.Servers.StopAsync(p);
        }
        foreach (var r in rows)
        {
            Jobs.Enqueue(new GufoJob($"Removing {r.Id}", new[] { "model", "remove", r.Id }, r.Id));
            r.IsChecked = false;
        }
    }

    [RelayCommand(CanExecute = nameof(AnyInstalledTicked))]
    private void VerifyChecked()
    {
        var rows = Rows.Where(r => r.IsChecked && r.Installed).ToList();
        if (rows.Count == 0) { Shell.Info("Tick one or more installed models to verify."); return; }
        foreach (var r in rows)
        {
            Jobs.Enqueue(new GufoJob($"Verifying {r.Id}", new[] { "model", "verify", r.Id }, r.Id));
            r.IsChecked = false;
        }
    }

    [RelayCommand]
    private async Task UpdateAllAsync()
    {
        var procs = await Task.Run(GufoProcesses.List);
        if (procs.Any(p => Core.Servers.ServerArgs.ParseServe(p.CommandLine) is not null))
        {
            if (!Shell.Confirm("Updating can replace files a running server is using. Stop all Gufo servers first?")) return;
            foreach (var p in _host.Settings.Servers) await _host.Servers.StopAsync(p);
        }
        Jobs.Enqueue(new GufoJob("Updating models to the files their extensions pin", new[] { "model", "update" }));
    }

    [RelayCommand] private void Diagnose() => Jobs.Enqueue(new GufoJob("Running diagnostics", new[] { "diagnose" }));
    [RelayCommand] private void OpenFolder() => Shell.OpenFolder(ModelsDir);
    [RelayCommand] private void OpenDownloads() => Shell.OpenFolder(Path.Combine(ModelsDir, "downloads"));

    [RelayCommand]
    private void OpenModelFolder(ModelRowViewModel? row)
    {
        if (row is { Installed: true }) Shell.OpenFolder(Path.Combine(ModelsDir, row.Id));
    }

    /// <summary>Polls download progress (call from the UI timer with a fresh process list).</summary>
    public async Task PollDownloadsAsync(IReadOnlyList<GufoProcess> processes)
    {
        var st = _monitor.Poll(ModelsDir, processes, _sizes);
        if (st is null)
        {
            if (_wasDownloading)
            {
                _wasDownloading = false;
                ProgressVisible = false;
                ProgressText = Jobs.IsBusy ? Jobs.StatusText : "Download finished.";
                if (!Jobs.IsBusy) _host.RaiseNotify("Download finished", "A Gufo model download has finished.");
                await RefreshAsync();
                ModelsChanged?.Invoke();
            }
            return;
        }
        _wasDownloading = true;
        bool mine = Jobs.Current?.Args is [ "model", "install" or "update", .. ];
        var who = mine ? "" : "  (started elsewhere)";
        if (!st.Started)
        {
            ProgressVisible = false;
            ProgressText = $"Downloading {st.What}{(st.TotalBytes > 0 ? $" ({Format.Size(st.TotalBytes)})" : "")}: starting...{who}";
            SetRowStatus(st.What, "downloading...");
            return;
        }
        ProgressVisible = true;
        ProgressValue = st.Fraction * 100;
        if (st.Complete)
        {
            ProgressText = $"Downloaded {st.What} ({Format.Size(st.TotalBytes)}); gufo is checking the files...{who}";
            SetRowStatus(st.What, "checking files...");
            return;
        }
        var pct = (int)Math.Floor(st.Fraction * 100);
        var text = $"Downloading {st.What}: {st.DoneBytes / 1e9:N1} of {Format.Size(st.TotalBytes)} ({pct}%)";
        string? left = st.Remaining is { } r ? Format.Duration(r) + " left" : null;
        if (st.BytesPerSecond > 0) text += $", {Format.Speed(st.BytesPerSecond)}";
        if (left is not null) text += $", {left}";
        ProgressText = text + who;
        SetRowStatus(st.What, $"downloading {pct}%" + (left is not null ? $" ({left})" : ""));
    }
}
