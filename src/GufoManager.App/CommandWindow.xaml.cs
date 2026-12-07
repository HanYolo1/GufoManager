using System.Windows;
using System.Windows.Input;
using GufoManager.App.ViewModels;
using GufoManager.Core.Util;

namespace GufoManager.App;

/// <summary>Ctrl+K: type to find a page, server, action or setting; Enter runs it (after this window closes).</summary>
public partial class CommandWindow : Window
{
    private readonly IReadOnlyList<PaletteCommand> _all;
    private readonly List<string> _titles;

    /// <summary>The command picked, run by the caller once the window is closed.</summary>
    public PaletteCommand? Chosen { get; private set; }

    public CommandWindow(IReadOnlyList<PaletteCommand> commands)
    {
        InitializeComponent();
        _all = commands;
        _titles = commands.Select(c => c.Title + " " + c.Hint).ToList();
        Filter();
        Loaded += (_, _) => Query.Focus();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void Filter()
    {
        Results.ItemsSource = CommandSearch.Rank(_titles, Query.Text).Select(i => _all[i]).ToList();
        Results.SelectedIndex = Results.Items.Count > 0 ? 0 : -1;
    }

    private void Query_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => Filter();

    private void Query_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        int n = Results.Items.Count;
        if (e.Key == Key.Down && n > 0) { Results.SelectedIndex = (Results.SelectedIndex + 1) % n; Results.ScrollIntoView(Results.SelectedItem); e.Handled = true; }
        else if (e.Key == Key.Up && n > 0) { Results.SelectedIndex = (Results.SelectedIndex - 1 + n) % n; Results.ScrollIntoView(Results.SelectedItem); e.Handled = true; }
        else if (e.Key == Key.Enter) { Pick(); e.Handled = true; }
    }

    private void Results_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Pick();

    private void Pick()
    {
        if (Results.SelectedItem is not PaletteCommand c) return;
        Chosen = c;
        Close();
    }
}
