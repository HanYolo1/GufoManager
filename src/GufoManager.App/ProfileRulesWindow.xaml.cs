using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.Core.Servers;

namespace GufoManager.App;

/// <summary>0.53.0: one editable rule (a copy; nothing is saved until Save).</summary>
public sealed partial class RuleRow : ObservableObject
{
    public static readonly string[] WhenChoices = { "At a time", "On battery", "When plugged in" };
    public static readonly string[] DayChoices = { "every day", "on weekdays", "at weekends" };

    public RuleRow(ProfileRule r, IReadOnlyList<TaskProfile> profiles)
    {
        Id = r.Id;
        Profiles = profiles;
        _profile = profiles.FirstOrDefault(p => p.Id == r.ProfileId) ?? profiles.FirstOrDefault();
        _whenIndex = (int)r.When;
        _from = r.From; _to = r.To;
        _daysIndex = r.Days.Count == 5 ? 1 : r.Days.Count == 2 ? 2 : 0;
        _switchOnItsOwn = r.SwitchOnItsOwn;
        _enabled = r.Enabled;
    }

    public string Id { get; }
    public IReadOnlyList<string> WhenChoicesList { get; } = WhenChoices;
    public IReadOnlyList<string> DayChoicesList { get; } = DayChoices;
    public IReadOnlyList<TaskProfile> Profiles { get; }
    [ObservableProperty] private TaskProfile? _profile;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsTime))] private int _whenIndex;
    [ObservableProperty] private string _from;
    [ObservableProperty] private string _to;
    [ObservableProperty] private int _daysIndex;
    [ObservableProperty] private bool _switchOnItsOwn;
    [ObservableProperty] private bool _enabled;
    public bool IsTime => WhenIndex == 0;
    public override string ToString() => $"Rule for {Profile?.Name ?? "no profile"}, {ProfileRules.Describe(ToRule())}";

    public ProfileRule ToRule() => new()
    {
        Id = Id, ProfileId = Profile?.Id ?? "", When = (RuleWhen)WhenIndex, From = From.Trim(), To = To.Trim(),
        Days = DaysIndex switch { 1 => ProfileRules.Weekdays.ToList(), 2 => new List<DayOfWeek> { DayOfWeek.Saturday, DayOfWeek.Sunday }, _ => new List<DayOfWeek>() },
        SwitchOnItsOwn = SwitchOnItsOwn, Enabled = Enabled,
    };
}

public partial class ProfileRulesWindow : Window
{
    private readonly ObservableCollection<RuleRow> _rows;
    private readonly IReadOnlyList<TaskProfile> _profiles;

    /// <summary>The rules after Save (null when cancelled).</summary>
    public List<ProfileRule>? Result { get; private set; }

    public ProfileRulesWindow(IReadOnlyList<ProfileRule> rules, IReadOnlyList<TaskProfile> profiles)
    {
        InitializeComponent();
        _profiles = profiles;
        _rows = new ObservableCollection<RuleRow>(rules.Select(r => new RuleRow(r, profiles)));
        Rows.ItemsSource = _rows;
        _rows.CollectionChanged += (_, _) => Empty.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Add_Click(object sender, RoutedEventArgs e) =>
        _rows.Add(new RuleRow(new ProfileRule { ProfileId = _profiles.FirstOrDefault()?.Id ?? "", Days = ProfileRules.Weekdays.ToList() }, _profiles));

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is RuleRow r) _rows.Remove(r);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var rules = _rows.Select(r => r.ToRule()).ToList();
        string? problem = rules.Select((r, i) =>
                r.ProfileId.Length == 0 ? $"Rule {i + 1}: choose a profile."
                : r.When == RuleWhen.Time && (!ProfileRules.TryTime(r.From, out var f) || !ProfileRules.TryTime(r.To, out var t)) ? $"Rule {i + 1}: write the times as hours:minutes, like 9:00 or 18:30."
                : r.When == RuleWhen.Time && ProfileRules.TryTime(r.From, out var f2) && ProfileRules.TryTime(r.To, out var t2) && f2 == t2 ? $"Rule {i + 1}: \"from\" and \"to\" are the same time."
                : null)
            .FirstOrDefault(p => p is not null);
        if (problem is not null)
        {
            Problem.Text = problem;
            Problem.Visibility = Visibility.Visible;
            return;
        }
        Result = rules;
        DialogResult = true;
    }
}
