using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GufoManager.App.ViewModels;
using GufoManager.Core.Util;

namespace GufoManager.App;

public partial class MainWindow : Window
{
    private const double PreferredWidth = 1180, PreferredHeight = 860;
    /// <summary>Below this width (in layout units, after the test scale) the left navigation shows icons only.</summary>
    private const double NarrowBelow = 960;
    private double _uiScale = 1;

    /// <summary>0.65.1: focuses the first search box showing on the page (named "Search ..." for screen readers); false when there's none.</summary>
    private bool FocusPageSearch()
    {
        var box = Find<System.Windows.Controls.TextBox>(this, t => t.IsVisible && t.IsEnabled &&
            System.Windows.Automation.AutomationProperties.GetName(t).StartsWith("Search", StringComparison.OrdinalIgnoreCase));
        if (box is null) return false;
        box.Focus();
        box.SelectAll();
        return true;
    }

    private static T? Find<T>(System.Windows.DependencyObject root, Func<T, bool> ok) where T : System.Windows.DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t && ok(t)) return t;
            if (Find(child, ok) is { } found) return found;
        }
        return null;
    }

    public MainWindow()
    {
        InitializeComponent();
        Services.CopyFlash.Register();
        Services.Backdrop.Register(this);
        // Ctrl+K: find a page, server, action or setting by typing.
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.K || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;
            e.Handled = true;
            OpenCommandSearch();
        };
        // 0.65.1: Ctrl+F goes to the search box of the page shown (Models, a server's log); Ctrl+, opens Settings.
        PreviewKeyDown += (_, e) =>
        {
            if (System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;
            // Ctrl+F in a search box or the chat (several lines) is left to it; from any other text box it goes to the search box.
            if (e.Key == System.Windows.Input.Key.F && !(System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.TextBox t &&
                (t.AcceptsReturn || System.Windows.Automation.AutomationProperties.GetName(t).StartsWith("Search", StringComparison.OrdinalIgnoreCase))) && FocusPageSearch())
                e.Handled = true;
            else if (e.Key == System.Windows.Input.Key.OemComma && Vm is { } vm) { vm.SelectedTab = Pages.Settings; e.Handled = true; }
        };
        // 0.49.0: Ctrl+Z undoes the change the Undo bar offers. A text box handles its own Ctrl+Z first (KeyDown, not Preview).
        KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Z || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;
            if (!Services.UndoBar.Instance.IsShown) return;
            // In a text field Ctrl+Z belongs to the field, even with nothing left to undo there.
            if (System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase) return;
            e.Handled = true;
            Services.UndoBar.Instance.UndoNow();
        };
        DataContextChanged += (_, _) =>
        {
            if (Vm is not { } vm) return;
            vm.ShowCommandSearch = OpenCommandSearch;
            // A profile rule's suggestion is announced as it appears.
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.RuleSuggestion) && vm.HasRuleSuggestion)
                    Dispatcher.BeginInvoke(() => Announce(RuleSuggestionText), System.Windows.Threading.DispatcherPriority.Background);
            };
        };
        // 0.55.0: screen readers are told when the Undo bar shows or changes.
        Services.UndoBar.Instance.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(Services.UndoBar.Text) or nameof(Services.UndoBar.IsShown)) || !Services.UndoBar.Instance.IsShown) return;
            Dispatcher.BeginInvoke(() => Announce(UndoBarText), System.Windows.Threading.DispatcherPriority.Background);
        };
        // Layout check: GUFOMANAGER_UI_SCALE=1.25 draws everything 25% larger in the same window,
        // a stricter test than Windows' Text size at 125% (which enlarges text only). Below 1 it draws smaller,
        // so a small screen can show the layout a larger one would get (0.5 in a 1280-wide window = 2560 wide).
        if (double.TryParse(Environment.GetEnvironmentVariable("GUFOMANAGER_UI_SCALE"), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var scale) && scale is >= 0.4 and <= 2 and not 1
            && Content is FrameworkElement root)
        {
            root.LayoutTransform = new System.Windows.Media.ScaleTransform(scale, scale);
            _uiScale = scale;
        }
        // Output boxes follow new text unless you've scrolled up to read.
        foreach (var box in new[] { JobOutput, UpdateLog }) FollowTail(box);
        UpdatesGrid.LayoutUpdated += (_, _) => KeepNotesRoom();
        SourceInitialized += (_, _) => { Place(); KeepOnScreen(); };
        // Docking, undocking or changing the resolution can leave the window off-screen or larger than the screen.
        EventHandler displays = (_, _) => Dispatcher.BeginInvoke(KeepOnScreen, System.Windows.Threading.DispatcherPriority.Background);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += displays;
        Closed += (_, _) => Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= displays;
        SizeChanged += (_, _) => Services.Narrow.SetIsOn(this, ActualWidth / _uiScale < NarrowBelow);
        Closing += (_, _) => SaveBounds();
        IsVisibleChanged += (_, _) => { if (!IsVisible) SaveBounds(); if (Vm is { } vm) vm.WindowShown = IsVisible && WindowState != WindowState.Minimized; };
        StateChanged += (_, _) => { if (Vm is { } vm) vm.WindowShown = IsVisible && WindowState != WindowState.Minimized; };
        // Also a moment after moving or resizing, so the place survives the app being ended abruptly.
        var settle = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        settle.Tick += (_, _) => { settle.Stop(); SaveBounds(); };
        void Restart() { settle.Stop(); settle.Start(); }
        LocationChanged += (_, _) => Restart();
        SizeChanged += (_, _) => Restart();
        StateChanged += (_, _) => Restart();
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    /// <summary>The release notes and the update log are never squeezed below this (they scroll inside).</summary>
    private const double NotesRoom = 240;

    /// <summary>
    /// 0.55.1: on a short window the Updates cards left the release notes one line ("What changed for you" and
    /// nothing under it). The page's least height is now the other cards plus <see cref="NotesRoom"/>, so it
    /// scrolls instead.
    /// </summary>
    private void KeepNotesRoom()
    {
        double need = UpdatesPage.Padding.Top + UpdatesPage.Padding.Bottom;
        foreach (var c in UpdatesGrid.Children.OfType<FrameworkElement>())
        {
            if (c.Visibility != Visibility.Visible) continue;
            bool notes = Grid.GetRow(c) == 3;
            if (notes && !(c is Panel p && p.Children.OfType<UIElement>().Any(x => x.Visibility == Visibility.Visible))) continue;
            need += (notes ? NotesRoom : c.ActualHeight) + c.Margin.Top + c.Margin.Bottom;
        }
        need = Math.Max(560, Math.Ceiling(need));
        if (Math.Abs(UpdatesPage.MinHeight - need) >= 1) UpdatesPage.MinHeight = need;
    }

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

    /// <summary>
    /// Moves and shrinks the window so it lies inside the work area of the screen it is mostly on. Works in
    /// physical pixels, so screens with different scaling don't matter.
    /// </summary>
    private void KeepOnScreen()
    {
        if (WindowState != WindowState.Normal) return;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var r)) return;
        var mon = Native.MonitorFromWindow(hwnd, 2 /* nearest */);
        var info = new Native.MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.MonitorInfo>() };
        if (mon == IntPtr.Zero || !Native.GetMonitorInfo(mon, ref info)) return;
        var fit = WindowFit.Inside(new WindowBounds(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top),
            new WindowBounds(info.Work.Left, info.Work.Top, info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top));
        if (fit is null) return;
        Native.SetWindowPos(hwnd, IntPtr.Zero, (int)fit.Left, (int)fit.Top, (int)fit.Width, (int)fit.Height, 0x0014 /* no z-order, no activate */);
    }

    private static class Native
    {
        public struct Rect { public int Left, Top, Right, Bottom; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct MonitorInfo { public int Size; public Rect Monitor; public Rect Work; public uint Flags; }
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr m, ref MonitorInfo i);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int cy, uint flags);
    }

    private void OpenCommandSearch()
    {
        if (Vm is not { } vm) return;
        var w = new CommandWindow(vm.PaletteCommands(() => { })) { Owner = this };
        w.ShowDialog();
        w.Chosen?.Run();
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

    /// <summary>Raises a live-region change on an element, so screen readers read its name now.</summary>
    internal static void Announce(UIElement element)
    {
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(element)
                   ?? System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(element);
        peer?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }

    private void UndoBar_Hold(object sender, System.Windows.Input.MouseEventArgs e) =>
        Services.UndoBar.Instance.Hold(UndoBarPanel.IsMouseOver || UndoBarPanel.IsKeyboardFocusWithin);

    private void UndoBar_FocusChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        Services.UndoBar.Instance.Hold(UndoBarPanel.IsMouseOver || UndoBarPanel.IsKeyboardFocusWithin);

    /// <summary>Ideas: pointing at (or tabbing into) a Ready to run row shows on the GPU memory bar what running it would add.</summary>
    private void ReadyRow_Preview(object sender, System.Windows.Input.MouseEventArgs e) => PreviewRow(sender);
    private void ReadyRow_FocusPreview(object sender, DependencyPropertyChangedEventArgs e) => PreviewRow(sender);
    private void PreviewRow(object sender)
    {
        if (sender is FrameworkElement { DataContext: ReadyRow row } el && DataContext is MainViewModel vm)
            vm.PreviewMemory(row, el.IsMouseOver || el.IsKeyboardFocusWithin);
    }
}
