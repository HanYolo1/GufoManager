using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.App.Services;
using GufoManager.Core.Mcp;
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
            return $"Started here: {Of(TaskRules.ArgsFor(Name, false))}\nStarted by a device: {Of(TaskRules.ArgsFor(Name, true))}"
                + (TaskRules.ArgsFor(Name, true, true) is { } more ? $"\nWhere it may change files: {Of(more)}" : "");
        }
    }
    /// <summary>Said when it's another program than the one approved; empty otherwise.</summary>
    public string Note => changed ? "It changed since you allowed it, perhaps with an update. Tick it to allow it as it is now." : "";
    public string Path => Agent.Path;
    [ObservableProperty] private bool _include = include;
}

public sealed partial class TaskFolderChoice(string path, bool change) : ObservableObject
{
    public string Path { get; } = path;
    /// <summary>A device's task may change files here.</summary>
    [ObservableProperty] private bool _change = change;
    /// <summary>Said when another folder's tick covers this one too; empty otherwise.</summary>
    [ObservableProperty] private string _through = "";
}

/// <summary>The agents and folders tasks may use, and whether devices may start them. Nothing changes until Save.</summary>
public partial class TaskSettingsWindow : Window
{
    private readonly List<TaskAgentChoice> _agents;
    private readonly ObservableCollection<TaskFolderChoice> _folders;
    private readonly IReadOnlyList<string> _closed;
    public TaskSettings Result { get; }

    public TaskSettingsWindow(TaskSettings now, IReadOnlyList<TaskAgent> found, IReadOnlyDictionary<string, string> hashes, IReadOnlyList<string> closed)
    {
        InitializeComponent();
        MaxHeight = Math.Max(500, SystemParameters.WorkArea.Height - 32);
        _closed = closed;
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
        FolderList.ItemsSource = _folders = new(now.Folders.Select(f => new TaskFolderChoice(f, now.MayChange(f))));
        SayThrough();
        DevicesBox.IsChecked = now.FromDevices;
        NetworkBox.IsChecked = now.OwnNetwork;
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        if (Shell.PickFolder("A folder agents may work in", null) is not { } folder) return;
        if (TaskRules.FolderProblem(folder, McpClientConfig.Home, _closed) is { } no) { Shell.Info(no, "Task settings"); return; }
        if (TaskRules.SyncedBy(folder) is { } service
            && !Shell.ConfirmRisky($"This folder is in {service}. Anyone who can change files in it can give an agent instructions, and what an agent writes there is uploaded. Add it?", "Task settings")) return;
        if (!_folders.Any(f => f.Path.Equals(folder, StringComparison.OrdinalIgnoreCase))) _folders.Add(new(folder, false));
        SayThrough();
    }

    private void RemoveFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TaskFolderChoice f) _folders.Remove(f);
        SayThrough();
    }

    private void Change_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TaskFolderChoice { Change: true } f && !Shell.ConfirmRisky(
            $"A task your device starts can then change and delete files in {f.Path} and its subfolders without asking, including scripts you run from there and instructions agents follow there, such as CLAUDE.md. Gufo Manager can't undo that, so keep a copy or use Git. Allow it?", "Task settings"))
            f.Change = false;
        SayThrough();
    }

    private void SayThrough()
    {
        var ticked = _folders.Where(f => f.Change).Select(f => f.Path).ToList();
        foreach (var f in _folders) f.Through = !f.Change && TaskRules.ChangedThrough(f.Path, ticked) is { } t ? $"Tasks in {t} may change files here too." : "";
    }

    private void Network_Click(object sender, RoutedEventArgs e)
    {
        if (NetworkBox.IsChecked == true && !Shell.ConfirmRisky("Without a VPN, a device's key and goals cross your network unencrypted. Someone who can listen in could copy the key and run tasks on this PC. Allow it?", "Task settings"))
            NetworkBox.IsChecked = false;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        Result.Agents = _agents.Where(a => a.Include).Select(a => a.Agent).ToList();
        Result.Folders = _folders.Select(f => f.Path).ToList();
        Result.ChangeFolders = _folders.Where(f => f.Change).Select(f => f.Path).ToList();
        Result.FromDevices = DevicesBox.IsChecked == true;
        Result.OwnNetwork = Result.FromDevices && NetworkBox.IsChecked == true;
        DialogResult = true;
    }
}
