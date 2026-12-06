using System.Windows;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.App;

/// <summary>Asked while uninstalling: also remove Gufo Manager's own data? Unticked (keep it) unless the user ticks it.</summary>
public partial class UninstallWindow : Window
{
    public bool RemoveData { get; private set; }

    public UninstallWindow(IReadOnlyList<OwnFolder> folders, long bytes)
    {
        InitializeComponent();
        RemoveText.Text = $"Also remove Gufo Manager's settings, logs, usage counts and prompt cache ({(bytes >= 1024 * 1024 ? Format.Size(bytes) : "under 1 MB")})";
        FolderList.Text = string.Join("\n", folders.Select(f => $"{f.What}: {f.Path}"));
    }

    private void Continue_Click(object sender, RoutedEventArgs e)
    {
        RemoveData = RemoveBox.IsChecked == true;
        DialogResult = true;
    }
}
