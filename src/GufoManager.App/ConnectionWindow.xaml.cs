using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.Core.Gateway;
using GufoManager.Core.Servers;

namespace GufoManager.App;

public sealed partial class GroupChoice(ModelGroup group, bool include) : ObservableObject
{
    public string Id { get; } = group.Id;
    public string Name { get; } = group.Name;
    [ObservableProperty] private bool _include = include;
}

/// <summary>Add or edit a connection: what it is, what it may do, and with which models. Nothing changes until Save.</summary>
public partial class ConnectionWindow : Window
{
    private readonly Connection? _editing;
    private readonly IReadOnlyList<Connection> _all;
    private readonly List<GroupChoice> _groups;

    public ConnectionWindow(Connection? editing, IReadOnlyList<Connection> all, IReadOnlyList<ModelGroup> groups)
    {
        InitializeComponent();
        MaxHeight = Math.Max(500, SystemParameters.WorkArea.Height - 32);
        _editing = editing; _all = all;
        _groups = groups.Select(g => new GroupChoice(g, editing?.Groups.Contains(g.Id) == true)).ToList();
        GroupList.ItemsSource = _groups;
        if (_groups.Count == 0) NoGroups.Visibility = Visibility.Visible;
        if (editing is not null)
        {
            Title = Heading.Text = $"Edit {editing.Name}"; SaveButton.Content = "Save";
            // What it is decides where its key works, so it stays; a new connection is the way to change it.
            KindPanel.Visibility = Visibility.Collapsed;
            (editing.Kind switch { ConnectionKind.Device => KindDevice, ConnectionKind.Agent => KindAgent, _ => KindApp }).IsChecked = true;
            NameBox.Text = editing.Name;
            (editing.MayEdit ? LevelEdit : editing.MayStart ? LevelStart : LevelUse).IsChecked = true;
            TasksBox.IsChecked = editing.Tasks;
            (editing.AllModels ? AllModels : SomeGroups).IsChecked = true;
            FromBox.Text = editing.OnlyFrom ?? "";
        }
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    private ConnectionKind Kind => KindDevice.IsChecked == true ? ConnectionKind.Device : KindAgent.IsChecked == true ? ConnectionKind.Agent : ConnectionKind.App;
    private string? From => Kind == ConnectionKind.Device && FromBox.Text.Trim() is { Length: > 0 } f ? f : null;

    public void ApplyTo(Connection c)
    {
        c.Name = ConnectionStore.CleanName(NameBox.Text);
        c.Kind = Kind;
        c.Level = LevelEdit.IsChecked == true ? ConnectionLevel.Edit : LevelStart.IsChecked == true ? ConnectionLevel.Start : ConnectionLevel.Use;
        c.Tasks = Kind == ConnectionKind.Device && TasksBox.IsChecked == true;
        c.AllModels = AllModels.IsChecked == true;
        c.Groups = c.AllModels ? new() : _groups.Where(g => g.Include).Select(g => g.Id).ToList();
        c.OnlyFrom = From;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string? rangeError = null;
        var why = ConnectionStore.NameProblem(NameBox.Text, _all, _editing)
            ?? (SomeGroups.IsChecked == true && !_groups.Any(g => g.Include) ? "Tick at least one group, or choose All models." : null)
            ?? (From is { } f && !IpRange.TryParse(f, out _, out rangeError) ? rangeError : null);
        if (why is null) { DialogResult = true; return; }
        Problem.Text = why; Problem.Visibility = Visibility.Visible;
    }
}
