using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App;

/// <summary>A use ticked in Help me pick.</summary>
public sealed partial class UseBox : ObservableObject
{
    public UseBox(GroupUse use) { Use = use; Name = GroupPicker.UseName(use); Hint = GroupPicker.UseHint(use); }
    public GroupUse Use { get; }
    public string Name { get; }
    public string Hint { get; }
    [ObservableProperty] private bool _on;
}

/// <summary>A model in a need's list ("Share the chat model" and "Leave out" have none).</summary>
public sealed record PickChoice(RunnableModel? Model, string Label)
{
    public override string ToString() => Label;
}

/// <summary>A need with the model picked for it.</summary>
public sealed partial class NeedRow : ObservableObject
{
    public NeedRow(BuilderNeed need, Func<RunnableModel, long> bytesOf, Func<RunnableModel, string> measured, IReadOnlyCollection<RunnableModel> downloadable)
    {
        Need = need;
        Label = need.Label;
        var list = new List<PickChoice>();
        if (need.Shares) list.Add(new PickChoice(null, "Share the chat model"));
        foreach (var m in need.Choices)
        {
            if (downloadable.Contains(m))
            {
                list.Add(new PickChoice(m, m.Display + "  ·  download" + (m.Bytes > 0 ? $", {Format.Size(m.Bytes)}" : "")));
                continue;
            }
            var size = bytesOf(m) is > 0 and var b ? $"  ·  {MemoryPlan.Gb(b)}" : "";
            // Measured on this PC, where it was (speed and quality checks are for text models)
            var score = need.Kind == ServerKind.Llm && measured(m) is { Length: > 0 } t ? $"  ·  {t}" : "";
            list.Add(new PickChoice(m, m.Display + (need.Kind == ServerKind.Llm && GroupPicker.IsCoder(m) ? "  ·  coding model" : "") + size + score));
        }
        // A download is never the only choice
        if (!need.Shares && need.Choices.Any(downloadable.Contains)) list.Add(new PickChoice(null, "Leave out"));
        Choices = list;
        _picked = list.FirstOrDefault(c => c.Model == need.Suggested) ?? list.FirstOrDefault();
    }
    public BuilderNeed Need { get; }
    /// <summary>Why this was suggested (the ranking), for the list's tooltip.</summary>
    public string Why => Need.Why.Length > 0 ? "Suggested: " + Need.Why : "";
    public string Label { get; }
    public IReadOnlyList<PickChoice> Choices { get; }
    public bool HasChoices => Choices.Any(c => c.Model is not null);
    public Visibility PickVisibility => HasChoices ? Visibility.Visible : Visibility.Collapsed;
    public Visibility GetVisibility => HasChoices ? Visibility.Collapsed : Visibility.Visible;
    [ObservableProperty] private PickChoice? _picked;
}

/// <summary>Opens the builder for a starter group: needs you have no model for get one to download.</summary>
/// <param name="Use">The starter picked: its uses are ticked at first, and it gives the name. Null: none ticked.</param>
/// <param name="Downloadable">Catalog models that aren't installed.</param>
/// <param name="FreeDisk">Free space on the models drive, or null when it can't be read.</param>
/// <param name="FirstRun">The first start's step: "Skip" in place of Cancel.</param>
public sealed record StarterOptions(GroupUse? Use, IReadOnlyList<RunnableModel> Downloadable, long? FreeDisk, string Drive, bool FirstRun = false);

/// <summary>
/// Redesign: New group > Help me pick. Uses (Chatting, Coding, Voice, Documents, Images), a suggested installed model
/// for each need, the memory that takes and an editable name. Create saves the group; nothing starts or downloads.
/// With <see cref="StarterOptions"/> it makes a starter group: the same, but it also suggests models to download, says how
/// much that is, and the button then says "Create and download".
/// </summary>
public partial class GroupBuilderWindow : Window
{
    private readonly IReadOnlyList<RunnableModel> _installed;
    private readonly Func<RunnableModel, long> _bytesOf;
    private readonly Func<RunnableModel, string> _measured;
    private readonly Func<RunnableModel, double?>? _score;
    private readonly long _total, _free;
    private readonly IReadOnlyCollection<string> _names;
    private readonly ObservableCollection<NeedRow> _needs = new();
    private readonly List<UseBox> _uses;
    private readonly StarterOptions? _starter;
    private bool _nameEdited, _settingName;

    public GroupBuilderWindow(IReadOnlyList<RunnableModel> installed, Func<RunnableModel, long> bytesOf, long totalGpu, long freeGpu, IReadOnlyCollection<string> names,
                                Func<RunnableModel, string>? measured = null, Func<RunnableModel, double?>? score = null, StarterOptions? starter = null)
    {
        InitializeComponent();
        _starter = starter;
        _installed = installed; _bytesOf = bytesOf; _measured = measured ?? (_ => ""); _score = score; _total = totalGpu; _free = freeGpu; _names = names;
        if (starter is not null)
        {
            Title = Heading.Text = starter.FirstRun ? "What will you use Gufo for?" : "Starter group";
            Intro.Text = "Gufo Manager suggests your own models where they fit, and one to download where you have none. Change any of them. " +
                         "Nothing downloads until you press Create" + (starter.FirstRun ? "; New group on the Run page has this again later." : ".");
            if (starter.FirstRun) CancelButton.Content = "Skip";
        }
        _uses = Enum.GetValues<GroupUse>().Select(u => new UseBox(u) { On = starter?.Use is { } use && StarterGroups.UsesOf(use).Contains(u) }).ToList();
        foreach (var u in _uses) u.PropertyChanged += (_, _) => Rebuild();
        UseBoxes.ItemsSource = _uses;
        NeedRows.ItemsSource = _needs;
        Rebuild();
    }

    public string GroupName => NameBox.Text.Trim();
    public IReadOnlyList<GroupUse> Uses => _uses.Where(u => u.On).Select(u => u.Use).ToList();
    /// <summary>The models picked, once each.</summary>
    public IReadOnlyList<RunnableModel> Picked => _needs.Select(n => n.Picked?.Model).OfType<RunnableModel>().Distinct().ToList();
    /// <summary>The picked models that have to be downloaded first.</summary>
    public IReadOnlyList<RunnableModel> Downloads => _starter is null ? Array.Empty<RunnableModel>() : Picked.Where(_starter.Downloadable.Contains).ToList();
    /// <summary>Set when the user chose Get one: the kind to show on the Models page.</summary>
    public ServerKind? GetKind { get; private set; }

    private void Rebuild()
    {
        var uses = Uses;
        // Keep what the user picked for a need that stays
        var kept = _needs.ToDictionary(n => n.Need.Id, n => n.Picked?.Model);
        foreach (var n in _needs) n.PropertyChanged -= NeedChanged;
        _needs.Clear();
        foreach (var need in _starter is { } st ? StarterGroups.Needs(uses, _installed, st.Downloadable, _free, _bytesOf, _score)
                                          : GroupPicker.Needs(uses, _installed, _free, _bytesOf, _score))
        {
            var row = new NeedRow(need, _bytesOf, _measured, _starter?.Downloadable ?? Array.Empty<RunnableModel>());
            if (kept.TryGetValue(need.Id, out var m) && row.Choices.FirstOrDefault(c => c.Model == m) is { } c) row.Picked = c;
            row.PropertyChanged += NeedChanged;
            _needs.Add(row);
        }
        NoUses.Visibility = uses.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!_nameEdited)
        {
            _settingName = true;
            NameBox.Text = Unique(_starter?.Use is { } use && uses.SequenceEqual(StarterGroups.UsesOf(use)) ? GroupPicker.UseName(use) : GroupPicker.NameFor(uses));
            _settingName = false;
        }
        UpdateFit();
    }

    private string Unique(string name)
    {
        if (!_names.Contains(name, StringComparer.OrdinalIgnoreCase)) return name;
        for (int i = 2; ; i++) if (!_names.Contains($"{name} {i}", StringComparer.OrdinalIgnoreCase)) return $"{name} {i}";
    }

    private void NeedChanged(object? sender, PropertyChangedEventArgs e) => UpdateFit();
    private void Name_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e) { if (!_settingName) _nameEdited = true; }

    private void UpdateFit()
    {
        UpdateDownloads();
        var picked = Picked;
        long bytes = picked.Sum(_bytesOf);
        FitBar.Visibility = _total > 0 && picked.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        FitBar.Maximum = Math.Max(1, _total);
        FitBar.Value = Math.Min(bytes, _total);
        if (picked.Count == 0) { FitText.Text = ""; return; }
        if (_total <= 0) { FitText.Text = $"About {MemoryPlan.Gb(bytes)} GPU memory in all."; return; }
        var big = picked.MaxBy(_bytesOf)!;
        FitText.Text = bytes <= _total
            ? $"About {MemoryPlan.Gb(bytes)} of {MemoryPlan.Gb(_total)} GPU memory: fits."
            : $"About {MemoryPlan.Gb(bytes)} of {MemoryPlan.Gb(_total)} GPU memory: too much to run all at once. Try a smaller model than {big.Display}" +
              (_needs.Any(n => n.Need.Shares) ? ", or share the chat model for coding." : ".");
        FitText.Foreground = bytes > _total ? (System.Windows.Media.Brush)FindResource("SystemFillColorCriticalBrush") : (System.Windows.Media.Brush)FindResource("TextFillColorPrimaryBrush");
    }

    private void UpdateDownloads()
    {
        var get = Downloads;
        CreateButton.Content = get.Count > 0 ? "Create and download" : "Create";
        DownloadText.Visibility = get.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (get.Count == 0) return;
        long bytes = get.Sum(m => m.Bytes);
        DownloadText.Text = $"Downloads {(get.Count == 1 ? "1 model" : $"{get.Count} models, one at a time")}" +
                            (bytes > 0 ? $": {(get.Any(m => m.Bytes <= 0) ? "at least" : "about")} {Format.Size(bytes)}" : "; Gufo doesn't say how large") +
                            (_starter!.FreeDisk is { } free ? $" ({_starter.Drive} has {Format.Size(free)} free)." : ".");
    }

    /// <summary>Why the downloads can't go ahead (no room for them), or null.</summary>
    private string? DiskProblem() =>
        _starter?.FreeDisk is { } free && Downloads is { Count: > 0 } get && get.Sum(m => m.Bytes) + DiskSpace.Margin > free
            ? $"There isn't room on {_starter.Drive} for these downloads (plus 1 GB to spare). Leave one out, or free some space first." : null;

    private void GetOne_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not NeedRow row) return;
        GetKind = row.Need.Kind;
        DialogResult = false;
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        string? problem = Uses.Count == 0 ? "Tick what it's for."
            : Picked.Count == 0 ? (_starter is null ? "None of these has an installed model yet. Get one first." : "Pick at least one model.")
            : GroupName.Length == 0 ? "Give it a name."
            : _names.Contains(GroupName, StringComparer.OrdinalIgnoreCase) ? $"There's already a group called \"{GroupName}\"." : DiskProblem();
        Problem.Text = problem ?? "";
        Problem.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
        if (problem is null) DialogResult = true;
    }
}
