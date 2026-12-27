using System.Collections.ObjectModel;
using GufoManager.Core.Servers;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Models;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>One choice in a row's drop-down: what it shows and the value it saves.</summary>
public sealed record OwnChoice(string Text, string Value)
{
    public override string ToString() => Text;
}

/// <summary>One sampler field of a row: empty means the engine's default.</summary>
public sealed partial class SamplerField : ObservableObject
{
    private readonly Action _changed;
    public SamplerField(string option, string label, double? value, Action changed)
    {
        Option = option; Label = label; _changed = changed;
        _text = value is { } v ? v.ToString(CultureInfo.InvariantCulture) : "";
    }
    public string Option { get; }
    public string Label { get; }
    [ObservableProperty] private string _text;
    [ObservableProperty] private bool _invalid;
    public double? Value => double.TryParse(Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d >= 0 ? d : null;
    partial void OnTextChanged(string value) { Invalid = value.Trim().Length > 0 && Value is null; _changed(); }
}

/// <summary>
/// 0.41.0: one of the user's own models on the Bring your own model view: what its file says, and what goes with it
/// (engine, speed-up, drafter, vision part, samplers). Every change is saved at once and applies at a server's next start.
/// </summary>
public sealed partial class OwnModelRowViewModel : ObservableObject, ILibraryRow
{
    private readonly Action _save;
    private bool _loading = true;

    public OwnModelRowViewModel(OwnModel model, GgufInfo? info, IReadOnlyList<OwnChoice> engines, IReadOnlyList<FoundGguf> drafters, Action save, string? gufoProblem = null)
    {
        Model = model; Info = info; _save = save; GufoProblem = gufoProblem;
        EngineChoices = engines;
        _engine = engines.FirstOrDefault(e => e.Value == (model.Engine ?? "")) ?? engines[0];
        _name = model.Name;
        SpeedUpChoices = new List<OwnChoice>
        {
            new("Off", OwnModels.Off),
            new(info?.HasMtp == false ? "MTP (this file has no MTP block)" : "MTP (built into the file)", OwnModels.Mtp),
            new("DFlash2 (a drafter file)", OwnModels.DFlash2),
        };
        _speedUp = SpeedUpChoices.FirstOrDefault(c => c.Value == model.SpeedUp) ?? SpeedUpChoices[0];
        FillDrafters(drafters);
        Samplers = OwnModels.SamplerFields
            .Select(f => new SamplerField(f.Option, f.Label, model.Sampling.TryGetValue(f.Option, out var v) ? v : null, SamplersChanged))
            .ToList();
        _loading = false;
    }

    public OwnModel Model { get; }
    public GgufInfo? Info { get; }

    [ObservableProperty] private string _name;
    /// <summary>0.59.2: its nickname (for the file), shown beside the file name; empty when it has none.</summary>
    [ObservableProperty] private string _nickname = "";
    partial void OnNameChanged(string value) { if (value.Trim().Length > 0) { Model.Name = value.Trim(); Save(); } }

    public string SpokenName => Model.Name.Replace("_", "__", StringComparison.Ordinal);
    public string FileName => Path.GetFileName(Model.Path);

    // ---- its row in the library
    public string LibraryName => Name;
    public string LibraryKind => "Your model";
    private long? _bytes;
    public long LibraryBytes => _bytes ??= Core.Servers.GgufFiles.AllParts(Model.Path).Sum(f => { try { return new FileInfo(f).Length; } catch (IOException) { return 0L; } });
    public string EngineName => Engine.Text;
    [ObservableProperty] private string _measured = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(UnusedVisible))] private string _unused = "";
    public bool UnusedVisible => Unused.Length > 0 && UsedBy.Length == 0;
    public string LibraryFacts => FileMissing ? "The file isn't there any more" : string.Join(" · ", new[] { LibraryKind, Info?.Quant ?? "", LibraryBytes > 0 ? Format.Size(LibraryBytes) : "" }.Where(s => s.Length > 0));
    /// <summary>Gufo refused it before and doesn't any more.</summary>
    public bool CanMoveToGufo { get; init; }
    /// <summary>The engine it came from, while that's still set up: "Move back" in its menu.</summary>
    public OwnChoice? CameFrom => OnGufo && Model.MovedFrom is { Length: > 0 } from ? EngineChoices.FirstOrDefault(e => e.Value == from) : null;
    public bool CanMoveBack => CameFrom is not null;
    public string MoveBackText => $"Move back to {CameFrom?.Text}...";

    public bool FileMissing => !File.Exists(Model.Path);

    /// <summary>"qwen4exp · 41 layers · 256 experts · Q8_0 · 60.9 GB · up to 1,048,576 tokens".</summary>
    public string Facts
    {
        get
        {
            if (FileMissing) return "The file isn't there any more: " + Model.Path;
            if (Info is null) return "Couldn't read the file's header.";
            var parts = new List<string> { Model.Shape.Length > 0 ? Model.Shape : Info.Shape };
            if (LibraryBytes > 0) parts.Add(Format.Size(LibraryBytes));
            if (Info.ContextLength > 0) parts.Add($"up to {Info.ContextLength:N0} tokens");
            parts.Add(Info.HasMtp ? "has an MTP block" : "no MTP block");
            return string.Join(" · ", parts.Where(p => p.Length > 0));
        }
    }

    // ---- engine
    public IReadOnlyList<OwnChoice> EngineChoices { get; }
    [ObservableProperty] private OwnChoice _engine;
    partial void OnEngineChanged(OwnChoice value)
    {
        Model.Engine = value.Value.Length == 0 ? null : value.Value;
        OnPropertyChanged(nameof(EngineNote)); OnPropertyChanged(nameof(OnGufo)); OnPropertyChanged(nameof(EngineName)); OnPropertyChanged(nameof(ShowGufoProblem));
        Save();
    }
    public bool OnGufo => Model.Engine is null;

    /// <summary>Why Gufo won't run this file (a changed chat template), or null; shown while the engine is Gufo.</summary>
    public string? GufoProblem { get; }
    public bool ShowGufoProblem => GufoProblem is not null && OnGufo;
    public string GufoProblemText => GufoProblem + (EngineChoices.Count > 1 ? " Choose it as the engine above." : " Add it in Settings > Other engines, then choose it above.");
    public string EngineNote => OnGufo
        ? "New servers for it run on Gufo."
        : "New servers for it run on " + Engine.Text + ". It ignores the speed-up below (llama.cpp doesn't draft with MTP or DFlash2); the samplers and vision part still apply.";

    // ---- speed-up
    public IReadOnlyList<OwnChoice> SpeedUpChoices { get; }
    [ObservableProperty] private OwnChoice _speedUp;
    partial void OnSpeedUpChanged(OwnChoice value)
    {
        Model.SpeedUp = value.Value;
        // Choosing DFlash2 takes the first drafter that fits, so it works without a second pick.
        if (value.Value == OwnModels.DFlash2 && Drafter is null && DrafterChoices.Count > 0) Drafter = DrafterChoices[0];
        OnPropertyChanged(nameof(ShowDrafter)); OnPropertyChanged(nameof(SpeedUpNote));
        Save();
    }
    public bool ShowDrafter => Model.SpeedUp == OwnModels.DFlash2;

    public ObservableCollection<OwnChoice> DrafterChoices { get; } = new();
    [ObservableProperty] private OwnChoice? _drafter;
    partial void OnDrafterChanged(OwnChoice? value)
    {
        if (value is null) return;
        Model.Drafter = value.Value;
        OnPropertyChanged(nameof(SpeedUpNote));
        Save();
    }

    /// <summary>The drafters that fit this model (same width), plus the one it already uses.</summary>
    public void FillDrafters(IReadOnlyList<FoundGguf> drafters)
    {
        var keep = _loading;
        _loading = true;
        DrafterChoices.Clear();
        foreach (var d in drafters.Where(d => Info is null || OwnModels.DrafterFits(Info, d.Info)))
            DrafterChoices.Add(new OwnChoice($"{d.FileName} ({Path.GetFileName(Path.GetDirectoryName(d.Path))})", d.Path));
        if (Model.Drafter.Length > 0 && DrafterChoices.All(c => !string.Equals(c.Value, Model.Drafter, StringComparison.OrdinalIgnoreCase)))
            DrafterChoices.Add(new OwnChoice(Path.GetFileName(Model.Drafter), Model.Drafter));
        Drafter = DrafterChoices.FirstOrDefault(c => string.Equals(c.Value, Model.Drafter, StringComparison.OrdinalIgnoreCase));
        if (Drafter is null && DrafterChoices.Count > 0 && Model.SpeedUp == OwnModels.DFlash2) { Drafter = DrafterChoices[0]; Model.Drafter = Drafter.Value; }
        _loading = keep;
        OnPropertyChanged(nameof(SpeedUpNote));
    }

    public string SpeedUpNote => Model.SpeedUp switch
    {
        OwnModels.Mtp when Info?.HasMtp == false => "This file has no MTP block, so Gufo can't draft with it. Choose Off or a DFlash2 drafter.",
        OwnModels.Mtp => "Gufo drafts from the MTP block inside the file. Measure it with Benchmarks on the server.",
        OwnModels.DFlash2 when DrafterChoices.Count == 0 => "No DFlash2 drafter for this model's shape was found. Pick one with Browse...; Gufo's own drafters are in its models folder.",
        OwnModels.DFlash2 when !File.Exists(Model.Drafter) => "The drafter file isn't there; the server runs without a speed-up.",
        OwnModels.DFlash2 => "Gufo drafts with this file. A drafter made for the base model often works for a fine-tune of it, at a lower acceptance rate.",
        _ => "No speculative decoding.",
    };

    // ---- vision part
    public string MmprojName => Model.Mmproj.Length == 0 ? "None" : Path.GetFileName(Model.Mmproj);
    public void SetMmproj(string path) { Model.Mmproj = path; OnPropertyChanged(nameof(MmprojName)); Save(); }

    // ---- samplers
    public IReadOnlyList<SamplerField> Samplers { get; }
    public string SamplerSource => Info is { Sampling.Count: > 0 } ? "Filled from the file's own recommendation; change or clear any." : "The file recommends none. Type the values from the model's page, or leave them empty for the engine's defaults.";
    private void SamplersChanged()
    {
        if (_loading) return;
        Model.Sampling = Samplers.Where(s => s.Value is not null).ToDictionary(s => s.Option, s => s.Value!.Value);
        Save();
    }

    // ---- servers that use it
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(UnusedVisible))] private string _usedBy = "";

    private void Save() { if (!_loading) _save(); }
}

/// <summary>A model found by "Find models on this PC", not added yet.</summary>
public sealed partial class FoundModelRowViewModel : ObservableObject
{
    public FoundModelRowViewModel(FoundGguf found, bool added, string? gufoProblem = null) { Found = found; _added = added; GufoProblem = gufoProblem; }
    /// <summary>Why Gufo won't run it, or null.</summary>
    public string? GufoProblem { get; }
    public FoundGguf Found { get; }
    public string FileName => Found.FileName;
    /// <summary>For screen readers: WPF drops a single underscore ("Q8_0" would read "Q80").</summary>
    public string SpokenName => FileName.Replace("_", "__", StringComparison.Ordinal);
    /// <summary>Its folder; 0.60.0: for the Hugging Face cache, the model's name there ("Hugging Face: unsloth/...").</summary>
    public string Folder => OwnModels.HfRepo(Found.Path) is { } repo ? "Hugging Face: " + repo : Path.GetDirectoryName(Found.Path) ?? "";
    public string Facts => string.Join(" · ", new[] { Found.Info.Shape, Found.Info.Quant, Format.Size(Found.Bytes), Found.Info.HasMtp ? "has an MTP block" : "" }.Where(s => s.Length > 0));
    [ObservableProperty] private bool _added;
}

public sealed partial class ModelsViewModel
{
    public bool ShowOwn { get => View == ModelsView.Experimental; set { if (value) View = ModelsView.Experimental; } }

    public ObservableCollection<OwnModelRowViewModel> OwnRows { get; } = new();
    public ObservableCollection<FoundModelRowViewModel> FoundRows { get; } = new();
    public bool HasOwnRows => OwnRows.Count > 0;
    public bool HasFoundRows => FoundRows.Count > 0;
    /// <summary>0.60.0: the folders the user added to look in (Add a folder...).</summary>
    public ObservableCollection<string> AddedFolders { get; } = new();
    public bool HasAddedFolders => AddedFolders.Count > 0;
    [ObservableProperty] private string _findStatus = "";
    [ObservableProperty] private bool _finding;

    public string OwnIntro =>
        "Run GGUF models that aren't in Gufo's catalog: a fine-tune, another quant, a model you got for LM Studio. Gufo Manager " +
        "reads each file's header to see what it is, and keeps what goes with it: the engine, a speed-up (the file's own MTP block " +
        "or a DFlash2 drafter of the same shape), the vision part and sampler settings. Servers made from it use these at every start. " +
        "These are your models: not provided, supported or quality-checked by Gufo, and left out of Gufo bug reports.";

    /// <summary>Set by the main view model: adds a server for one of the user's own models and opens its settings.</summary>
    public Action<OwnModel>? AddOwnServerFor { get; set; }

    private IReadOnlyList<FoundGguf> _drafters = Array.Empty<FoundGguf>();
    private bool _draftersRead;

    private IReadOnlyList<OwnChoice> EngineChoiceList() =>
        new[] { new OwnChoice("Gufo", "") }.Concat(_host.Settings.Engines.Select(e => new OwnChoice(e.Name, e.Id))).ToList();

    private static GgufInfo? TryRead(string path)
    {
        try { return File.Exists(path) ? GgufHeader.Read(path) : null; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Rebuilds the rows from Settings (and reads the drafters in Gufo's models folder and the GGUF folder once).</summary>
    public async Task RefreshOwnAsync()
    {
        if (!_draftersRead)
        {
            _draftersRead = true;
            var folders = new[] { _host.Settings.ModelsDir, _host.Settings.GgufDir }.Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d)).ToList();
            _drafters = (await Task.Run(() => OwnModels.Scan(folders))).Drafters;
        }
        ShowAddedFolders();
        var engines = EngineChoiceList();
        var infos = await Task.Run(() => _host.Settings.OwnModels.ToDictionary(m => m.Id, m => TryRead(m.Path)));
        var known = await Task.Run(() => OwnModels.KnownTemplates(_host.Settings.GufoExe));
        OwnRows.Clear();
        var could = new List<OwnModel>();
        foreach (var m in _host.Settings.OwnModels)
        {
            var info = infos.GetValueOrDefault(m.Id);
            var problem = info is null ? null : OwnModels.GufoTemplateProblem(info, known);
            // Without its header, or Gufo's list, nothing can be said about it.
            bool move = info is not null && known.Count > 0 && OwnModels.NoteGufoVerdict(m, problem);
            if (move && !m.ToldGufoRuns) { m.ToldGufoRuns = true; could.Add(m); }
            OwnRows.Add(new OwnModelRowViewModel(m, info, engines, _drafters, () => _host.Save(), problem) { CanMoveToGufo = move });
        }
        if (could.Count > 0)
        {
            _host.Save();
            _host.RaiseNotify("Gufo can run your model now", $"{string.Join(", ", could.Select(m => m.Name))}: moving to Gufo is on the Models page. Nothing changes until you do.", page: Pages.Models);
        }
        ShowNicknames();
        RefreshOwnUsedBy();
        foreach (var f in FoundRows) f.Added = _host.Settings.OwnModels.Any(m => string.Equals(m.Path, f.Found.Path, StringComparison.OrdinalIgnoreCase));
        OnPropertyChanged(nameof(HasOwnRows));
        FillLibrary();
    }

    /// <summary>"In groups: Coding" on each row.</summary>
    public void RefreshOwnUsedBy()
    {
        foreach (var r in OwnRows) r.UsedBy = ModelBrowse.InGroups(_host.Settings, p => p.OwnModel == r.Model.Id);
    }

    private void ShowAddedFolders()
    {
        AddedFolders.Clear();
        foreach (var f in _host.Settings.ModelFolders) AddedFolders.Add(f);
        OnPropertyChanged(nameof(HasAddedFolders));
    }

    // A test copy uses its own Home, never the real LM Studio or Hugging Face folders.
    private IReadOnlyList<string> OwnSearchFolders() =>
        OwnModels.SearchFolders(_host.Settings.GgufDir, Core.Mcp.McpClientConfig.Home, _host.Settings.HfHome, _host.Settings.ModelFolders);

    /// <summary>"the GGUF folder (C:\llm\gguf), LM Studio's folder, the Hugging Face cache and D:\models".</summary>
    private string DescribeFolders(IReadOnlyList<string> folders)
    {
        var home = Core.Mcp.McpClientConfig.Home;
        var hf = new[] { _host.Settings.HfHome.Length > 0 ? Path.Combine(_host.Settings.HfHome, "hub") : "", Path.Combine(home, ".cache", "huggingface", "hub") };
        string Name(string f) =>
            OwnModels.Inside(f, Path.Combine(home, ".lmstudio")) ? "LM Studio's folder"
            : hf.Any(h => h.Length > 0 && OwnModels.Inside(f, h) && OwnModels.Inside(h, f)) ? "the Hugging Face cache"
            : f;
        var names = folders.Select(Name).ToList();
        return names.Count <= 1 ? string.Concat(names) : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
    }

    /// <summary>"Add a folder...": one more folder to look in, kept in Settings, then a search.</summary>
    [RelayCommand]
    private async Task AddOwnFolderAsync()
    {
        if (Shell.PickFolder("A folder with GGUF models (folders inside it are searched too)", _host.Settings.GgufDir) is not { } dir) return;
        if (OwnSearchFolders().FirstOrDefault(f => OwnModels.Inside(dir, f)) is { } covered)
            FindStatus = $"{dir} is already searched (it's in {DescribeFolders(new[] { covered })}).";
        else
        {
            _host.Settings.ModelFolders.Add(dir);
            _host.Save();
            _host.Activity.Record($"Models: added {dir} to the folders Find models on this PC looks in");
            ShowAddedFolders();
        }
        await FindOwnModelsAsync();
    }

    /// <summary>Stops looking in a folder the user added. Models already on the list stay; files aren't touched.</summary>
    [RelayCommand]
    private async Task RemoveOwnFolderAsync(string? dir)
    {
        if (dir is null || _host.Settings.ModelFolders.RemoveAll(f => string.Equals(f, dir, StringComparison.OrdinalIgnoreCase)) == 0) return;
        _host.Save();
        _host.Activity.Record($"Models: stopped looking in {dir} (models already on your list stay; no files were changed)");
        ShowAddedFolders();
        if (FoundRows.Count > 0) await FindOwnModelsAsync();
    }

    private CancellationTokenSource? _findCts;

    /// <summary>0.65.1: stops "Find models on this PC"; what it found so far isn't shown.</summary>
    [RelayCommand] private void CancelFind() => _findCts?.Cancel();

    /// <summary>Looks through the GGUF folder, LM Studio's folder, the Hugging Face cache and added folders for GGUF models.</summary>
    [RelayCommand]
    private async Task FindOwnModelsAsync()
    {
        if (Finding) return;
        Finding = true;
        using var cts = new CancellationTokenSource();
        _findCts = cts;
        var folders = OwnSearchFolders();
        FindStatus = folders.Count == 0 ? "No folder to look in: set the GGUF folder in Settings, add a folder, or add a file." : "Looking in " + DescribeFolders(folders) + "...";
        try
        {
            if (folders.Count == 0) return;
            var looking = FindStatus;
            int count = 0;
            var tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            tick.Tick += (_, _) => { if (count > 0) FindStatus = $"{looking} {count} GGUF file{(count == 1 ? "" : "s")} so far"; };
            tick.Start();
            GgufScan scan;
            try { scan = await Task.Run(() => OwnModels.Scan(folders, progress: n => Volatile.Write(ref count, n), ct: cts.Token)); }
            catch (OperationCanceledException) { FindStatus = "Cancelled; nothing was changed."; return; }
            finally { tick.Stop(); }
            var known = await Task.Run(() => OwnModels.KnownTemplates(_host.Settings.GufoExe));
            if (scan.Drafters.Count > 0) _drafters = _drafters.Concat(scan.Drafters).DistinctBy(d => d.Path, StringComparer.OrdinalIgnoreCase).ToList();
            FoundRows.Clear();
            foreach (var f in scan.Models.OrderBy(f => f.FileName, StringComparer.OrdinalIgnoreCase))
                FoundRows.Add(new FoundModelRowViewModel(f, _host.Settings.OwnModels.Any(m => string.Equals(m.Path, f.Path, StringComparison.OrdinalIgnoreCase)),
                    OwnModels.GufoTemplateProblem(f.Info, known)));
            FindStatus = (scan.Models.Count == 0 ? "No GGUF models found" : $"Found {scan.Models.Count} GGUF model{(scan.Models.Count == 1 ? "" : "s")}")
                + $" in {DescribeFolders(folders)}."
                + (scan.Unreadable.Count > 0 ? $" {scan.Unreadable.Count} file{(scan.Unreadable.Count == 1 ? "" : "s")} couldn't be read (incomplete downloads?)." : "");
            foreach (var r in OwnRows) r.FillDrafters(_drafters);
        }
        finally { _findCts = null; Finding = false; OnPropertyChanged(nameof(HasFoundRows)); }
    }

    [RelayCommand]
    private async Task AddFoundModelAsync(FoundModelRowViewModel? row)
    {
        if (row is null || row.Added) return;
        await AddOwnAsync(row.Found);
        row.Added = true;
    }

    /// <summary>"Add a file...": a GGUF anywhere on disk (any part of a split model).</summary>
    [RelayCommand]
    private async Task AddOwnFileAsync()
    {
        var f = Shell.PickFile("Add a GGUF model (any part of a split model)", "GGUF model (*.gguf)|*.gguf", _host.Settings.GgufDir);
        if (f is null) return;
        var path = Core.Servers.GgufFiles.Resolve(f).Model;
        GgufInfo info;
        try { info = await Task.Run(() => GgufHeader.Read(path)); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        { Shell.Error($"Couldn't read {Path.GetFileName(path)}: {e.Message}"); return; }
        if (OwnModels.IsDrafter(info)) { Shell.Info($"{Path.GetFileName(path)} is a DFlash2 drafter, not a model to run. Add the model it drafts for, then choose this file as its drafter."); return; }
        if (_host.Settings.OwnModels.FirstOrDefault(m => string.Equals(m.Path, path, StringComparison.OrdinalIgnoreCase)) is { } had)
        { Shell.Info($"{Path.GetFileName(path)} is already on the list as {had.Name}."); return; }
        await AddOwnAsync(new FoundGguf(path, info, Core.Servers.GgufFiles.AllParts(path).Sum(p => new FileInfo(p).Length)));
    }

    private async Task AddOwnAsync(FoundGguf f)
    {
        var m = OwnModels.FromFile(f, _host.Settings.OwnModels);
        // Gufo won't run it (a changed chat template): start it on the first other engine, when there is one.
        if (OwnModels.GufoTemplateProblem(f.Info, OwnModels.KnownTemplates(_host.Settings.GufoExe)) is not null && _host.Settings.Engines.FirstOrDefault() is { } e)
            m.Engine = e.Id;
        // A DFlash2 drafter of the same shape, when the file has no MTP block of its own.
        if (!f.Info.HasMtp && _drafters.FirstOrDefault(d => OwnModels.DrafterFits(f.Info, d.Info)) is { } d)
        { m.SpeedUp = OwnModels.DFlash2; m.Drafter = d.Path; }
        _host.Settings.OwnModels.Add(m);
        _host.Save();
        _host.Activity.Record($"Added your own model {m.Name} ({f.FileName})");
        await RefreshOwnAsync();
    }

    [RelayCommand]
    private void AddOwnServer(OwnModelRowViewModel? row)
    {
        if (row is null) return;
        if (row.FileMissing) { Shell.Info($"{row.FileName} isn't there any more. Remove it from the list, or put the file back."); return; }
        AddOwnServerFor?.Invoke(row.Model);
        RefreshOwnUsedBy();
    }

    [RelayCommand]
    private void BrowseDrafter(OwnModelRowViewModel? row)
    {
        if (row is null) return;
        var f = Shell.PickFile("Choose a DFlash2 drafter (GGUF)", "GGUF drafter (*.gguf)|*.gguf", Directory.Exists(_host.Settings.ModelsDir) ? _host.Settings.ModelsDir : null);
        if (f is null) return;
        var info = TryRead(f);
        if (info is null || !OwnModels.IsDrafter(info)) { Shell.Info($"{Path.GetFileName(f)} isn't a DFlash2 drafter."); return; }
        if (row.Info is { } mi && !OwnModels.DrafterFits(mi, info)
            && !Shell.Confirm($"{Path.GetFileName(f)} was made for a model of another shape (width {info.EmbeddingLength:N0}; this model is {mi.EmbeddingLength:N0}). Gufo may not load it, or it may draft nothing useful. Use it anyway?"))
            return;
        _drafters = _drafters.Append(new FoundGguf(f, info, new FileInfo(f).Length)).DistinctBy(d => d.Path, StringComparer.OrdinalIgnoreCase).ToList();
        row.Model.Drafter = f;
        row.FillDrafters(_drafters.Where(d => string.Equals(d.Path, f, StringComparison.OrdinalIgnoreCase) || row.Info is null || OwnModels.DrafterFits(row.Info, d.Info)).ToList());
        _host.Save();
    }

    [RelayCommand]
    private void BrowseMmproj(OwnModelRowViewModel? row)
    {
        if (row is null) return;
        var f = Shell.PickFile("Choose the vision part (mmproj GGUF)", "GGUF vision part (*.gguf)|*.gguf", Path.GetDirectoryName(row.Model.Path));
        if (f is not null) row.SetMmproj(f);
    }

    [RelayCommand] private void ClearMmproj(OwnModelRowViewModel? row) => row?.SetMmproj("");

    [RelayCommand]
    private void RenameOwn(OwnModelRowViewModel? row) { if (row is not null) _host.AskNickname(row.Model.Path, row.FileName); }

    /// <summary>0.59.2: copies the nicknames onto the rows (installed and your own).</summary>
    private void ShowNicknames()
    {
        foreach (var r in Rows) r.Nickname = Core.Settings.ModelNicknames.For(_host.Settings, r.Id) ?? "";
        foreach (var r in OwnRows) r.Nickname = Core.Settings.ModelNicknames.For(_host.Settings, r.Model.Path) ?? "";
    }

    [RelayCommand]
    private void RenameModel(ModelRowViewModel? row) { if (row is not null) _host.AskNickname(row.Id, row.Name); }

    [RelayCommand]
    private void OpenOwnFolder(OwnModelRowViewModel? row)
    {
        if (row is not null && Path.GetDirectoryName(row.Model.Path) is { } d && Directory.Exists(d)) Shell.OpenFolder(d);
    }

    /// <summary>Takes it off the list; the files stay where they are. Servers that use it keep running the file without its extras.</summary>
    [RelayCommand]
    private async Task RemoveOwnAsync(OwnModelRowViewModel? row)
    {
        if (row is null) return;
        var users = _host.Settings.Servers.Where(p => p.OwnModel == row.Model.Id).ToList();
        var msg = $"Take {row.Model.Name} off the list? Its files stay where they are."
                  + (users.Count > 0 ? $" {string.Join(", ", users.Select(u => u.Name))} keep{(users.Count == 1 ? "s" : "")} running the file, without its speed-up, vision part and sampler settings." : "");
        if (!Shell.Confirm(msg)) return;
        foreach (var u in users) u.OwnModel = null;
        _host.Settings.OwnModels.Remove(row.Model);
        _host.Save();
        await RefreshOwnAsync();
    }

    /// <summary>Its engine, speed-up, vision part and samplers.</summary>
    [RelayCommand] private void OpenOwnSettings() => View = ModelsView.Experimental;

    /// <summary>Get models: what isn't in Gufo's catalog.</summary>
    [RelayCommand]
    private async Task LookOnThisPcAsync() { View = ModelsView.Experimental; await FindOwnModelsAsync(); }

    /// <summary>Moves a model Gufo refused before from its other engine to Gufo, after asking; Undo moves it back.</summary>
    [RelayCommand]
    private async Task MoveToGufoAsync(OwnModelRowViewModel? row)
    {
        if (row is not { CanMoveToGufo: true } || row.Model.Engine is not { } engine) return;
        var m = row.Model;
        var setups = _host.Settings.Servers.Where(p => p.OwnModel == m.Id && p.Engine == engine).Select(p => (Of: p, p.ExtraArgs)).ToList();
        if (StopFirst(setups.Select(s => s.Of), "Move to Gufo")) return;
        var from = row.EngineName;
        if (!Shell.Confirm($"Run {m.Name} on Gufo instead of {from}?" + (row.Measured.Length > 0 ? $"\n\nOn {from} it measured {row.Measured} here. Measure it again on Gufo (Monitor, Speed) to compare." : "") +
                (setups.Any(s => s.ExtraArgs.Length > 0) ? $"\n\nIts extra options are for {from}, so they're removed." : "") + $"\n\nGufo takes this file now, but it hasn't loaded it yet. If it doesn't start, move it back: Undo, or its menu.", "Move to Gufo")) return;
        m.Engine = null; m.MovedFrom = engine;
        foreach (var (p, _) in setups) { p.Engine = null; p.ExtraArgs = ""; }
        await MovedAsync($"Moved {m.Name} from {from} to Gufo");
        UndoBar.Instance.Offer($"{m.Name} runs on Gufo from its next start.", () =>
        {
            m.Engine = engine; m.MovedFrom = null;
            // Options written since then stay.
            foreach (var (p, extra) in setups) { p.Engine = engine; if (p.ExtraArgs.Length == 0) p.ExtraArgs = extra; }
            _ = MovedAsync($"Moved {m.Name} back to {from}");
        });
    }

    /// <summary>Set by the main view model: whether a server runs.</summary>
    public Func<ServerProfile, bool>? Runs { get; set; }

    private bool StopFirst(IEnumerable<ServerProfile> setups, string title)
    {
        if (setups.FirstOrDefault(p => Runs?.Invoke(p) == true) is not { } busy) return false;
        Shell.Info($"Stop {busy.DisplayName} first, then move it.", title);
        return true;
    }

    private async Task MovedAsync(string what)
    {
        _host.Save();
        _host.Activity.Record(what);
        await RefreshOwnAsync();
        ModelsChanged?.Invoke();
    }

    /// <summary>Back to the engine it ran on before "Move to Gufo".</summary>
    [RelayCommand]
    private async Task MoveBackAsync(OwnModelRowViewModel? row)
    {
        if (row?.CameFrom is not { } to) return;
        var m = row.Model;
        var setups = _host.Settings.Servers.Where(p => p.OwnModel == m.Id && p.Engine is null).ToList();
        if (StopFirst(setups, "Move back") || !Shell.Confirm($"Run {m.Name} on {to.Text} again instead of Gufo? Extra options it had there have to be written again.", "Move back")) return;
        m.Engine = to.Value; m.MovedFrom = null;
        foreach (var p in setups) p.Engine = to.Value;
        await MovedAsync($"Moved {m.Name} back to {to.Text}");
    }
}
