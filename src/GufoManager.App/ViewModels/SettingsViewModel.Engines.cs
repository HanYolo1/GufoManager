using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;

namespace GufoManager.App.ViewModels;

/// <summary>One registered engine on the Settings page; each change is saved at once.</summary>
public sealed partial class EngineRow : ObservableObject
{
    private readonly Action _save;
    public EngineDef Def { get; }

    public EngineRow(EngineDef def, Action save) { Def = def; _save = save; }

    public string Name { get => Def.Name; set { if (Def.Name == value) return; Def.Name = value.Trim(); Changed(); } }
    public string Exe { get => Def.Exe; set { if (Def.Exe == value) return; Def.Exe = value.Trim().Trim('"'); Changed(); } }
    public string Args { get => Def.Args; set { if (Def.Args == value) return; Def.Args = value.Trim(); Changed(); } }
    public string ApiPath { get => Def.ApiPath; set { if (Def.ApiPath == value) return; Def.ApiPath = value.Trim().Length == 0 ? "/v1" : "/" + value.Trim().Trim('/'); Changed(); } }

    /// <summary>What stops it from running, or what it is ("llama.cpp's own server...").</summary>
    public string Status => Engines.Problem(Def) ?? Engines.Preset(Def.Preset)?.Help ?? "Ready.";
    public bool HasProblem => Engines.Problem(Def) is not null;

    private void Changed()
    {
        _save();
        foreach (var n in new[] { nameof(Name), nameof(Exe), nameof(Args), nameof(ApiPath), nameof(Status), nameof(HasProblem) }) OnPropertyChanged(n);
    }

    [RelayCommand]
    private void BrowseExe()
    {
        var start = File.Exists(Def.Exe) ? Path.GetDirectoryName(Def.Exe) : null;
        if (Shell.PickFile($"Choose {Def.Name}'s program", "Program (*.exe)|*.exe", start) is { } f) Exe = f;
    }
}

/// <summary>
/// 0.36.0: Settings > Other engines: the programs (llama.cpp, Lemonade, a custom command) that can run servers
/// besides Gufo. Gufo Manager never downloads or installs one; the user points to a program already on the PC.
/// </summary>
public sealed partial class SettingsViewModel
{
    public ObservableCollection<EngineRow> EngineRows { get; } = new();
    public IReadOnlyList<EnginePreset> EnginePresets => Engines.Presets;
    [ObservableProperty] private EnginePreset _selectedPreset = Engines.Presets[0];
    /// <summary>The section is open (opened from the Server page's "Add a server" menu).</summary>
    [ObservableProperty] private bool _enginesOpen;

    /// <summary>Raised after an engine was added, changed or removed, so server cards and menus follow.</summary>
    public event Action? EnginesChanged;

    public void LoadEngines()
    {
        EngineRows.Clear();
        foreach (var e in _host.Settings.Engines) EngineRows.Add(new EngineRow(e, SaveEngines));
    }

    private void SaveEngines()
    {
        _host.Save();
        EnginesChanged?.Invoke();
    }

    public void ShowEngines() { LoadEngines(); EnginesOpen = true; }

    /// <summary>Adds an engine from the chosen preset: asks for its program first (nothing is downloaded).</summary>
    [RelayCommand]
    private void AddEngine()
    {
        var preset = SelectedPreset;
        var title = preset.ExeName.Length > 0 ? $"Choose {preset.ExeName} ({preset.Name})" : "Choose the engine's program";
        if (Shell.PickFile(title, "Program (*.exe)|*.exe", null) is not { } exe) return;
        var name = preset.Id == "custom" ? Path.GetFileNameWithoutExtension(exe) : preset.Name;
        var existing = _host.Settings.Engines;
        if (existing.Any(e => e.Name == name)) name += $" {existing.Count(e => e.Name.StartsWith(name, StringComparison.Ordinal)) + 1}";
        var def = new EngineDef
        {
            Id = Engines.NewId(name, existing),
            Name = name,
            Exe = exe,
            Args = preset.Args,
            ApiPath = preset.ApiPath,
            Preset = preset.Id,
        };
        existing.Add(def);
        EngineRows.Add(new EngineRow(def, SaveEngines));
        _host.Activity.Record($"Registered the engine {def.Name} ({def.Exe})");
        SaveEngines();
        if (Engines.Problem(def) is { } problem) Shell.Info($"{def.Name} was added, but it can't run yet: {problem}");
    }

    [RelayCommand]
    private void RemoveEngine(EngineRow? row)
    {
        if (row is null) return;
        var users = _host.Settings.Servers.Where(p => p.Engine == row.Def.Id).Select(p => p.Name).ToList();
        var question = users.Count == 0
            ? $"Remove {row.Def.Name}? Only Gufo Manager's entry goes; the program stays where it is."
            : $"Remove {row.Def.Name}? {string.Join(", ", users)} {(users.Count == 1 ? "uses" : "use")} it and can't start until you pick another engine in {(users.Count == 1 ? "its" : "their")} settings. " +
              "The program itself stays where it is.";
        if (!UndoBar.Instance.Proceed(question, "Remove an engine")) return;
        int at = _host.Settings.Engines.IndexOf(row.Def), rowAt = EngineRows.IndexOf(row);
        _host.Settings.Engines.Remove(row.Def);
        EngineRows.Remove(row);
        SaveEngines();
        UndoBar.Instance.Offer($"Removed the engine {row.Def.Name} (the program stays where it is).", () =>
        {
            if (!_host.Settings.Engines.Contains(row.Def)) _host.Settings.Engines.Insert(Math.Clamp(at, 0, _host.Settings.Engines.Count), row.Def);
            if (!EngineRows.Contains(row)) EngineRows.Insert(Math.Clamp(rowAt, 0, EngineRows.Count), row);
            SaveEngines();
        });
    }
}
