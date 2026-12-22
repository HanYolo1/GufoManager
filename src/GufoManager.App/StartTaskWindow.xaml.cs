using System.Windows;
using GufoManager.Core.Servers;

namespace GufoManager.App;

/// <summary>A goal for an agent, the folder it works in, and the models to start first. Stays open until the task starts.</summary>
public partial class StartTaskWindow : Window
{
    private readonly Func<string, string, string, string, ModelGroup?, string?> _start;

    /// <param name="start">Agent, folder, goal, name, group; returns why it didn't start, or null.</param>
    public StartTaskWindow(IReadOnlyList<string> agents, IReadOnlyList<string> folders, IReadOnlyList<ModelGroup> groups, Func<string, string, string, string, ModelGroup?, string?> start)
    {
        InitializeComponent();
        _start = start;
        AgentBox.ItemsSource = agents; AgentBox.SelectedIndex = 0;
        FolderBox.ItemsSource = folders; FolderBox.SelectedIndex = 0;
        GroupBox.ItemsSource = groups.Prepend(new ModelGroup { Id = "", Name = "None" }).ToList(); GroupBox.SelectedIndex = 0;
        Loaded += (_, _) => GoalBox.Focus();
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        var group = GroupBox.SelectedItem as ModelGroup is { Id.Length: > 0 } g ? g : null;
        if (_start(AgentBox.SelectedItem as string ?? "", FolderBox.SelectedItem as string ?? "", GoalBox.Text, NameBox.Text, group) is { } why)
        { Problem.Text = why; Problem.Visibility = Visibility.Visible; return; }
        DialogResult = true;
    }
}
