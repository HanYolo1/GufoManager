using System.Windows;
using GufoManager.Core.Util;

namespace GufoManager.App;

/// <summary>0.50.0: "Why is it slow?": likely reasons, most likely first, each with what to do; and what was checked.</summary>
public partial class SlowWindow : Window
{
    private readonly Func<Task<SlowReport>> _check;
    private readonly Action<string> _open;

    public SlowWindow(string server, SlowReport report, Func<Task<SlowReport>> check, Action<string> open)
    {
        InitializeComponent();
        MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 40);
        _check = check; _open = open;
        Heading.Text = $"Why is {server} slow?";
        Show(report);
    }

    private void Show(SlowReport r)
    {
        Summary.Text = r.Summary + (r.Reasons.Count == 0 ? " If it still feels slow, measure its speed on the Benchmarks tab and compare with earlier runs." : "");
        Reasons.ItemsSource = r.Reasons;
        Checked.ItemsSource = r.Checked;
    }

    private async void Again_Click(object sender, RoutedEventArgs e)
    {
        IsEnabled = false;
        try { Show(await _check()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException)
        {
            Services.Shell.Error("Couldn't read everything again: " + ex.Message);
        }
        finally { IsEnabled = true; }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SlowReason { Page: { } page }) { _open(page); Close(); }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
