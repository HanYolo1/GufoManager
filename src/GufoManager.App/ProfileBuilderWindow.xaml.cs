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
    public UseBox(ProfileUse use) { Use = use; Name = ProfilePicker.UseName(use); Hint = ProfilePicker.UseHint(use); }
    public ProfileUse Use { get; }
    public string Name { get; }
    public string Hint { get; }
    [ObservableProperty] private bool _on;
}

/// <summary>A model in a need's list ("Share the chat model" has none).</summary>
public sealed record PickChoice(RunnableModel? Model, string Label)
{
    public override string ToString() => Label;
}

/// <summary>A need with the model picked for it.</summary>
public sealed partial class NeedRow : ObservableObject
{
    public NeedRow(BuilderNeed need, Func<RunnableModel, long> bytesOf, Func<RunnableModel, string> measured)
    {
        Need = need;
        Label = need.Label;
        var list = new List<PickChoice>();
        if (need.Shares) list.Add(new PickChoice(null, "Share the chat model"));
        foreach (var m in need.Choices)
        {
            var size = bytesOf(m) is > 0 and var b ? $"  ·  {MemoryPlan.Gb(b)}" : "";
            // Measured on this PC, where it was (speed and quality checks are for text models)
            var score = need.Kind == ServerKind.Llm && measured(m) is { Length: > 0 } t ? $"  ·  {t}" : "";
            list.Add(new PickChoice(m, m.Display + (need.Kind == ServerKind.Llm && ProfilePicker.IsCoder(m) ? "  ·  coding model" : "") + size + score));
        }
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

/// <summary>
/// Redesign: New profile > Help me pick. Uses (Chatting, Coding, Voice, Documents, Images), a suggested installed model
/// for each need, the memory that takes and an editable name. Create saves the profile; nothing starts or downloads.
/// </summary>
public partial class ProfileBuilderWindow : Window
{
    private readonly IReadOnlyList<RunnableModel> _installed;
    private readonly Func<RunnableModel, long> _bytesOf;
    private readonly Func<RunnableModel, string> _measured;
    private readonly Func<RunnableModel, double?>? _score;
    private readonly long _total, _free;
    private readonly IReadOnlyCollection<string> _names;
    private readonly ObservableCollection<NeedRow> _needs = new();
    private readonly List<UseBox> _uses;
    private bool _nameEdited, _settingName;

    public ProfileBuilderWindow(IReadOnlyList<RunnableModel> installed, Func<RunnableModel, long> bytesOf, long totalGpu, long freeGpu, IReadOnlyCollection<string> names,
                                Func<RunnableModel, string>? measured = null, Func<RunnableModel, double?>? score = null)
    {
        InitializeComponent();
        _installed = installed; _bytesOf = bytesOf; _measured = measured ?? (_ => ""); _score = score; _total = totalGpu; _free = freeGpu; _names = names;
        _uses = Enum.GetValues<ProfileUse>().Select(u => new UseBox(u)).ToList();
        foreach (var u in _uses) u.PropertyChanged += (_, _) => Rebuild();
        UseBoxes.ItemsSource = _uses;
        NeedRows.ItemsSource = _needs;
        Rebuild();
    }

    public string ProfileName => NameBox.Text.Trim();
    public IReadOnlyList<ProfileUse> Uses => _uses.Where(u => u.On).Select(u => u.Use).ToList();
    /// <summary>The models picked, once each.</summary>
    public IReadOnlyList<RunnableModel> Picked => _needs.Select(n => n.Picked?.Model).OfType<RunnableModel>().Distinct().ToList();
    /// <summary>Set when the user chose Get one: the kind to show on the Models page.</summary>
    public ServerKind? GetKind { get; private set; }

    private void Rebuild()
    {
        var uses = Uses;
        // Keep what the user picked for a need that stays
        var kept = _needs.ToDictionary(n => n.Need.Id, n => n.Picked?.Model);
        foreach (var n in _needs) n.PropertyChanged -= NeedChanged;
        _needs.Clear();
        foreach (var need in ProfilePicker.Needs(uses, _installed, _free, _bytesOf, _score))
        {
            var row = new NeedRow(need, _bytesOf, _measured);
            if (kept.TryGetValue(need.Id, out var m) && row.Choices.FirstOrDefault(c => c.Model == m) is { } c) row.Picked = c;
            row.PropertyChanged += NeedChanged;
            _needs.Add(row);
        }
        NoUses.Visibility = uses.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!_nameEdited)
        {
            _settingName = true;
            NameBox.Text = Unique(ProfilePicker.NameFor(uses));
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
        var picked = Picked;
        long bytes = picked.Sum(_bytesOf);
        FitBar.Visibility = _total > 0 && picked.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        FitBar.Maximum = Math.Max(1, _total);
        FitBar.Value = Math.Min(bytes, _total);
        if (picked.Count == 0) { FitText.Text = ""; return; }
        if (_total <= 0) { FitText.Text = $"About {MemoryPlan.Gb(bytes)} in all."; return; }
        var big = picked.MaxBy(_bytesOf)!;
        FitText.Text = bytes <= _total
            ? $"About {MemoryPlan.Gb(bytes)} of {MemoryPlan.Gb(_total)} GPU memory: fits."
            : $"About {MemoryPlan.Gb(bytes)} of {MemoryPlan.Gb(_total)} GPU memory: too much to run together. Try a smaller model than {big.Display}" +
              (_needs.Any(n => n.Need.Shares) ? ", or share the chat model for coding." : ".");
        FitText.Foreground = bytes > _total ? (System.Windows.Media.Brush)FindResource("SystemFillColorCriticalBrush") : (System.Windows.Media.Brush)FindResource("TextFillColorPrimaryBrush");
    }

    private void GetOne_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not NeedRow row) return;
        GetKind = row.Need.Kind;
        DialogResult = false;
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        string? problem = Uses.Count == 0 ? "Tick what it's for."
            : Picked.Count == 0 ? "None of these has an installed model yet. Get one first."
            : ProfileName.Length == 0 ? "Give it a name."
            : _names.Contains(ProfileName, StringComparer.OrdinalIgnoreCase) ? $"There's already a profile called \"{ProfileName}\"." : null;
        Problem.Text = problem ?? "";
        Problem.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
        if (problem is null) DialogResult = true;
    }
}
