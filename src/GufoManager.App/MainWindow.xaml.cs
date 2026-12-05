using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GufoManager.App.ViewModels;

namespace GufoManager.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        // Console boxes follow new output unless you've scrolled up to read.
        foreach (var box in new[] { ServerLog, JobOutput, UpdateLog }) FollowTail(box);
    }

    private static void FollowTail(TextBox box)
    {
        bool atEnd = true;
        box.Loaded += (_, _) =>
        {
            if (box.Template.FindName("PART_ContentHost", box) is ScrollViewer sv)
                sv.ScrollChanged += (_, e) => { if (e.ExtentHeightChange == 0) atEnd = sv.VerticalOffset >= sv.ScrollableHeight - 4; };
            box.ScrollToEnd();
        };
        box.TextChanged += (_, _) => { if (atEnd) box.ScrollToEnd(); };
    }

    private void ModelGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ModelGrid.SelectedItem is ModelRowViewModel row && DataContext is MainViewModel vm)
            vm.Models.OpenModelFolderCommand.Execute(row);
    }
}
