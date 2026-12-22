using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.App.Services;
using GufoManager.Core.Mcp;
using GufoManager.Core.Models;
using GufoManager.Core.Servers;

namespace GufoManager.App;

public sealed partial class TaskAgentChoice(TaskAgent agent, bool include, bool changed = false) : ObservableObject
{
    public TaskAgent Agent { get; } = agent;
    public string Name => Agent.Name;
    /// <summary>The whole command, here and for a device.</summary>
    public string Command
    {
        get
        {
            string Of(IReadOnlyList<string>? args) => args is null ? "not available" : $"{System.IO.Path.GetFileName(Path)} {string.Join(" ", args)}";
            return $"Started here: {Of(TaskRules.ArgsFor(Name, false))}\nStarted by a device: {Of(TaskRules.ArgsFor(Name, true))}";
        }
    }
    /// <summary>The program that runs, and whether it's another than the one approved.</summary>
    public string Line => changed ? Path + "\nIt changed since you allowed it, perhaps with an update. Tick it to allow it as it is now." : Path;
    public string Path => Agent.Path;
    [ObservableProperty] private bool _include = include;
}

/// <summary>The agents and folders tasks may use, and whether devices may start them. Nothing changes until Save.</summary>
public partial class TaskSettingsWindow : Window
{
    private readonly List<TaskAgentChoice> _agents;
    private readonly ObservableCollection<string> _folders;
    public TaskSettings Result { get; }

    public TaskSettingsWindow(TaskSettings now, IReadOnlyList<TaskAgent> found, IReadOnlyDictionary<string, string> hashes)
    {
        InitializeComponent();
        Result = now;
        // One approved before stays as it was approved, even if another copy of it is found first now.
        _agents = now.Agents.Where(a => File.Exists(a.Path)).Select(a =>
            {
                bool same = a.Sha256.Length > 0 && a.Sha256.Equals(hashes[a.Path], StringComparison.OrdinalIgnoreCase);
                return new TaskAgentChoice(new TaskAgent { Name = a.Name, Path = a.Path, Sha256 = hashes[a.Path] }, same, !same);
            })
            .Concat(found.Where(f => !now.Agents.Any(a => a.Name == f.Name && File.Exists(a.Path))).Select(f => new TaskAgentChoice(f, false))).ToList();
        AgentList.ItemsSource = _agents;
        if (_agents.Count == 0) NoAgents.Visibility = Visibility.Visible;
        FolderList.ItemsSource = _folders = new(now.Folders);
        DevicesBox.IsChecked = now.FromDevices;
        NetworkBox.IsChecked = now.OwnNetwork;
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        if (Shell.PickFolder("A folder agents may work in", null) is not { } folder) return;
        if (TaskRules.FolderProblem(folder, McpClientConfig.Home, TaskRules.Closed(McpClientConfig.Home)) is { } no) { Shell.Info(no, "Task settings"); return; }
        if (new[] { "OneDrive", "OneDriveCommercial", "OneDriveConsumer" }.Select(Environment.GetEnvironmentVariable).Any(d => d is { Length: > 0 } && OwnModels.Inside(folder, d))
            && !Shell.ConfirmRisky("This folder is in OneDrive. Anyone who can change files in it can give an agent instructions, and what an agent writes there is uploaded. Add it?", "Task settings")) return;
        if (!_folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) _folders.Add(folder);
    }

    private void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is string f) _folders.Remove(f);
    }

    private void Network_Click(object sender, RoutedEventArgs e)
    {
        if (NetworkBox.IsChecked == true && !Shell.ConfirmRisky("Without a VPN, a device's key and goals cross your network unencrypted. Someone who can listen in could copy the key and run tasks on this PC. Allow it?", "Task settings"))
            NetworkBox.IsChecked = false;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        Result.Agents = _agents.Where(a => a.Include).Select(a => a.Agent).ToList();
        Result.Folders = _folders.ToList();
        Result.FromDevices = DevicesBox.IsChecked == true;
        Result.OwnNetwork = Result.FromDevices && NetworkBox.IsChecked == true;
        DialogResult = true;
    }
}
