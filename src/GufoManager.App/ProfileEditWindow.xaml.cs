using System.ComponentModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App;

/// <summary>A context size choice.</summary>
public sealed record ContextChoice(int Tokens, string Label);

/// <summary>Redesign: a setup on the Edit profile checklist, with the context the profile runs it at.</summary>
public sealed partial class SetupRow : ObservableObject
{
    public SetupRow(ServerProfile p, bool include, int context, long? bytes, string? group)
    {
        Setup = p;
        _include = include;
        Bytes = bytes;
        Group = group ?? "";
        Name = p.Name;
        Detail = string.Join("  ·  ", new[] { p.Nickname, bytes is > 0 ? "about " + MemoryPlan.Gb(bytes.Value) : "" }.Where(x => x.Length > 0));
        if (p.Kind == ServerKind.Llm)
        {
            var own = new ContextChoice(0, p.Context > 0 ? $"Its own ({Display.ContextShort(p.Context)})" : "Its own");
            Contexts = new[] { own }.Concat(new[] { 16384, 32768, 65536, 131072, 262144 }.Append(context).Where(c => c > 0 && c != p.Context).Distinct().OrderBy(c => c)
                .Select(c => new ContextChoice(c, Display.ContextShort(c) + " context"))).ToList();
            _context = Contexts.FirstOrDefault(c => c.Tokens == context) ?? own;
        }
        else { Contexts = Array.Empty<ContextChoice>(); _context = new ContextChoice(0, ""); }
    }
    public ServerProfile Setup { get; }
    public string Name { get; }
    public string Detail { get; }
    public long? Bytes { get; }
    public string Group { get; }
    public Visibility GroupVisibility => Group.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public IReadOnlyList<ContextChoice> Contexts { get; }
    public Visibility ContextVisibility => Contexts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    [ObservableProperty] private bool _include;
    [ObservableProperty] private ContextChoice _context;
}

/// <summary>
/// Redesign: Edit profile (and New profile, Start empty): a name, a checklist of setups by type with a context each,
/// and how much GPU memory that takes. Nothing is saved until Save.
/// </summary>
public partial class ProfileEditWindow : Window
{
    private readonly List<SetupRow> _rows;
    private readonly long _total;
    private readonly IReadOnlyCollection<string> _otherNames;

    public ProfileEditWindow(string heading, string saveText, string name, IReadOnlyList<ServerProfile> setups, ISet<string> included,
        IReadOnlyDictionary<string, int> context, Func<ServerProfile, long?> estimate, long totalGpu, IReadOnlyCollection<string> otherNames)
    {
        InitializeComponent();
        Title = heading; Heading.Text = heading; SaveButton.Content = saveText;
        NameBox.Text = name;
        _total = totalGpu;
        _otherNames = otherNames;
        _rows = new List<SetupRow>();
        foreach (var g in setups.GroupBy(p => p.Kind).OrderBy(g => g.Key))
        {
            bool first = true;
            foreach (var p in g.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var row = new SetupRow(p, included.Contains(p.Id), context.GetValueOrDefault(p.Id), estimate(p), first ? g.Key.DisplayName() : null);
                first = false;
                row.PropertyChanged += Changed;
                _rows.Add(row);
            }
        }
        Rows.ItemsSource = _rows;
        UpdateFit();
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    public string ProfileName => NameBox.Text.Trim();
    public IReadOnlyList<string> Included => _rows.Where(r => r.Include).Select(r => r.Setup.Id).ToList();
    public Dictionary<string, int> Contexts => _rows.Where(r => r.Include && r.Context.Tokens > 0).ToDictionary(r => r.Setup.Id, r => r.Context.Tokens);

    private void Changed(object? sender, PropertyChangedEventArgs e) => UpdateFit();

    private void UpdateFit()
    {
        var on = _rows.Where(r => r.Include).ToList();
        long bytes = on.Sum(r => r.Bytes ?? 0);
        bool unknown = on.Any(r => r.Bytes is null);
        FitBar.Visibility = _total > 0 ? Visibility.Visible : Visibility.Collapsed;
        FitBar.Maximum = Math.Max(1, _total);
        FitBar.Value = Math.Min(bytes, _total);
        if (on.Count == 0) FitText.Text = "Nothing ticked: switching to it stops everything Gufo Manager runs.";
        else if (_total <= 0) FitText.Text = $"{on.Count} ticked{(bytes > 0 ? $", about {MemoryPlan.Gb(bytes)}" : "")}.";
        else
        {
            var big = on.Where(r => r.Bytes is > 0).OrderByDescending(r => r.Bytes).FirstOrDefault();
            FitText.Text = bytes <= _total
                ? $"{(unknown ? "At least " : "About ")}{MemoryPlan.Gb(bytes)} of {MemoryPlan.Gb(_total)} GPU memory: fits."
                : $"About {MemoryPlan.Gb(bytes)} of {MemoryPlan.Gb(_total)} GPU memory: too much to run together." +
                  (big is not null ? $" Untick or pick a smaller model than {big.Name} ({MemoryPlan.Gb(big.Bytes!.Value)})." : "");
        }
        FitText.Foreground = _total > 0 && bytes > _total ? (System.Windows.Media.Brush)FindResource("SystemFillColorCriticalBrush") : (System.Windows.Media.Brush)FindResource("TextFillColorPrimaryBrush");
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string? problem = ProfileName.Length == 0 ? "Give it a name."
            : _otherNames.Contains(ProfileName, StringComparer.OrdinalIgnoreCase) ? $"There's already a profile called \"{ProfileName}\"." : null;
        Problem.Text = problem ?? "";
        Problem.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
        if (problem is not null) { NameBox.Focus(); return; }
        DialogResult = true;
    }
}
