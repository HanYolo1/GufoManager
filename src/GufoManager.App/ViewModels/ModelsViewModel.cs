using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Models;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>One optional part of a model (from the catalog), e.g. a separate MTP file.</summary>
public sealed partial class ModelPartViewModel : ObservableObject
{
    public ModelPartViewModel(ModelRowViewModel row, CatalogComponent c, bool installed)
    {
        Row = row; Component = c; Installed = installed;
    }

    public ModelRowViewModel Row { get; }
    public CatalogComponent Component { get; }
    public string Role => Component.Role;
    public string Label => ModelParts.Describe(Component.Role);
    public string Size => Format.Size(Component.Bytes);
    public bool Installed { get; }
    /// <summary>For an installed model: the part can be added on its own.</summary>
    public bool CanAdd => Row.Installed && !Installed;
    /// <summary>For a model not yet downloaded: a tick box, off by default.</summary>
    public bool CanChoose => !Row.Installed && Row.Model.CanDownload;
    public string ChooseText => $"Also download: {Label} ({Size}, optional)";
    public string StateText => Installed ? ": installed" : "";

    [ObservableProperty] private bool _isChosen;

    // Choosing a part of a model to download ticks the model too.
    partial void OnIsChosenChanged(bool value) { if (value && Row.CanTick) Row.IsChecked = true; }
}

public sealed partial class ModelRowViewModel : ObservableObject
{
    public CatalogModel Model { get; }
    public ModelRowViewModel(CatalogModel m, string status, Func<string, bool>? partInstalled = null, IReadOnlyList<string>? outdated = null)
    {
        Outdated = outdated ?? Array.Empty<string>();
        Model = m;
        _status = status;
        Parts = m.OptionalComponents.Select(c => new ModelPartViewModel(this, c, partInstalled?.Invoke(c.Role) == true)).ToList();
        // Recommended setup: an installed model should have every required and default part on disk.
        if (m.IsInstalled && partInstalled is not null)
            Missing = m.Components.Where(c => !c.Install.Equals("optional", StringComparison.OrdinalIgnoreCase) && !partInstalled(c.Role))
                                  .Select(c => $"{ModelParts.Describe(c.Role)} ({Format.Size(c.Bytes)})").ToList();
    }

    /// <summary>Installed parts whose pinned files changed (e.g. after a Gufo update).</summary>
    public IReadOnlyList<string> Outdated { get; }
    public bool HasUpdate => Installed && Outdated.Count > 0;
    public string UpdateText => HasUpdate ? "Gufo pins newer files: " + string.Join(", ", Outdated.Select(ModelParts.Describe)) : "";

    /// <summary>Required or default parts of an installed model that aren't on disk.</summary>
    public IReadOnlyList<string> Missing { get; } = Array.Empty<string>();
    public string MissingText => Missing.Count == 0 ? "" : "Missing: " + string.Join(", ", Missing);
    /// <summary>Something Download again would fix: damaged files or missing parts.</summary>
    public bool NeedsRepair => CheckFailed || Missing.Count > 0;
    public string RepairTip => string.Join("\n\n", new[] { CheckFailed ? CheckTip : "", MissingText }.Where(s => s.Length > 0));

    /// <summary>Optional parts Gufo installs only when asked.</summary>
    public IReadOnlyList<ModelPartViewModel> Parts { get; }
    public bool HasParts => Parts.Count > 0;

    public string Id => Model.Id;
    public string Name => GufoManager.Core.Util.Display.ModelName(Model.Id, Model.Description);
    public string Variant => GufoManager.Core.Util.Display.ModelVariant(Model.Description);
    public string Kind => Model.Kind;
    /// <summary>Installed: what the model's folder takes on disk now; otherwise the download size from Gufo's catalog.</summary>
    public string Size => Installed && OnDiskBytes > 0 ? Format.Size(OnDiskBytes.Value) : Format.Size(Model.DefaultBytes);
    public string SizeTip => Installed && OnDiskBytes > 0
        ? $"On disk now. Gufo's catalog lists {Format.Size(Model.DefaultBytes)} for the default download."
        : "Download size of the default files (from Gufo's catalog).";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Size), nameof(SizeTip))]
    private long? _onDiskBytes;
    public string Description => Model.Description;
    public bool Installed => Model.IsInstalled;
    public bool CanTick => Installed || Model.CanDownload;
    public string Group => Installed ? "Installed" : Model.NeedsExtension ? "Need an extra extension (not downloadable here)" : "Available to download";
    public int GroupOrder => Installed ? 0 : Model.NeedsExtension ? 2 : 1;

    [ObservableProperty] private string _status;
    [ObservableProperty] private bool _isChecked;

    /// <summary>For an installed model: a task in progress (adding a part), shown under the Installed tag.</summary>
    public string StatusNote => Installed && !Status.StartsWith("installed", StringComparison.OrdinalIgnoreCase) ? Status : "";
    partial void OnStatusChanged(string value) => OnPropertyChanged(nameof(StatusNote));

    /// <summary>The last `gufo model verify` result for this model.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CheckText), nameof(CheckFailed), nameof(CheckTip), nameof(NeedsRepair), nameof(RepairTip))]
    private ModelCheck? _check;

    public bool CheckFailed => Installed && Check is { Ok: false };
    public string CheckText => !Installed || Check is null ? ""
        : Check.Ok ? $"Checked {Format.When(Check.Time)}" : "Damaged: " + Check.Summary;
    public string CheckTip => Check is null ? "" : Check.Ok
        ? $"gufo model verify found every file intact ({Check.Time:yyyy-MM-dd HH:mm})."
        : $"gufo model verify ({Check.Time:yyyy-MM-dd HH:mm}):\n" + string.Join("\n", Check.Problems);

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
    /// <summary>Shown in place of the empty table: why there are no rows (or that the list is still being read).</summary>
    public string EmptyText => Rows.Count > 0 ? "" : _emptyReason ?? "Reading Gufo's model list...";
    private string? _emptyReason;
    [ObservableProperty] private string _progressText = "";
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private bool _progressVisible;
    [ObservableProperty] private bool _loading;
    /// <summary>Disk use of the installed models and free space on their drive.</summary>
    [ObservableProperty] private string _diskText = "";
    /// <summary>The task output panel: shown when a task starts, kept until hidden so results can be read.</summary>
    [ObservableProperty] private bool _outputVisible;

    public string ModelsDir => _host.Settings.ModelsDir;

    public ModelsViewModel(AppHost host)
    {
        _host = host;
        Jobs = new JobQueue(host.Cli);
        Rows.CollectionChanged += (_, _) => OnPropertyChanged(nameof(EmptyText));
        Jobs.JobFinished += async (job, code) =>
        {
            AfterJob(job, code);
            await RefreshAsync();
            ModelsChanged?.Invoke();
        };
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
            var manifest = InstalledManifest.Load(ModelsDir);
            if (cat is not null) { _host.Servers.Catalog = cat; CatalogChanged?.Invoke(); }
            Rows.Clear();
            OnPropertyChanged(nameof(ModelsDir));
            if (cat is null)
            {
                SelectionText = _host.Cli.Exists ? "Couldn't run gufo to list models." : $"gufo.exe isn't at {_host.Settings.GufoExe}. Install Gufo on the Updates tab.";
                _emptyReason = SelectionText; OnPropertyChanged(nameof(EmptyText));
                return;
            }
            foreach (var m in cat.Models.OrderBy(m => m.IsInstalled ? 0 : m.NeedsExtension ? 2 : 1).ThenBy(m => m.Kind).ThenBy(m => m.Id))
            {
                _sizes[m.Id] = m.DefaultBytes;
                foreach (var c in m.OptionalComponents)
                    _sizes[m.Id + "+" + c.Role.ToLowerInvariant()] = (m.IsInstalled ? 0 : m.DefaultBytes) + c.Bytes;
                var status = m.Status;
                if (Jobs.Current?.ModelId == m.Id) status = "working on it...";
                else if (Jobs.Pending.Any(j => j.ModelId == m.Id)) status = "queued";
                var row = new ModelRowViewModel(m, status, role => ModelParts.IsInstalled(manifest, ModelsDir, m.Id, role),
                    m.IsInstalled ? ModelParts.Outdated(m, manifest?.Find(m.Id)) : null);
                if (ticked.Contains(m.Id) && row.CanTick) row.IsChecked = true;
                row.Check = _host.Checks.Get(m.Id);
                row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ModelRowViewModel.IsChecked)) UpdateSelectionText(); };
                foreach (var part in row.Parts) part.PropertyChanged += (_, _) => UpdateSelectionText();
                Rows.Add(row);
            }
            UpdateSelectionText();
            _emptyReason = ShowRegistry ? "Gufo lists no models."
                : "Gufo lists no models that work without an extra extension. Tick 'Also show models that need an extra extension' to see the others.";
            OnPropertyChanged(nameof(EmptyText));
            _ = MeasureDiskUseAsync(Rows.Where(r => r.Installed).ToList());
        }
        finally { Loading = false; }
    }

    /// <summary>
    /// Sizes of the installed models' folders (in the background). The files in blobs are the same
    /// files (hardlinks), so they aren't counted again.
    /// </summary>
    private async Task MeasureDiskUseAsync(List<ModelRowViewModel> installed)
    {
        var dir = ModelsDir;
        var sizes = await Task.Run(() => installed.Select(r => DiskSpace.FolderBytes(Path.Combine(dir, r.Id))).ToList());
        for (int i = 0; i < installed.Count; i++) installed[i].OnDiskBytes = sizes[i];
        var free = DiskSpace.FreeBytes(dir);
        var drive = DiskSpace.DriveOf(dir);
        var freeText = free is { } f ? $"{Format.Size(f)} free on {drive}." : "";
        // Nothing installed: just the free space, and no word about blobs yet.
        DiskText = installed.Count == 0
            ? ("No models installed yet. " + freeText).Trim()
            : $"Installed models use {(sizes.Sum() > 0 ? Format.Size(sizes.Sum()) : "0 MB")} on {drive}" + (free is { } f2 ? $" ({Format.Size(f2)} free)." : ".") +
              " The files in blobs are the same files as in the model folders (hardlinks): remove models with Remove checked, never by deleting files by hand.";
    }

    [RelayCommand] private void HideOutput() => OutputVisible = false;

    /// <summary>
    /// Every finished download is checked against Gufo's pinned SHA-256 sums, and every
    /// check's result is kept to show on the model's row.
    /// </summary>
    private void AfterJob(GufoJob job, int code)
    {
        if (VerifyOutput.ModelToCheckAfter(job.Args, code) is { } id)
            Jobs.Enqueue(VerifyJob(new[] { id }, $"Checking the files of {id}"));
        switch (job.Args)
        {
            case ["model", "verify", _, ..]:
                var ids = job.Args.Skip(2).ToList();
                var results = VerifyOutput.Parse(Jobs.LastOutput, ids, code, DateTime.Now);
                _host.Checks.Record(results);
                if (job.Label.StartsWith(FullCheckLabel, StringComparison.Ordinal))
                {
                    _host.Checks.LastFullCheck = DateTime.Now;
                    _host.Checks.Save();
                }
                var bad = results.Where(r => !r.Value.Ok).Select(r => r.Key).ToList();
                if (bad.Count > 0)
                    _host.RaiseNotify("A model's files are damaged", $"{string.Join(", ", bad)}: see the Models page to download again.", problem: true);
                break;
        }
    }

    public const string FullCheckLabel = "Checking all installed models";

    private static GufoJob VerifyJob(IReadOnlyList<string> ids, string label) =>
        new(label, new[] { "model", "verify" }.Concat(ids).ToArray(), ids.Count == 1 ? ids[0] : null);

    /// <summary>Downloads a damaged model again (Gufo repairs it), with the optional parts it has.</summary>
    [RelayCommand]
    private void Repair(ModelRowViewModel? row)
    {
        if (row is not { Installed: true }) return;
        if (!Shell.Confirm($"Download the damaged or missing files of {row.Name} again?\n\n{row.RepairTip}\n\nGufo fetches what's wrong or missing; the model's files are checked again afterwards.")) return;
        var parts = row.Parts.Where(p => p.Installed).Select(p => p.Role);
        Jobs.Enqueue(new GufoJob($"Repairing {row.Id}", ModelParts.InstallArgs(row.Id, parts), row.Id));
        row.Status = Jobs.Current?.ModelId == row.Id ? "working on it..." : "queued";
    }

    /// <summary>Moves one model to the files Gufo pins now (`gufo model update ID`).</summary>
    [RelayCommand]
    private async Task UpdateModelAsync(ModelRowViewModel? row)
    {
        if (row is not { HasUpdate: true }) return;
        if (!Shell.Confirm($"Update {row.Name} to the files this Gufo version pins?\n\n{row.UpdateText}\n\nGufo downloads what changed; the files are checked afterwards.")) return;
        var procs = await Task.Run(GufoProcesses.List);
        var serving = _host.Settings.Servers.Where(p => p.Model == row.Id && Core.Servers.ServerManager.FindProcess(p, procs) is not null).ToList();
        if (serving.Count > 0)
        {
            if (!Shell.Confirm($"{string.Join(", ", serving.Select(s => s.Name))} is using {row.Name}, and updating replaces its files. Stop it first?\n\nStart it again from the Server page afterwards.")) return;
            foreach (var p in serving) await _host.Servers.StopAsync(p);
        }
        Jobs.Enqueue(new GufoJob($"Updating {row.Id}", new[] { "model", "update", row.Id }, row.Id));
        row.Status = Jobs.Current?.ModelId == row.Id ? "working on it..." : "queued";
    }

    /// <summary>Checks every installed model's files (the monthly check, or on request).</summary>
    public void CheckAllInstalled(string why)
    {
        var ids = Rows.Where(r => r.Installed).Select(r => r.Id).ToList();
        if (ids.Count == 0) return;
        Jobs.Enqueue(VerifyJob(ids, $"{FullCheckLabel} ({why})"));
    }

    [RelayCommand]
    private void CheckAll()
    {
        var rows = Rows.Where(r => r.Installed).ToList();
        if (rows.Count == 0) { Shell.Info("No installed models to check."); return; }
        var last = _host.Checks.LastFullCheck;
        var bytes = rows.Sum(r => (double)r.Model.DefaultBytes + r.Parts.Where(p => p.Installed).Sum(p => (double)p.Component.Bytes));
        if (!Shell.Confirm($"Check the files of all {rows.Count} installed models against Gufo's SHA-256 sums?\n\n" +
            $"Gufo reads about {Format.Size(bytes)} from disk; that takes a few minutes. Servers keep running.\n\n" +
            "Gufo Manager also does this once a month at a quiet moment.", "Check all installed models")) return;
        CheckAllInstalled("on request");
    }

    /// <summary>Checks one model (offered after its server stopped unexpectedly).</summary>
    public void CheckModel(string id) => Jobs.Enqueue(VerifyJob(new[] { id }, $"Checking the files of {id}"));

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
        SelectionText = $"{ticked.Count} ticked" + (missing.Count > 0 ? $"; downloading them fetches about {Format.Size(missing.Sum(r => (double)r.Model.DefaultBytes + r.Parts.Where(p => p.IsChosen).Sum(p => (double)p.Component.Bytes)))}" : "");
    }

    private void SetRowStatus(string id, string status)
    {
        var r = Rows.FirstOrDefault(x => x.Id == id);
        if (r is not null) r.Status = status;
    }

    /// <summary>The GPU's total and free memory now, for the download question (null: not known).</summary>
    public Func<(long Total, long Free)?>? GpuRoom { get; set; }

    /// <summary>
    /// The size of a model's files, to estimate the GPU memory it needs: on disk if installed, else the catalog's
    /// download size; for a GGUF path, the file (all parts of a split file). Null when not known.
    /// </summary>
    public long? FileBytes(string model)
    {
        model = model.Trim();
        if (Core.Servers.ServerArgs.IsGgufPath(model))
        {
            try
            {
                var f = new FileInfo(model);
                if (!f.Exists) return null;
                var m = System.Text.RegularExpressions.Regex.Match(f.Name, @"^(.*)-00001-of-(\d+)\.gguf$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                return m.Success
                    ? f.Directory!.EnumerateFiles(m.Groups[1].Value + "-*-of-" + m.Groups[2].Value + ".gguf").Sum(x => x.Length)
                    : f.Length;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
        }
        var r = Rows.FirstOrDefault(x => x.Id.Equals(model, StringComparison.OrdinalIgnoreCase));
        if (r is null) return null;
        return r.Installed && r.OnDiskBytes > 0 ? r.OnDiskBytes : r.Model.DefaultBytes > 0 ? r.Model.DefaultBytes : null;
    }

    [RelayCommand(CanExecute = nameof(CanDownload))]
    private void DownloadChecked()
    {
        var rows = Rows.Where(r => r.IsChecked && !r.Installed && r.Model.CanDownload).ToList();
        if (rows.Count == 0) { Shell.Info("Tick one or more models that are not installed yet."); return; }
        static List<ModelPartViewModel> Chosen(ModelRowViewModel r) => r.Parts.Where(p => p.IsChosen).ToList();
        var total = rows.Sum(r => (double)r.Model.DefaultBytes + Chosen(r).Sum(p => (double)p.Component.Bytes));
        var list = string.Join("\n", rows.Select(r => $"   {r.Id}  ({r.Size})" +
            string.Concat(Chosen(r).Select(p => $"\n      + {p.Label} ({p.Size})"))));
        if (DiskSpace.FreeBytes(ModelsDir) is { } free && free < total + DiskSpace.Margin)
        {
            Shell.Error($"There isn't room for these downloads: {DiskSpace.DriveOf(ModelsDir)} has {Format.Size(free)} free and they need about {Format.Size(total)} (plus 1 GB to spare).\n\nRemove a model you don't use, or untick some, and try again.");
            return;
        }
        var fit = GpuRoom?.Invoke() is { } room
            ? MemoryPlan.FitLine(room.Total, room.Free, rows.Select(r => (r.Id, r.Model.DefaultBytes)))
            : null;
        if (!Shell.Confirm($"Download these models (about {Format.Size(total)} in all)?\n\n{list}\n\n" +
            (fit is null ? "" : fit + "\n\n") + "They download one at a time; you can keep using Gufo Manager.")) return;
        foreach (var r in rows)
        {
            Jobs.Enqueue(new GufoJob($"Downloading {r.Id}", ModelParts.InstallArgs(r.Id, Chosen(r).Select(p => p.Role)), r.Id));
            r.Status = Jobs.Current?.ModelId == r.Id ? "working on it..." : "queued";
            r.IsChecked = false;
        }
    }

    /// <summary>Downloads one optional part of an installed model, e.g. its separate MTP file.</summary>
    [RelayCommand]
    public void AddPart(ModelPartViewModel? part)
    {
        if (part is not { CanAdd: true }) return;
        var row = part.Row;
        if (Jobs.Current?.ModelId == row.Id || Jobs.Pending.Any(j => j.ModelId == row.Id)) { Shell.Info($"{row.Name} already has a task queued; try again when it's done."); return; }
        if (!Shell.Confirm($"Download this optional part of {row.Name}?\n\n   {part.Label} ({part.Size})\n\n" +
            "Running servers keep running. A server that can use it switches to it at its next restart; the Server page offers to restart.")) return;
        Jobs.Enqueue(new GufoJob($"Downloading {row.Id}: {part.Label}", ModelParts.InstallArgs(row.Id, new[] { part.Role }), row.Id));
        row.Status = Jobs.Current?.ModelId == row.Id ? "working on it..." : "queued";
    }

    /// <summary>Adds an optional part by model id and role (from the Server page).</summary>
    public void AddPartById(string modelId, string role) =>
        AddPart(Rows.FirstOrDefault(r => r.Id == modelId)?.Parts.FirstOrDefault(p => p.Role.Equals(role, StringComparison.OrdinalIgnoreCase)));

    [RelayCommand(CanExecute = nameof(AnyInstalledTicked))]
    private async Task RemoveCheckedAsync()
    {
        var rows = Rows.Where(r => r.IsChecked && r.Installed).ToList();
        if (rows.Count == 0) { Shell.Info("Tick one or more installed models to remove."); return; }
        var list = string.Join("\n", rows.Select(r => $"   {r.Id}"));
        if (!Shell.ConfirmRisky($"Delete the files of these models from {ModelsDir}?\n\n{list}\n\nThis can't be undone; you'd have to download them again.", "Remove models")) return;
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
            Jobs.Enqueue(VerifyJob(new[] { r.Id }, $"Checking the files of {r.Id}"));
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
