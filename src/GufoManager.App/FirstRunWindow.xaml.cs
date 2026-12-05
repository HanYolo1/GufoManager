using System.Windows;
using GufoManager.App.Services;
using GufoManager.Core.Settings;

namespace GufoManager.App;

/// <summary>
/// Shown at start when gufo.exe isn't in Settings' Gufo folder or any of the usual places:
/// install Gufo into a folder the user picks, point at an existing gufo.exe, or decide later.
/// </summary>
public partial class FirstRunWindow : Window
{
    public enum Choice { Later, Install, Found }

    public Choice Result { get; private set; } = Choice.Later;

    /// <summary>The Gufo folder chosen: where to install, or where gufo.exe was found.</summary>
    public string? GufoDir { get; private set; }

    private readonly Machine _machine;

    public FirstRunWindow(Machine machine, string settingsGufoDir, string? pathVariable)
    {
        InitializeComponent();
        _machine = machine;
        var pathCount = (pathVariable ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Length;
        var places = new[] { settingsGufoDir, $"the {pathCount} folders on your PATH", machine.DefaultGufoInstallDir, @"C:\Gufo" }
            .Distinct(StringComparer.OrdinalIgnoreCase);
        Intro.Text = "Gufo Manager starts and looks after Gufo's servers, so it needs Gufo itself. It looked for gufo.exe in:\n   " +
                     string.Join("\n   ", places);
        InstallHint.Text = $"Downloads the latest release from GitHub, checks it, and installs it into a folder you choose " +
                           $"(suggested: {machine.DefaultGufoInstallDir}). You confirm before anything is downloaded.";
    }

    private void Install_Click(object sender, RoutedEventArgs e)
    {
        var parent = Path.GetDirectoryName(_machine.DefaultGufoInstallDir)!;
        Directory.CreateDirectory(parent);
        var picked = Shell.PickFolder("Folder to install Gufo into (a folder named Gufo is made inside it unless you pick an empty one)", parent);
        if (picked is null) return;
        GufoDir = GufoLocator.InstallFolderFor(picked);

        Result = Choice.Install;
        DialogResult = true;
    }


    private void Find_Click(object sender, RoutedEventArgs e)
    {
        var exe = Shell.PickFile("Find gufo.exe", "gufo.exe|gufo.exe|Programs (*.exe)|*.exe", null);
        if (exe is null) return;
        if (!string.Equals(Path.GetFileName(exe), "gufo.exe", StringComparison.OrdinalIgnoreCase))
        {
            Shell.Info("That isn't gufo.exe. Pick gufo.exe in the folder you unpacked Gufo to.");
            return;
        }
        GufoDir = Path.GetDirectoryName(exe);
        Result = Choice.Found;
        DialogResult = true;
    }

    private void Later_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
