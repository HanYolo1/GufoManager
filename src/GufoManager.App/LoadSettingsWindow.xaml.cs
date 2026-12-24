using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.App;

/// <summary>A folder in the file that isn't used here (not on this PC, or Gufo's own), and the one used instead.</summary>
public sealed partial class MoveFolderRow(MoveFolder folder) : ObservableObject
{
    public MoveFolder Folder { get; } = folder;
    public string Name => Folder.Name;
    public string FromText => $"The other PC used {Folder.FromFile}";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(UsedText))] private string _used = folder.Here;
    public string UsedText => Used.Length > 0 ? Used : Name == "Prompt cache folder" ? "beside the models folder" : "not set";
    /// <summary>What a screen reader says for the row (not the class name).</summary>
    public override string ToString() => $"{Name}: {UsedText}";
}

/// <summary>A model the other PC had: ticked to download after loading.</summary>
public sealed partial class MoveModelRow(MoveModel model, bool isChecked) : ObservableObject
{
    public MoveModel Model { get; } = model;
    public string PartsText => Model.Parts.Count > 0 ? " + " + string.Join(", ", Model.Parts.Select(ModelParts.Describe)) : "";
    public string SizeText => Model.Bytes > 0 ? Format.Size(Model.Bytes) : "";
    [ObservableProperty] private bool _isChecked = isChecked;
    /// <summary>The checkbox's name for screen readers: the model and its size.</summary>
    public string SpokenName => SizeText.Length > 0 ? $"{Model.Id}, {SizeText}" : Model.Id;
    public override string ToString() => SpokenName;
}

/// <summary>
/// 0.42.0, "Moving to a new PC": what loading a saved settings file does here, before it's done. Folders that aren't
/// on this PC, and Gufo's folder, keep this PC's own (or one the user picks), the user's own models are looked for again, and the other
/// PC's models can be ticked to download. "What changes" stays closed; the rest shows only when it has something.
/// </summary>
public partial class LoadSettingsWindow : Window
{
    private readonly AppSettings _current;
    private readonly ModelCatalog? _catalog;
    private readonly List<MoveFolderRow> _folders;
    private List<MoveModelRow> _models = new();

    /// <summary>The settings to load, with this PC's folders and the own models found again.</summary>
    public AppSettings Imported { get; }

    /// <summary>The models ticked to download, when the user chose "Load settings".</summary>
    public IReadOnlyList<MoveModel> ToDownload { get; private set; } = Array.Empty<MoveModel>();

    /// <summary>True when the file would change nothing here: no settings, no models to get, nothing to do by hand.</summary>
    public bool NothingToDo { get; private set; }

    private readonly IReadOnlyList<string> _extra;

    /// <param name="extra">To-do lines from the file's other parts (connected apps) and notes about parts skipped.</param>
    public LoadSettingsWindow(AppSettings current, AppSettings imported, string fileName, ModelCatalog? catalog, IReadOnlyList<string>? extra = null)
    {
        InitializeComponent();
        _extra = extra ?? Array.Empty<string>();
        MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 40);
        _current = current; _catalog = catalog; Imported = imported;
        From.Text = imported.Move is { } m
            ? $"{fileName}. {m.Describe()}."
            : $"{fileName}. This file has no list of models (it was saved by Gufo Manager 0.41 or older), so only the settings are loaded.";

        _folders = SettingsMove.KeptFolders(current, imported, Directory.Exists).Select(f => new MoveFolderRow(f)).ToList();
        foreach (var f in _folders) SettingsMove.SetFolder(imported, f.Name, f.Used);
        Folders.ItemsSource = _folders;
        FoldersBox.Visibility = _folders.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
        NothingToDo = Changes.Items.Count == 0 && _folders.Count == 0 && _models.Count == 0 && Later.Items.Count == 0;
    }

    /// <summary>Works out again what changes, which models to get and what's left by hand (after a folder change).</summary>
    private void Refresh()
    {
        SettingsMove.Relink(Imported, new[] { Imported.GgufDir, Imported.ModelsDir }, File.Exists, SettingsMove.FindFile);
        var later = SettingsMove.StillMissing(Imported, File.Exists).Concat(_extra).ToList();
        Later.ItemsSource = later;
        LaterBox.Visibility = later.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var changes = SettingsTransfer.Differences(_current, Imported);
        Changes.ItemsSource = changes;
        ChangesBox.Header = changes.Count == 0 ? "No settings change" : changes.Count == 1 ? "What changes (1)" : $"What changes ({changes.Count})";
        ChangesBox.IsEnabled = changes.Count > 0;

        var ticked = _models.Where(r => r.IsChecked).Select(r => r.Model.Id).ToHashSet();
        bool first = _models.Count == 0;
        var get = SettingsMove.ModelsToGet(Imported.Move, InstalledManifest.Load(Imported.ModelsDir), _catalog);
        _models = get.Select(g => new MoveModelRow(g, g.CanGet && (first || ticked.Contains(g.Id)))).ToList();
        // Ticked by default, unless they don't all fit on the drive: then none, and the line below says why.
        if (first && DiskSpace.FreeBytes(Imported.ModelsDir) is { } free && _models.Where(r => r.IsChecked).Sum(r => r.Model.Bytes) + DiskSpace.Margin > free)
            foreach (var r in _models) r.IsChecked = false;
        foreach (var r in _models) r.PropertyChanged += (_, _) => UpdateTotal();
        Models.ItemsSource = _models;
        ModelsBox.Visibility = _models.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ModelsTitle.Text = _models.Count == 1 ? "A model the other PC had" : $"Models the other PC had ({_models.Count})";
        ModelsHint.Text = "Ticked ones download one at a time after loading; you can keep using Gufo Manager meanwhile.";
        UpdateTotal();
    }

    private void UpdateTotal()
    {
        var ticked = _models.Where(r => r.IsChecked).ToList();
        long bytes = ticked.Sum(r => r.Model.Bytes);
        var free = DiskSpace.FreeBytes(Imported.ModelsDir);
        var drive = DiskSpace.DriveOf(Imported.ModelsDir);
        var room = free is { } f ? $" {drive} has {Format.Size(f)} free." : "";
        ModelsTotal.Text = ticked.Count == 0
            ? "Nothing ticked: you can download them later on the Models page." + room
            : $"Ticked: {ticked.Count} ({Format.Size(bytes)})." + room +
              (free is { } f2 && bytes + DiskSpace.Margin > f2 ? " That's more than there's room for: untick some." : "");
        // The download size is on the button itself, so nobody starts a big download without seeing it.
        LoadButton.Content = ticked.Count == 0 ? "Load settings" : $"Load and download {Format.Size(bytes)}";
    }

    private void ChangeFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not MoveFolderRow row) return;
        if (Shell.PickFolder($"The {row.Name.ToLowerInvariant()} on this PC", row.Used.Length > 0 ? row.Used : null) is not { } dir) return;
        if (row.Name == "Gufo folder" && !File.Exists(Path.Combine(dir, "gufo.exe")))
        {
            Shell.Error($"There's no gufo.exe in {dir}. Pick the folder Gufo is installed in.");
            return;
        }
        row.Used = dir;
        SettingsMove.SetFolder(Imported, row.Name, dir);
        Refresh();
    }

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        ToDownload = _models.Where(r => r.IsChecked && r.Model.CanGet).Select(r => r.Model).ToList();
        DialogResult = true;
    }
}
