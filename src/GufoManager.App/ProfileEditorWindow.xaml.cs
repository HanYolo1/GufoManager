using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App;

/// <summary>0.62.0: a server you have, ticked to be in the new profile.</summary>
public sealed partial class HaveRow : ObservableObject
{
    public HaveRow(ServerProfile p, bool include)
    {
        Profile = p;
        _include = include;
        Label = $"{p.Name}  ·  {p.Model.Split('\\', '/').Last()}  ·  port {p.Port}" + (p.Kind == ServerKind.Llm && p.Context > 0 ? $"  ·  {Display.ContextShort(p.Context)} context" : "");
    }
    public ServerProfile Profile { get; }
    public string Label { get; }
    [ObservableProperty] private bool _include;
}

/// <summary>A context size choice.</summary>
public sealed record ContextChoice(int Tokens, string Label);

/// <summary>0.62.0: a new server: its kind, the model (yours, or a suggestion to download) and, for text, its context.</summary>
public sealed partial class NewRow : ObservableObject
{
    public NewRow(ServerKind kind, IReadOnlyList<ModelOption> options, ModelOption model, int context)
    {
        Kind = kind;
        Options = options.Contains(model) ? options : options.Prepend(model).ToList();
        _model = model;
        var sizes = new[] { 32768, 65536, 131072, 262144 }.Append(context).Where(c => c > 0).Distinct().OrderBy(c => c);
        Contexts = sizes.Select(c => new ContextChoice(c, Display.ContextShort(c) + " context")).ToList();
        _context = Contexts.FirstOrDefault(c => c.Tokens == context) ?? Contexts.First(c => c.Tokens == 32768);
    }
    public ServerKind Kind { get; }
    public string KindName => Kind.DisplayName();
    public bool IsText => Kind == ServerKind.Llm;
    public IReadOnlyList<ModelOption> Options { get; }
    public IReadOnlyList<ContextChoice> Contexts { get; }
    [ObservableProperty] private ModelOption _model;
    [ObservableProperty] private ContextChoice _context;
    public NewServer ToServer() => new(Kind, Model, IsText ? Context.Tokens : 0);
}

/// <summary>A kind of server that can be added: one you have models for.</summary>
public sealed record KindChoice(ServerKind Kind, string Label);

/// <summary>
/// 0.62.0: making a task profile from the servers and models you have (New profile..., and the starter profiles'
/// preview, where each suggested model can be swapped for one of yours). Nothing is saved until Create profile.
/// </summary>
public partial class ProfileEditorWindow : Window
{
    private readonly ObservableCollection<HaveRow> _have;
    private readonly ObservableCollection<NewRow> _new;
    private readonly IReadOnlyList<ModelOption> _options;
    private readonly IReadOnlyCollection<string> _names;
    private readonly long? _freeDisk;

    public string ProfileName => NameBox.Text.Trim();
    public IReadOnlyList<ServerProfile> Included => _have.Where(h => h.Include).Select(h => h.Profile).ToList();
    public IReadOnlyList<NewServer> Added => _new.Select(n => n.ToServer()).ToList();

    /// <param name="servers">Servers you have; those in <paramref name="tick"/> start ticked.</param>
    /// <param name="options">Models you have, every kind (a starter's suggestions to download come in <paramref name="add"/>).</param>
    /// <param name="names">Names of the profiles you have (a new name must differ).</param>
    public ProfileEditorWindow(string heading, string? intro, string name, IReadOnlyList<ServerProfile> servers, IReadOnlyCollection<ServerProfile> tick,
        IReadOnlyList<ModelOption> options, IReadOnlyList<NewServer> add, IReadOnlyList<string> notes, IReadOnlyCollection<string> names, long? freeDisk)
    {
        InitializeComponent();
        Title = heading;
        Heading.Text = heading;
        if (intro is not null) Intro.Text = intro;
        NameBox.Text = name;
        _options = options;
        _names = names;
        _freeDisk = freeDisk;
        if (notes.Count > 0) { Notes.Text = string.Join("\n", notes); Notes.Visibility = Visibility.Visible; }
        _have = new ObservableCollection<HaveRow>(servers.Select(s => new HaveRow(s, tick.Contains(s))));
        HaveRows.ItemsSource = _have;
        HaveSection.Visibility = _have.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _new = new ObservableCollection<NewRow>(add.Select(Row));
        NewRows.ItemsSource = _new;
        var kinds = Enum.GetValues<ServerKind>().Where(k => options.Any(o => o.Kind == k)).Select(k => new KindChoice(k, k.DisplayName())).ToList();
        AddKind.ItemsSource = kinds;
        AddKind.SelectedIndex = kinds.Count > 0 ? 0 : -1;
        AddKind.IsEnabled = AddButton.IsEnabled = kinds.Count > 0;
        if (kinds.Count == 0) AddButton.ToolTip = "No models installed yet: get one on the Models page.";
        _new.CollectionChanged += (_, _) => Refresh();
        foreach (var h in _have) h.PropertyChanged += (_, _) => Refresh();
        Refresh();
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    private NewRow Row(NewServer n)
    {
        var row = new NewRow(n.Kind, _options.Where(o => o.Kind == n.Kind).ToList(), n.Model, n.Context);
        row.PropertyChanged += (_, _) => Refresh();
        return row;
    }

    /// <summary>The line beside Create: how many servers, and what gets downloaded (with the free space).</summary>
    private void Refresh()
    {
        NoNew.Visibility = _new.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int count = _have.Count(h => h.Include) + _new.Count;
        var downloads = _new.Select(n => n.Model).Where(m => !m.Installed).DistinctBy(m => m.Model).ToList();
        long bytes = downloads.Sum(d => d.Bytes);
        var text = count == 0 ? "No servers yet." : $"{count} server{(count == 1 ? "" : "s")}.";
        if (downloads.Count == 0) text += count == 0 ? "" : " Nothing to download.";
        else
        {
            text += $" Downloads {string.Join(", ", downloads.Select(d => d.Model))}" + (bytes > 0 ? $" (about {MemoryPlan.Gb(bytes)})" : "") + " on the Models page";
            text += _freeDisk is { } free ? $"; {MemoryPlan.Gb(free)} free." : ".";
        }
        Summary.Text = text;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (AddKind.SelectedItem is not KindChoice k) return;
        var mine = _options.Where(o => o.Kind == k.Kind && o.Installed).ToList();
        if (mine.Count == 0) return;
        var first = mine.OrderByDescending(o => k.Kind == ServerKind.Llm ? o.Bytes : 0).First();
        _new.Add(Row(new NewServer(k.Kind, first, k.Kind == ServerKind.Llm ? (first.Engine is not null ? ProfileBuilder.EngineContext : StarterProfiles.ChatContext) : 0)));
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is NewRow r) _new.Remove(r);
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        string? problem = ProfileName.Length == 0 ? "Give the profile a name."
            : _names.Contains(ProfileName, StringComparer.OrdinalIgnoreCase) ? $"There's already a profile called \"{ProfileName}\". Choose another name."
            : !_have.Any(h => h.Include) && _new.Count == 0 ? "Tick a server you have, or add one."
            : null;
        if (problem is not null)
        {
            Problem.Text = problem;
            Problem.Visibility = Visibility.Visible;
            return;
        }
        DialogResult = true;
    }
}
