using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GufoManager.App.ViewModels;
using GufoManager.Core.Util;

namespace GufoManager.App;

public partial class MainWindow : Window
{
    private const double PreferredWidth = 1180, PreferredHeight = 860;

    public MainWindow()
    {
        InitializeComponent();
        // Layout check: GUFOMANAGER_UI_SCALE=1.25 draws everything 25% larger in the same window,
        // a stricter test than Windows' Text size at 125% (which enlarges text only).
        if (double.TryParse(Environment.GetEnvironmentVariable("GUFOMANAGER_UI_SCALE"), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var scale) && scale is > 1 and <= 2
            && Content is FrameworkElement root)
            root.LayoutTransform = new System.Windows.Media.ScaleTransform(scale, scale);
        // Output boxes follow new text unless you've scrolled up to read.
        foreach (var box in new[] { JobOutput, UpdateLog }) FollowTail(box);
        SourceInitialized += (_, _) => Place();
        Closing += (_, _) => SaveBounds();
        IsVisibleChanged += (_, _) => { if (!IsVisible) SaveBounds(); };
        // Also a moment after moving or resizing, so the place survives the app being ended abruptly.
        var settle = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        settle.Tick += (_, _) => { settle.Stop(); SaveBounds(); };
        void Restart() { settle.Stop(); settle.Start(); }
        LocationChanged += (_, _) => Restart();
        SizeChanged += (_, _) => Restart();
        StateChanged += (_, _) => Restart();
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    /// <summary>
    /// Puts the window where it was last time if that is still on a screen (shrunk to fit), or
    /// centred and sized to the work area, so the title bar is never off-screen.
    /// </summary>
    private void Place()
    {
        var primary = SystemParameters.WorkArea;
        var areas = new List<WindowBounds> { new(primary.Left, primary.Top, primary.Width, primary.Height) };
        // Other screens, in the primary screen's device-independent units.
        var screens = System.Windows.Forms.Screen.AllScreens;
        var main = System.Windows.Forms.Screen.PrimaryScreen;
        double scale = main is null || primary.Width <= 0 ? 1 : main.WorkingArea.Width / primary.Width;
        foreach (var s in screens.Where(s => !s.Primary))
            areas.Add(new WindowBounds(s.WorkingArea.Left / scale, s.WorkingArea.Top / scale, s.WorkingArea.Width / scale, s.WorkingArea.Height / scale));

        var b = WindowFit.Place(Vm?.SavedWindow, areas, PreferredWidth, PreferredHeight, MinWidth, MinHeight);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = b.Left; Top = b.Top; Width = b.Width; Height = b.Height;
        if (b.Maximized) WindowState = WindowState.Maximized;
    }

    private void SaveBounds()
    {
        if (Vm is null || !IsLoaded) return;
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (r.IsEmpty || r.Width <= 0) return;
        Vm.SavedWindow = new WindowBounds(r.Left, r.Top, r.Width, r.Height, WindowState == WindowState.Maximized);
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
        if (ModelGrid.SelectedItem is ModelRowViewModel row && Vm is { } vm)
            vm.Models.OpenModelFolderCommand.Execute(row);
    }
}
