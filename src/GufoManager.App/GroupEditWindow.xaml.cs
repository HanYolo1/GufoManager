using System.ComponentModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App;

/// <summary>Redesign: a setup on the Edit group checklist.</summary>
public sealed partial class SetupRow : ObservableObject
{
    public SetupRow(ServerProfile p, bool include, long? bytes, string? group)
    {
        Setup = p;
        _include = include;
        Bytes = bytes;
        Group = group ?? "";
        Name = p.DisplayName;
        Detail = string.Join("  ·  ", new[] { p.NicknameChosen ? p.Name : p.Nickname, bytes is > 0 ? "about " + MemoryPlan.Gb(bytes.Value) : "" }.Where(x => x.Length > 0));
    }
    public ServerProfile Setup { get; }
    public string Name { get; }
    public string Detail { get; }
    public long? Bytes { get; }
    public string Group { get; }
    public Visibility GroupVisibility => Group.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    [ObservableProperty] private bool _include;
}

/// <summary>
/// Redesign: Edit group (and New group, Start empty): a name, a checklist of models by type,
/// and how much GPU memory that takes. Nothing is saved until Save.
/// </summary>
public partial class GroupEditWindow : Window
{
    private readonly List<SetupRow> _rows;
    private readonly long _total;
    private readonly IReadOnlyCollection<ModelGroup> _otherGroups;

    public GroupEditWindow(string heading, string saveText, string name, IReadOnlyList<ServerProfile> setups, ISet<string> included,
        Func<ServerProfile, long?> estimate, long totalGpu, IReadOnlyCollection<ModelGroup> otherGroups, GroupRules rules)
    {
        InitializeComponent();
        Title = heading; Heading.Text = heading; SaveButton.Content = saveText;
        NameBox.Text = name;
        _total = totalGpu;
        _otherGroups = otherGroups;
        _rows = new List<SetupRow>();
        foreach (var g in setups.GroupBy(p => p.Kind).OrderBy(g => g.Key))
        {
            bool first = true;
            foreach (var p in g.OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase))
            {
                var row = new SetupRow(p, included.Contains(p.Id), estimate(p), first ? g.Key.DisplayName() : null);
                first = false;
                row.PropertyChanged += Changed;
                _rows.Add(row);
            }
        }
        Rows.ItemsSource = _rows;
        OnDemandBox.SelectedIndex = (int)rules.OnDemand;
        WhenFullBox.SelectedIndex = (int)rules.WhenFull;
        NoAnswerBox.SelectedIndex = rules.NoAnswer == WhenFull.StopLeastRecentlyUsed ? 0 : 1;
        UpdateRules();
        UpdateFit();
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    public string GroupName => NameBox.Text.Trim();
    public IReadOnlyList<string> Included => _rows.Where(r => r.Include).Select(r => r.Setup.Id).ToList();

    /// <summary>What happens when an app asks for one of its models.</summary>
    public GroupRules Rules => new()
    {
        OnDemand = (OnDemand)Math.Max(0, OnDemandBox.SelectedIndex),
        WhenFull = (WhenFull)Math.Max(0, WhenFullBox.SelectedIndex),
        NoAnswer = NoAnswerBox.SelectedIndex == 1 ? WhenFull.Refuse : WhenFull.StopLeastRecentlyUsed,
    };
    public bool ForNewGroups => ForNewBox.IsChecked == true;

    private void Rules_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e) { if (IsInitialized) UpdateRules(); }

    private void UpdateRules()
    {
        // "Ask me first" answers the first question itself: without an answer it isn't started, whatever the memory.
        NoAnswerRow.Visibility = WhenFullBox.SelectedIndex == (int)WhenFull.Ask && OnDemandBox.SelectedIndex == (int)OnDemand.Start ? Visibility.Visible : Visibility.Collapsed;
        RulesHint.Text = (OnDemandBox.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Content as string ?? "";
    }

    private void Changed(object? sender, PropertyChangedEventArgs e) => UpdateFit();

    private void UpdateFit()
    {
        var on = _rows.Where(r => r.Include).ToList();
        long bytes = on.Sum(r => r.Bytes ?? 0);
        bool unknown = on.Any(r => r.Bytes is null);
        FitBar.Visibility = _total > 0 ? Visibility.Visible : Visibility.Collapsed;
        FitBar.Maximum = Math.Max(1, _total);
        FitBar.Value = Math.Min(bytes, _total);
        if (on.Count == 0) FitText.Text = "Tick the models this group may use.";
        else if (_total <= 0) FitText.Text = $"{on.Count} ticked{(bytes > 0 ? $", about {MemoryPlan.Gb(bytes)}" : "")}.";
        else
        {
            var big = on.Where(r => r.Bytes is > 0).OrderByDescending(r => r.Bytes).FirstOrDefault();
            FitText.Text = bytes <= _total
                ? $"{(unknown ? "At least " : "About ")}{MemoryPlan.Gb(bytes)} of {MemoryPlan.Gb(_total)} GPU memory: fits."
                : $"About {MemoryPlan.Gb(bytes)} of {MemoryPlan.Gb(_total)} GPU memory: too much to run all at once." +
                  (big is not null ? $" Untick or pick a smaller model than {big.Name} ({MemoryPlan.Gb(big.Bytes!.Value)})." : "");
        }
        FitText.Foreground = _total > 0 && bytes > _total ? (System.Windows.Media.Brush)FindResource("SystemFillColorCriticalBrush") : (System.Windows.Media.Brush)FindResource("TextFillColorPrimaryBrush");
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string? problem = ModelGroups.NameProblem(GroupName, _otherGroups);
        Problem.Text = problem ?? "";
        Problem.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
        if (problem is not null) { NameBox.Focus(); return; }
        DialogResult = true;
    }
}
