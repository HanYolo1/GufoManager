using System.Windows;
using GufoManager.Core.Util;

namespace GufoManager.App;

/// <summary>What Gufo Manager found: after its first start here, and from Settings ("Setup summary...").</summary>
public partial class SummaryWindow : Window
{
    public SummaryWindow(string heading, IReadOnlyList<SummarySection> sections)
    {
        InitializeComponent();
        // Never taller than the screen: the sections scroll and OK stays in view.
        MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 40);
        Heading.Text = heading;
        Sections.ItemsSource = sections;
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => Close();
}
