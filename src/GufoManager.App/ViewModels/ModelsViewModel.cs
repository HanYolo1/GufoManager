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
    /// <summary>0.59.2: its line in the model's ... menu.</summary>
    public string MenuText => $"{Label} ({Size})";

    [ObservableProperty] private bool _isChosen;
}

public sealed partial class ModelRowViewModel : ObservableObject, ILibraryRow
{
    public CatalogModel Model { get; }
    public ModelRowViewModel(CatalogModel m, string status, Func<string, bool>? partInstalled = null, IReadOnlyList<string>? outdated = null,
        ModelUpdate? update = null)
    {
        Outdated = outdated ?? Array.Empty<string>();
        Update = update;
        Model = m;
        _status = status;
        Parts = m.OptionalComponents.Select(c => new ModelPartViewModel(this, c, partInstalled?.Invoke(c.Role) == true)).ToList();
        // Recommended setup: an installed model should have every required and default part on disk.
        if (m.IsInstalled && partInstalled is not null)
        {
            // A part the newer pinned files add isn't "missing": Update brings it.
            var missing = m.Components.Where(c => !c.Install.Equals("optional", StringComparison.OrdinalIgnoreCase) && !partInstalled(c.Role) &&
                                                  update?.Added.Contains(c.Role) != true).ToList();
            Missing = missing.Select(c => $"{ModelParts.Describe(c.Role)} ({Format.Size(c.Bytes)})").ToList();
            MissingBytes = missing.Sum(c => c.Bytes);
        }
    }

    /// <summary>Installed parts whose pinned files changed (e.g. after a Gufo update).</summary>
    public IReadOnlyList<string> Outdated { get; }
    /// <summary>The newer pinned files (0.29.0), when they fit the GPU.</summary>
    public ModelUpdate? Update { get; }
    public bool HasUpdate => Installed && (Update is not null || Outdated.Count > 0);
    public string UpdateText => !HasUpdate ? "" : Update?.Text ?? "Gufo pins newer files: " + string.Join(", ", Outdated.Select(ModelParts.Describe)) + ".";
    /// <summary>The row's line under "Update available" (0.31.1): what changed and the size, without repeating that there's an update.</summary>
    public string UpdateSummary => !HasUpdate ? "" : Update?.Summary ?? "Newer " + string.Join(", ", Outdated.Select(ModelParts.Describe));

    /// <summary>Required or default parts of an installed model that aren't on disk.</summary>
    public IReadOnlyList<string> Missing { get; } = Array.Empty<string>();
    public string MissingText => Missing.Count == 0 ? "" : "Missing: " + string.Join(", ", Missing);
    /// <summary>0.59.0: the size of what's missing, for a short headline ("Needs 33.5 GB of downloads").</summary>
    public long MissingBytes { get; }
    /// <summary>Something Download again would fix: damaged files or missing parts.</summary>
    public bool NeedsRepair => CheckFailed || Missing.Count > 0;
    public string RepairTip => string.Join("\n\n", new[] { CheckFailed ? CheckTip : "", MissingText }.Where(s => s.Length > 0));

    /// <summary>Optional parts Gufo installs only when asked.</summary>
    public IReadOnlyList<ModelPartViewModel> Parts { get; }

    public string Id => Model.Id;
    public string LibraryName => Name;
    public string LibraryKind => Kind;
    public long LibraryBytes => OnDiskBytes is > 0 and var b ? b : Model.DefaultBytes;
    /// <summary>"52 tok/s, 41/50 questions", measured on this PC; "" when it wasn't.</summary>
    [ObservableProperty] private string _measured = "";
    /// <summary>0.59.2: an optional part can be added (in the ... menu, under "Add an optional part").</summary>
    public bool HasAddableParts => Parts.Any(p => p.CanAdd);
    /// <summary>0.59.2: its nickname, shown beside its name; empty when it has none.</summary>
    [ObservableProperty] private string _nickname = "";
    public string Name => ShowQuant && Quant.Length > 0 ? BaseName + " · " + Quant : BaseName;
    public string BaseName => GufoManager.Core.Util.Display.ModelName(Model.Id, Model.Description);
    public string Quant => GufoManager.Core.Util.Display.ModelQuant(Model.Description);
    /// <summary>Another model in the catalog has the same name (Gufo's Q4 and Q8 builds): the quantization tells them apart.</summary>
    public bool ShowQuant { get; set; }
    public string Variant => GufoManager.Core.Util.Display.ModelVariant(Model.Description);
    public string Kind => Model.Kind;
    /// <summary>Installed: what the model's folder takes on disk now; otherwise the download size from Gufo's catalog.</summary>
    public string Size => Installed && OnDiskBytes > 0 ? Format.Size(OnDiskBytes.Value) : Format.Size(Model.DefaultBytes);
    public string SizeTip => Installed && OnDiskBytes > 0
        ? $"On disk now. Gufo's catalog lists {Format.Size(Model.DefaultBytes)} for the default download."
        : "Download size of the default files (from Gufo's catalog).";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Size), nameof(SizeTip), nameof(Details))]
    private long? _onDiskBytes;
    public string Description => Model.Description;
    public bool Installed => Model.IsInstalled;
    /// <summary>A model in the catalog that Gufo can download here (not one that needs an extension first).</summary>
    public bool CanGet => !Installed && Model.CanDownload && !IsTask;
    public bool NeedsExtension => !Installed && Model.NeedsExtension;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTask), nameof(TaskText), nameof(CanGet), nameof(IsQueued))]
    private string _status;

    /// <summary>0.63.0: waiting its turn in the queue; Remove takes it off.</summary>
    public bool IsQueued => Status == "queued";

    /// <summary>A task in progress for this model (queued, downloading, checking).</summary>
    public bool IsTask => ModelBrowse.IsTask(Status);
    public string TaskText => IsTask ? char.ToUpperInvariant(Status[0]) + Status[1..] : "";

    /// <summary>"In groups: Coding, Voice chat": the groups that run it.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(UnusedVisible))] private string _usedBy = "";
    /// <summary>Redesign: "Last used 5 weeks ago" for an installed model no setup ran for a while; "" otherwise.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(UnusedVisible))] private string _unused = "";
    public bool UnusedVisible => Unused.Length > 0 && UsedBy.Length == 0;
    /// <summary>A warning when the model is bigger than the GPU's memory.</summary>
    [ObservableProperty] private string? _tooBig;
    /// <summary>0.60.3: the explanation behind "Streams from the SSD", for a model Gufo streams that's bigger than the GPU.</summary>
    [ObservableProperty] private string? _streamsTip;
    /// <summary>Type and size, and for an installed model the optional parts it has.</summary>
    public string Details => Installed
        ? string.Join(" · ", new[] { Kind, Size }.Concat(Parts.Where(p => p.Installed).Select(p => "+ " + p.Label)))
        : $"{Kind} · {Size}";

    /// <summary>Gufo's quality report for the model, when Gufo publishes one (null otherwise).</summary>
    public string? QualityUrl => QualityReports.Url(Model);
    public bool HasQuality => QualityUrl is not null;

    /// <summary>For an installed model: a task in progress (adding a part), shown under the Installed tag. Gufo's own
    /// "update available" isn't repeated: the newer-files line already says it.</summary>
    public string StatusNote =>
        Model.IsUnknownStatus && Status == Model.Status ? $"Gufo says: {Status}"
        : Installed && !Status.StartsWith("installed", StringComparison.OrdinalIgnoreCase) &&
          !Status.Equals("update available", StringComparison.OrdinalIgnoreCase) ? Status : "";

    /// <summary>A model type from a later Gufo (0.30.0): which Gufo it came with, and a server type to pick once.</summary>
    public bool IsNewKind => Model.IsNewKind;
    public string NewKindSeenIn { get; set; } = "";
    public string NewKindText => !IsNewKind ? "" :
        $"New type of model{(NewKindSeenIn.Length > 0 ? " in Gufo " + NewKindSeenIn : "")} ({Model.Extension}): Gufo Manager doesn't know which " +
        "server runs it yet. Until you pick one it's offered to text servers.";
    /// <summary>The server type picked for this model's type (0.30.0); "" when it's a type Gufo Manager knows.</summary>
    public bool KindWasPicked => ModelKinds.Chosen.ContainsKey(Model.Extension) && !ModelKinds.IsKnown(Model.Extension);
    public IReadOnlyList<KindChoice> KindChoices { get; } = KindChoice.All;
    private KindChoice? _pickedKind;
    public KindChoice? PickedKind
    {
        get => _pickedKind;
        set { if (SetProperty(ref _pickedKind, value) && value is not null) KindPicked?.Invoke(this, value.Kind); }
    }
    public Action<ModelRowViewModel, GufoManager.Core.Servers.ServerKind>? KindPicked { get; set; }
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
}

public sealed partial class ModelsViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly DownloadMonitor _monitor = new();
    private readonly Dictionary<string, long> _sizes = new();
    private bool _wasDownloading;
    /// <summary>0.63.0: a gufo download this Gufo Manager didn't start (a terminal, another copy); 0 when none.</summary>
    private int _otherDownloadPid;
    private string _otherDownloadWhat = "";
    private DateTime? _otherDownloadStart;
    private IReadOnlyDictionary<string, DateTime> _otherDownloadSnapshot = new Dictionary<string, DateTime>();
    private bool _cancelling;

    public JobQueue Jobs { get; }
    /// <summary>Every model in Gufo's catalog (installed or not).</summary>
    public ObservableCollection<ModelRowViewModel> Rows { get; } = new();
    /// <summary>The "Installed" view.</summary>
    public ObservableCollection<ModelRowViewModel> InstalledRows { get; } = new();
    /// <summary>The "Get models" view: models not installed, after the search and type filter.</summary>
    public ObservableCollection<ModelRowViewModel> CatalogRows { get; } = new();

    /// <summary>Whether the view was picked (by the user, or by the first refresh); see <see cref="Split"/>.</summary>
    private bool _viewChosen;
    [ObservableProperty] private string _search = "";
    partial void OnSearchChanged(string value) => FilterCatalog();

    /// <summary>0.65.1: how the two lists are sorted; the suggested order first (updates and used models, then by type).</summary>
    public static IReadOnlyList<string> SortChoices { get; } = new[] { "Suggested order", "Name", "Size, largest first", "Type" };
    [ObservableProperty] private string _installedSort = "Suggested order";
    [ObservableProperty] private string _catalogSort = "Suggested order";
    partial void OnInstalledSortChanged(string value) { Split(); SaveSort(); }
    partial void OnCatalogSortChanged(string value) { FilterCatalog(); SaveSort(); }

    /// <summary>0.65.1: the sort choices are kept for next time.</summary>
    private void SaveSort()
    {
        if (_host is null || (_host.Settings.ModelsInstalledSort == InstalledSort && _host.Settings.ModelsCatalogSort == CatalogSort)) return;
        _host.Settings.ModelsInstalledSort = InstalledSort;
        _host.Settings.ModelsCatalogSort = CatalogSort;
        _host.Save();
    }

    private static IEnumerable<ModelRowViewModel> Sorted(IEnumerable<ModelRowViewModel> rows, string sort, Func<IEnumerable<ModelRowViewModel>, IEnumerable<ModelRowViewModel>> suggested) => sort switch
    {
        "Name" => rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase),
        "Size, largest first" => rows.OrderByDescending(r => r.Installed && r.OnDiskBytes > 0 ? r.OnDiskBytes!.Value : r.Model.DefaultBytes).ThenBy(r => r.Name),
        "Type" => rows.OrderBy(r => r.Kind).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase),
        _ => suggested(rows),
    };
    public ObservableCollection<string> Kinds { get; } = new() { ModelBrowse.AllKinds };
    [ObservableProperty] private string _kind = ModelBrowse.AllKinds;

    /// <summary>Redesign: "Get one" from Help me pick: the list shows models of this kind (nothing is downloaded).</summary>
    public void ShowKind(Core.Servers.ServerKind kind)
    {
        Search = "";
        if (Rows.FirstOrDefault(r => r.Model.ServerKind == kind) is { } row && Kinds.Contains(row.Kind)) Kind = row.Kind;
    }
    partial void OnKindChanged(string value) => FilterCatalog();
    /// <summary>0.41.1: models whose files are missing don't count as installed; the title says how many need files.</summary>
    /// <summary>0.59.2: just the count; the banner and each row's tag say which need files.</summary>
    public string InstalledTitle => $"Library ({LibraryRows.Count})";
    /// <summary>0.59.0: one banner for every model with missing files, instead of a warning on each row.</summary>
    public bool HasRepairs => InstalledRows.Count(r => r.Missing.Count > 0) > 1;
    public string RepairAllText => InstalledRows.Where(r => r.Missing.Count > 0).ToList() is { Count: > 1 } rows
        ? $"{rows.Count} models need downloading ({Format.Size(rows.Sum(r => r.MissingBytes))})." : "";
    /// <summary>0.59.0: Update all shows only when there's something to update.</summary>
    public bool HasUpdates => Rows.Any(r => r.HasUpdate);
    /// <summary>Under the Installed view's header: updates, problems and when the files were last checked.</summary>
    [ObservableProperty] private string _installedSummary = "";
    /// <summary>The Get models view when nothing matches.</summary>
    public string CatalogEmptyText => Rows.Count == 0 || CatalogRows.Count > 0 ? ""
        : Rows.Any(r => !r.Installed) ? "No model matches." : "Every model in Gufo's catalog is installed.";

    /// <summary>Raised after the installed models may have changed.</summary>
    public event Action? ModelsChanged;
    /// <summary>Raised after Gufo's catalog has been read again.</summary>
    public event Action? CatalogChanged;

    [ObservableProperty] private bool _showRegistry;
    /// <summary>Why the model list couldn't be read, if it couldn't.</summary>
    [ObservableProperty] private string _selectionText = "";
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
        _installedSort = SortChoices.Contains(host.Settings.ModelsInstalledSort) ? host.Settings.ModelsInstalledSort : SortChoices[0];
        _catalogSort = SortChoices.Contains(host.Settings.ModelsCatalogSort) ? host.Settings.ModelsCatalogSort : SortChoices[0];
        host.NicknamesChanged += ShowNicknames;
        Jobs = new JobQueue(host.Cli, host.Servers);
        Jobs.TakeSnapshot = () => Path.IsPathRooted(ModelsDir) ? DownloadMonitor.Snapshot(Path.Combine(ModelsDir, "downloads")) : new Dictionary<string, DateTime>();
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
            if (e.PropertyName == nameof(JobQueue.Current)) OnPropertyChanged(nameof(CanCancel));
        };
    }

    partial void OnShowRegistryChanged(bool value) => _ = RefreshAsync();

    [RelayCommand]
    public async Task RefreshAsync()
    {
        Loading = true;
        try
        {
            var chosen = Rows.SelectMany(r => r.Parts.Where(p => p.IsChosen).Select(p => r.Id + "+" + p.Role)).ToHashSet();
            var cat = await _host.Cli.GetCatalogAsync(ShowRegistry);
            var manifest = InstalledManifest.Load(ModelsDir);
            if (cat is not null) { _host.Servers.Catalog = cat; CatalogChanged?.Invoke(); }
            await Task.Run(_host.Servers.EnsureServeHelp);
            if (cat is not null) await NoteNewKindsAsync(cat);
            Rows.Clear();
            OnPropertyChanged(nameof(ModelsDir));
            if (cat is null)
            {
                SelectionText = _host.Cli.Exists ? "Couldn't run gufo to list models." : $"gufo.exe isn't at {_host.Settings.GufoExe}. Install Gufo on Settings > Updates.";
                _emptyReason = SelectionText; OnPropertyChanged(nameof(EmptyText));
                Split();
                return;
            }
            SelectionText = "";
            var gpuTotal = GpuRoom?.Invoke()?.Total ?? 0;
            var updates = Core.Gufo.ModelUpdates.Find(cat, manifest, gpuTotal);
            foreach (var m in cat.Models.OrderBy(m => m.IsInstalled ? 0 : m.NeedsExtension ? 2 : 1).ThenBy(m => m.Kind).ThenBy(m => m.Id))
            {
                _sizes[m.Id] = m.DefaultBytes;
                foreach (var c in m.OptionalComponents)
                    _sizes[m.Id + "+" + c.Role.ToLowerInvariant()] = (m.IsInstalled ? 0 : m.DefaultBytes) + c.Bytes;
                var status = m.Status;
                if (Jobs.Current?.ModelId == m.Id) status = "working on it...";
                else if (Jobs.Pending.Any(j => j.ModelId == m.Id)) status = "queued";
                var row = new ModelRowViewModel(m, status, role => ModelParts.IsInstalled(manifest, ModelsDir, m.Id, role),
                    m.IsInstalled ? ModelParts.Outdated(m, manifest?.Find(m.Id)) : null, updates.FirstOrDefault(u => u.Id == m.Id));
                foreach (var part in row.Parts) part.IsChosen = chosen.Contains(m.Id + "+" + part.Role);
                row.Check = _host.Checks.Get(m.Id);
                row.UsedBy = ModelBrowse.InGroups(_host.Settings, p => p.OwnModel is null && p.Model.Trim().Equals(m.Id, StringComparison.OrdinalIgnoreCase));
                if (m.IsInstalled) row.Unused = Core.Servers.Setups.UnusedText(Core.Servers.Setups.LastUsed(_host.Settings, m.Id), DateTime.Now);
                if (row.IsNewKind) row.NewKindSeenIn = _host.Settings.NewKindsSeen.GetValueOrDefault(m.Extension) ?? "";
                row.KindPicked = PickKind;
                if (!m.IsInstalled) row.TooBig = ModelBrowse.TooBig(m.DefaultBytes, gpuTotal, m.StreamsExperts);
                row.StreamsTip = ModelBrowse.StreamsNote(m.DefaultBytes, gpuTotal, m.StreamsExperts);
                Rows.Add(row);
            }
            foreach (var g in Rows.GroupBy(r => r.BaseName).Where(g => g.Count() > 1))
                foreach (var r in g) r.ShowQuant = true;
            _host.SetModelUpdates(updates);
            Announce(updates, cat);
            _emptyReason = ShowRegistry ? "Gufo lists no models."
                : "Gufo lists no models that work without an extra extension. Tick 'Also show models that need an extra extension' to see the others.";
            OnPropertyChanged(nameof(EmptyText));
            Split();
            if (!ShowOwn && _host.Settings.OwnModels.Count > 0) await RefreshOwnAsync();   // on its own view it's read when that opens
            _ = MeasureDiskUseAsync(Rows.Where(r => r.Installed).ToList()).ContinueWith(t => App.LogError("Measuring the models' disk use failed", t.Exception!), TaskContinuationOptions.OnlyOnFaulted);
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
        if (InstalledSort == "Size, largest first") FillLibrary();
        var free = DiskSpace.FreeBytes(dir);
        var drive = DiskSpace.DriveOf(dir);
        var freeText = free is { } f ? $"{Format.Size(f)} free on {drive}." : "";
        // Nothing installed: just the free space, and no word about blobs yet.
        DiskText = installed.Count == 0 ? ("No models installed yet. " + freeText).Trim()
            : sizes.Sum() == 0 ? freeText
            : $"Installed models use {Format.Size(sizes.Sum())} on {drive}" + (free is { } f2 ? $" ({Format.Size(f2)} free)." : ".");
    }

    /// <summary>Fills the two views from <see cref="Rows"/>. The first time, an empty Installed view opens Get models instead.</summary>
    private void Split()
    {
        InstalledRows.Clear();
        ShowNicknames();
        foreach (var r in Sorted(Rows.Where(r => r.Installed), InstalledSort, x => x.OrderBy(r => !r.HasUpdate).ThenBy(r => r.UsedBy.Length == 0).ThenBy(r => r.Kind).ThenBy(r => r.Name))) InstalledRows.Add(r);
        var kinds = Rows.Where(r => !r.Installed).Select(r => r.Kind).Distinct().OrderBy(k => k).ToList();
        var kind = Kind;
        Kinds.Clear();
        Kinds.Add(ModelBrowse.AllKinds);
        foreach (var k in kinds) Kinds.Add(k);
        Kind = Kinds.Contains(kind) ? kind : ModelBrowse.AllKinds;
        FilterCatalog();
        FillLibrary();
        OnPropertyChanged(nameof(RepairAllText)); OnPropertyChanged(nameof(HasRepairs)); OnPropertyChanged(nameof(HasUpdates));
        var updates = InstalledRows.Count(r => r.HasUpdate);
        var broken = InstalledRows.Count(r => r.NeedsRepair);
        var last = _host.Checks.LastFullCheck;
        var unused = InstalledRows.Where(r => r.UnusedVisible).ToList();
        long unusedBytes = unused.Sum(r => r.OnDiskBytes ?? r.Model.DefaultBytes);
        InstalledSummary = string.Join(" · ", new[]
        {
            unused.Count == 0 ? "" : $"{unused.Count} not used for a month or more ({Format.Size(unusedBytes)})",
            updates == 1 ? "1 update" : updates > 1 ? $"{updates} updates" : "",
            broken > 0 && !HasRepairs ? $"{broken} to download again" : "",   // 0.59.2: not when the banner says it
            InstalledRows.Count == 0 ? "" : last is { } t ? $"checked {Format.When(t)}" : "not all checked yet",
        }.Where(s => s.Length > 0));
        if (!_viewChosen && Rows.Count > 0 && InstalledRows.Count == 0 && ShowInstalled)
        {
            View = ModelsView.Catalog;
            _viewChosen = false;
        }
    }

    /// <summary>The Get models view: models not installed that match the search box and type.</summary>
    private void FilterCatalog()
    {
        CatalogRows.Clear();
        foreach (var r in Sorted(Rows.Where(r => !r.Installed && ModelBrowse.Matches(r.Id, r.Description, r.Kind, Search, Kind)), CatalogSort,
                                 x => x.OrderBy(r => r.NeedsExtension).ThenBy(r => r.Kind).ThenBy(r => r.Name)))
            CatalogRows.Add(r);
        OnPropertyChanged(nameof(CatalogEmptyText));
    }

    /// <summary>"Free up disk space..." (set by the main view model, which knows the servers and updates).</summary>
    public System.Windows.Input.ICommand? FreeUpSpace { get; set; }
    /// <summary>0.51.0: "Find duplicate models..." (set by the main view model).</summary>
    public System.Windows.Input.ICommand? FindDuplicates { get; set; }

    [RelayCommand] private void HideOutput() => OutputVisible = false;
    [RelayCommand] private void OpenQualityReport(ModelRowViewModel? row) { if (row?.QualityUrl is { } u) Shell.OpenUrl(u); }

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
                    _host.RaiseNotify("A model's files are damaged", $"{string.Join(", ", bad)}: see the Models page to download again.", problem: true, page: Pages.Models);
                break;
        }
    }

    public const string FullCheckLabel = "Checking all installed models";

    private static GufoJob VerifyJob(IReadOnlyList<string> ids, string label) =>
        new(label, new[] { "model", "verify" }.Concat(ids).ToArray(), ids.Count == 1 ? ids[0] : null);

    /// <summary>0.59.0: downloads the missing files of every model that has some, after one question that lists them.</summary>
    [RelayCommand]
    private void RepairAll()
    {
        var rows = InstalledRows.Where(r => r.Missing.Count > 0).ToList();
        if (rows.Count == 0) return;
        var bytes = rows.Sum(r => r.MissingBytes);
        if (DiskSpace.FreeBytes(ModelsDir) is { } free && free < bytes)
        {
            Shell.Error($"These downloads need {Format.Size(bytes)}, and the models folder's drive has {Format.Size(free)} free. Free up space first (Models, More, Free up disk space).");
            return;
        }
        var list = string.Join("\n", rows.Select(r => $"• {r.Name}: {string.Join(", ", r.Missing)}"));
        if (!Shell.Confirm($"Download the missing files of {rows.Count} models ({Format.Size(bytes)})?\n\n{list}\n\nGufo fetches them one model at a time; each model's files are checked afterwards.")) return;
        foreach (var row in rows)
        {
            var parts = row.Parts.Where(p => p.Installed).Select(p => p.Role);
            Jobs.Enqueue(new GufoJob($"Repairing {row.Id}", ModelParts.InstallArgs(row.Id, parts), row.Id));
            row.Status = Jobs.Current?.ModelId == row.Id ? "working on it..." : "queued";
        }
    }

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
        if (DiskSpace.CheckModelUpdate(row.Name, row.Update?.DownloadBytes ?? 0, ModelsDir, DiskSpace.FreeBytes(ModelsDir)) is { } noRoom)
        {
            Shell.Error(noRoom);
            return;
        }
        if (!Shell.Confirm($"Update {row.Name} to the files this Gufo version pins?\n\n{row.UpdateText}\n\nGufo downloads what changed; the files are checked afterwards.")) return;
        var procs = await Task.Run(GufoProcesses.List);
        var serving = _host.Settings.Servers.Where(p => p.Model == row.Id && Core.Servers.ServerManager.FindProcess(p, procs) is not null).ToList();
        if (serving.Count > 0)
        {
            if (!Shell.Confirm($"{string.Join(", ", serving.Select(s => s.Name))} is using {row.Name}, and updating replaces its files. Stop it first?\n\nStart it again from the Run page afterwards.")) return;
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

    /// <summary>0.42.0: queues the models another PC had (Load settings), each with the optional parts it had there.</summary>
    public void GetMoved(IReadOnlyList<Core.Settings.MoveModel> models)
    {
        foreach (var m in models)
            Jobs.Enqueue(new GufoJob($"Downloading {m.Id}", ModelParts.InstallArgs(m.Id, m.Parts), m.Id));
    }

    /// <summary>Catalog models that aren't installed and that Gufo can download and run, for the starter groups.</summary>
    public List<Core.Servers.RunnableModel> Downloadable() => Rows.Where(r => !r.Installed && r.Model.CanDownload && r.Model.ServerKind is not null)
        .Select(r => new Core.Servers.RunnableModel(r.Id, r.Name, r.Model.ServerKind!.Value, r.Id, r.Model.DefaultBytes)).ToList();

    /// <summary>Queues these downloads (already agreed to). Returns the ones that weren't queued or running before.</summary>
    public List<string> Download(IEnumerable<string> ids)
    {
        var queued = new List<string>();
        foreach (var id in ids)
        {
            var args = ModelParts.InstallArgs(id);
            if (Jobs.IsQueuedOrRunning(string.Join(' ', args))) continue;
            Jobs.Enqueue(new GufoJob($"Downloading {id}", args, id));
            SetRowStatus(id, Jobs.Current?.ModelId == id ? "working on it..." : "queued");
            queued.Add(id);
        }
        return queued;
    }

    /// <summary>Undo of <see cref="Download"/>: takes them off the queue and stops the one running; the part downloaded is kept.</summary>
    public void TakeBack(IReadOnlyCollection<string> ids)
    {
        foreach (var id in ids)
            if (Jobs.RemoveQueued(id) > 0 && Rows.FirstOrDefault(r => r.Id == id) is { } row) row.Status = row.Model.Status;
        if (Jobs.Current is { ModelId: { } now, Args: ["model", "install", ..] } && ids.Contains(now)) _ = Jobs.CancelCurrent();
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

    /// <summary>
    /// 0.61.0: the model surely can't run: a catalog model that isn't installed, or a GGUF file that's gone. False
    /// when it can't tell (the catalog isn't read yet, or a name it doesn't know), so nothing is refused by mistake.
    /// </summary>
    public bool Missing(string model)
    {
        model = model.Trim();
        if (model.Length == 0) return false;
        if (Core.Servers.ServerArgs.IsGgufPath(model))
        {
            try { return !File.Exists(model); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
        }
        return Rows.FirstOrDefault(x => x.Id.Equals(model, StringComparison.OrdinalIgnoreCase)) is { } r && !r.Installed;
    }

    /// <summary>0.60.2: whether Gufo streams this catalog model from the SSD (its GPU use isn't its file size).</summary>
    public bool Streams(string model) =>
        Rows.FirstOrDefault(x => x.Id.Equals(model.Trim(), StringComparison.OrdinalIgnoreCase)) is { } r && r.Model.StreamsExperts;

    /// <summary>Downloads one model from the Get models view, with the optional parts ticked on its row.</summary>
    [RelayCommand]
    private void DownloadModel(ModelRowViewModel? row)
    {
        if (row is not { CanGet: true }) return;
        var chosen = row.Parts.Where(p => p.IsChosen).ToList();
        var total = row.Model.DefaultBytes + chosen.Sum(p => (double)p.Component.Bytes);
        var parts = string.Concat(chosen.Select(p => $"\n   + {p.Label} ({p.Size})"));
        if (DiskSpace.FreeBytes(ModelsDir) is { } free && free < total + DiskSpace.Margin)
        {
            Shell.Error($"There isn't room for {row.Name}: {DiskSpace.DriveOf(ModelsDir)} has {Format.Size(free)} free and it needs about {Format.Size(total)} (plus 1 GB to spare).\n\nRemove a model you don't use and try again.");
            return;
        }
        var fit = GpuRoom?.Invoke() is { } room ? MemoryPlan.FitLine(room.Total, room.Free, new[] { (row.Id, row.Model.DefaultBytes) }, row.Model.StreamsExperts) : null;
        if (!Shell.Confirm($"Download {row.Name} (about {Format.Size(total)})?\n\n   {row.Id}{parts}\n\n" +
            (fit is null ? "" : fit + "\n\n") + "Downloads run one at a time; you can keep using Gufo Manager.")) return;
        Jobs.Enqueue(new GufoJob($"Downloading {row.Id}", ModelParts.InstallArgs(row.Id, chosen.Select(p => p.Role)), row.Id));
        row.Status = Jobs.Current?.ModelId == row.Id ? "working on it..." : "queued";
    }

    /// <summary>Downloads one optional part of an installed model, e.g. its separate MTP file.</summary>
    [RelayCommand]
    public void AddPart(ModelPartViewModel? part)
    {
        if (part is not { CanAdd: true }) return;
        var row = part.Row;
        if (Jobs.Current?.ModelId == row.Id || Jobs.Pending.Any(j => j.ModelId == row.Id)) { Shell.Info($"{row.Name} already has a task queued; try again when it's done."); return; }
        if (!Shell.Confirm($"Download this optional part of {row.Name}?\n\n   {part.Label} ({part.Size})\n\n" +
            "Running servers keep running. A server that can use it switches to it at its next restart; the Run page offers to restart.")) return;
        Jobs.Enqueue(new GufoJob($"Downloading {row.Id}: {part.Label}", ModelParts.InstallArgs(row.Id, new[] { part.Role }), row.Id));
        row.Status = Jobs.Current?.ModelId == row.Id ? "working on it..." : "queued";
    }

    /// <summary>Adds an optional part by model id and role (from the Run page).</summary>
    public void AddPartById(string modelId, string role) =>
        AddPart(Rows.FirstOrDefault(r => r.Id == modelId)?.Parts.FirstOrDefault(p => p.Role.Equals(role, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Removes one installed model's files (asks first; stops a server using it, if asked to).</summary>
    [RelayCommand]
    private async Task RemoveModelAsync(ModelRowViewModel? row)
    {
        if (row is not { Installed: true }) return;
        if (!Shell.ConfirmRisky($"Delete the files of {row.Name} ({row.Size}) from {ModelsDir}?\n\n   {row.Id}\n\nThis can't be undone; you'd have to download it again.", "Remove a model")) return;
        var procs = await Task.Run(GufoProcesses.List);
        var serving = _host.Settings.Servers.Where(p => p.Model == row.Id && Core.Servers.ServerManager.FindProcess(p, procs) is not null).ToList();
        if (serving.Count > 0)
        {
            if (!Shell.Confirm($"{string.Join(", ", serving.Select(s => s.Name))} is using {row.Name}. Stop it first?")) return;
            foreach (var p in serving) await _host.Servers.StopAsync(p);
        }
        Jobs.Enqueue(new GufoJob($"Removing {row.Id}", new[] { "model", "remove", row.Id }, row.Id));
        row.Status = Jobs.Current?.ModelId == row.Id ? "working on it..." : "queued";
    }

    /// <summary>Checks one installed model's files against Gufo's SHA-256 sums.</summary>
    [RelayCommand]
    private void CheckFiles(ModelRowViewModel? row)
    {
        if (row is { Installed: true }) CheckModel(row.Id);
    }

    [RelayCommand]
    private async Task UpdateAllAsync()
    {
        var pending = Rows.Where(r => r.HasUpdate).ToList();
        var bytes = pending.Sum(r => r.Update?.DownloadBytes ?? 0);
        if (DiskSpace.CheckModelUpdate(pending.Count == 1 ? pending[0].Name : $"{pending.Count} models", bytes, ModelsDir, DiskSpace.FreeBytes(ModelsDir)) is { } noRoom)
        {
            Shell.Error(noRoom);
            return;
        }
        var procs = await Task.Run(GufoProcesses.List);
        if (procs.Any(p => p.Serve is not null))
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

    /// <summary>0.63.0: a task (or a download started elsewhere) runs that Cancel can stop.</summary>
    public bool CanCancel => !_cancelling && (Jobs.IsBusy || _otherDownloadPid != 0);

    private void SetOtherDownload(int pid, string what, DateTime? started)
    {
        if (pid == _otherDownloadPid && what == _otherDownloadWhat && started == _otherDownloadStart) return;
        // First seen: what is in the downloads folder now isn't its doing unless written from here on.
        _otherDownloadSnapshot = pid != 0 && Path.IsPathRooted(ModelsDir) ? DownloadMonitor.Snapshot(Path.Combine(ModelsDir, "downloads")) : new Dictionary<string, DateTime>();
        _otherDownloadPid = pid;
        _otherDownloadWhat = what;
        _otherDownloadStart = started;
        OnPropertyChanged(nameof(CanCancel));
    }

    private void SetCancelling(bool on) { _cancelling = on; OnPropertyChanged(nameof(CanCancel)); }

    /// <summary>
    /// 0.63.0: stops the running task. For a download it first asks whether to keep the part downloaded (installing
    /// again carries on from it) or delete it to free the space; either way it is written to Activity.
    /// </summary>
    [RelayCommand]
    private async Task CancelTask()
    {
        if (_cancelling) return;
        SetCancelling(true);
        try { await CancelTaskCoreAsync(); }
        finally { SetCancelling(false); }
    }

    private async Task CancelTaskCoreAsync()
    {
        var job = Jobs.Current;
        int otherPid = job is null ? _otherDownloadPid : 0;
        if (job is null && otherPid == 0) return;
        var otherWhat = _otherDownloadWhat;
        var otherStart = _otherDownloadStart;
        bool download = job is null || job.Args is ["model", "install" or "update", ..];
        var what = job?.Label ?? $"Downloading {otherWhat}";
        // Only the files this download wrote: new or written since the job started, or since the download elsewhere was first seen.
        var before = job is not null ? Jobs.CurrentSnapshot : _otherDownloadSnapshot;
        bool dirOk = Path.IsPathRooted(ModelsDir) && Directory.Exists(ModelsDir);
        var downloads = dirOk ? Path.Combine(ModelsDir, "downloads") : "";
        bool delete = false;
        if (download)
        {
            long bytes = dirOk ? DownloadMonitor.SizeOf(DownloadMonitor.PartialFilesChanged(downloads, before)) : 0;
            var queued = job is not null && Jobs.QueuedCount > 0
                ? $" The {Jobs.QueuedCount} task{(Jobs.QueuedCount == 1 ? "" : "s")} queued after it still run; Remove takes a download off the queue." : "";
            var elsewhere = job is null ? " It was started outside Gufo Manager (a terminal or another copy); this stops it there too." : "";
            var pick = Shell.AskChoice("Cancel the download", $"Stop \"{what}\"?{elsewhere}{queued}", new[]
            {
                ("Keep what's downloaded", "Downloading it again later carries on from here."),
                ("Delete the part downloaded", !dirOk ? "The models folder isn't set, so there's nothing here to delete."
                    : bytes > 0 ? $"Frees about {Format.Size(bytes)} in {downloads} (only this download's files). This can't be undone." : "Nothing has been saved yet."),
            }, "Stop", "Keep downloading");
            if (pick is null) return;
            delete = pick == 1;
        }
        else if (!Shell.Confirm($"Stop \"{what}\"?", "Cancel")) return;

        delete &= dirOk;
        (int Count, long Freed, List<string> Failed)? result = null;
        async Task DeleteAsync() =>
            result = await Task.Run(() => DownloadMonitor.DeletePartial(DownloadMonitor.PartialFilesChanged(downloads, before)));

        if (job is not null)
        {
            // It ended while the question was open: nothing to stop, and the next job may already be running.
            if (!ReferenceEquals(Jobs.Current, job) || Jobs.CancelCurrent(delete ? DeleteAsync : null) is not { } ended)
            {
                AlreadyEnded(what);
                return;
            }
            await ended;   // the delete ran before the next queued job started
        }
        else
        {
            // The pid was seen before the question; check it is still that same download before killing anything.
            var now = await Task.Run(() => GufoProcesses.List().FirstOrDefault(p => p.Pid == otherPid));
            if (!DownloadMonitor.SameDownload(now, otherPid, otherStart, otherWhat)) { AlreadyEnded(what); return; }
            await GufoProcesses.KillAndWaitAsync(new[] { otherPid });
            if (delete) await DeleteAsync();
        }

        if (!download) { _host.Activity.Record($"Cancelled: {what}"); return; }
        if (delete && result is null)
        {
            // Asked to delete, but the task ended on its own first: say so rather than "kept".
            _host.Activity.Record($"\"{what}\" ended before it could be stopped; nothing was deleted");
            Shell.Info($"\"{what}\" ended before it could be stopped, so nothing was deleted. Cancel a download while it runs to delete its part.", "Cancel the download");
            return;
        }
        if (!delete || result is not { } r) { _host.Activity.Record($"Cancelled: {what}; the part downloaded is kept, and downloading it again carries on from it"); return; }
        var note = r.Failed.Count == 0 ? "" : $"; {r.Failed.Count} file(s) still in use weren't deleted";
        _host.Activity.Record($"Cancelled: {what}; deleted the part downloaded ({r.Count} file(s), {Format.Size(r.Freed)}){note}", problem: r.Failed.Count > 0);
        if (r.Failed.Count > 0) Shell.Error($"{r.Failed.Count} file(s) of this download in {downloads} are still in use and weren't deleted: {string.Join(", ", r.Failed.Take(3))}. Try again once nothing downloads.");
        await RefreshAsync();
    }

    /// <summary>0.63.0: Cancel found the task already over (it finished or failed while the question was open).</summary>
    private void AlreadyEnded(string what)
    {
        _host.Activity.Record($"\"{what}\" finished before it could be stopped; nothing was cancelled or deleted");
        Shell.Info($"\"{what}\" finished before it could be stopped, so nothing was cancelled or deleted.");
    }

    /// <summary>0.63.0: takes a queued download off the queue, before it starts; written to Activity.</summary>
    [RelayCommand]
    private void RemoveQueued(ModelRowViewModel? row)
    {
        if (row is null || Jobs.RemoveQueued(row.Id) == 0) return;
        row.Status = row.Model.Status;
        _host.Activity.Record($"Removed {row.Name} from the download queue");
    }

    /// <summary>Polls download progress (call from the UI timer with a fresh process list).</summary>
    public async Task PollDownloadsAsync(IReadOnlyList<GufoProcess> processes)
    {
        var st = _monitor.Poll(ModelsDir, processes, _sizes);
        // "Elsewhere" means a gufo process none of our jobs started (not "our job isn't a download": our last one may still be exiting).
        // A gufo our job started, or a child of it (if gufo ever fetches through one), is ours.
        bool other = st is not null && !Jobs.IsOwnProcess(st.Pid) && !Jobs.IsOwnProcess(processes.FirstOrDefault(p => p.Pid == st.Pid)?.ParentPid ?? 0);
        SetOtherDownload(other ? st!.Pid : 0, other ? st!.What : "", other ? processes.FirstOrDefault(p => p.Pid == st!.Pid)?.StartedAt : null);
        if (st is null)
        {
            if (_wasDownloading)
            {
                _wasDownloading = false;
                ProgressVisible = false;
                ProgressText = Jobs.IsBusy ? Jobs.StatusText : "Download finished.";
                if (!Jobs.IsBusy) _host.RaiseNotify("Download finished", "A Gufo model download has finished.", page: Pages.Models);
                await RefreshAsync();
                ModelsChanged?.Invoke();
            }
            return;
        }
        _wasDownloading = true;
        bool mine = !other;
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
