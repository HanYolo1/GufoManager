using System.Windows;

namespace GufoManager.App;

/// <summary>0.55.0: Connect's preview, in the app's own style: the file, the entry it writes (monospace), and the one it replaces.</summary>
public partial class ConnectWindow : Window
{
    public ConnectWindow(string title, string intro, string path, string entryLabel, string entry, string? oldLabel, string? oldEntry, string outro, string okText)
    {
        InitializeComponent();
        Title = title;
        Heading.Text = title;
        Intro.Text = intro;
        FilePath.Text = path;
        EntryLabel.Text = entryLabel;
        Entry.Text = entry;
        if (oldEntry is { Length: > 0 })
        {
            OldLabel.Text = oldLabel;
            OldEntry.Text = oldEntry;
            OldLabel.Visibility = OldEntry.Visibility = Visibility.Visible;
        }
        Outro.Text = outro;
        Ok.Content = okText;
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
