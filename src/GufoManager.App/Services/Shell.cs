using System.Diagnostics;
using System.Windows;

namespace GufoManager.App.Services;

/// <summary>Small helpers for dialogs, Explorer and the clipboard.</summary>
public static class Shell
{
    public static void OpenFolder(string path)
    {
        if (Directory.Exists(path)) Launch(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }, path);
        else Info($"The folder doesn't exist yet:\n{path}");
    }

    public static void OpenFile(string path)
    {
        if (File.Exists(path)) Launch(new ProcessStartInfo(path) { UseShellExecute = true }, path);
        else Info($"The file doesn't exist yet:\n{path}");
    }

    /// <summary>Opens a web page in the browser: http and https only (0.34.1), since some addresses come from GitHub's answers.</summary>
    public static void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
        {
            Error($"Gufo Manager only opens web addresses (http or https), not this one:\n{url}");
            return;
        }
        Launch(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }, u.AbsoluteUri);
    }

    /// <summary>Starts it, saying so when Windows can't (no app for the file type, a cancelled prompt...).</summary>
    private static void Launch(ProcessStartInfo psi, string what)
    {
        try { Process.Start(psi)?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { Error($"Windows couldn't open {what}: {e.Message}"); }
    }

    /// <summary>0.59.2: copies made since the last button click (for <see cref="CopyFlash"/>).</summary>
    public static int Copies;

    public static void Copy(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        // SetDataObject tries again for a moment when another program holds the clipboard.
        try { Clipboard.SetDataObject(text, true); Copies++; }
        catch (System.Runtime.InteropServices.COMException)
        {
            Error("Windows didn't let Gufo Manager use the clipboard just now (another program had it open). Try Copy again.");
        }
    }

    public static void Info(string text, string title = "Gufo Manager") => Show(text, title, MessageBoxButton.OK, MessageBoxImage.Information);

    /// <summary>0.55.0: Connect's preview in the app's own window (theme, monospace JSON); true for Connect.</summary>
    public static bool ConfirmConnect(string title, string intro, string path, string entryLabel, string entry, string? oldLabel, string? oldEntry, string outro, string okText)
    {
        var w = new ConnectWindow(title, intro, path, entryLabel, entry, oldLabel, oldEntry, outro, okText);
        if (Application.Current?.MainWindow is { IsVisible: true } owner) w.Owner = owner;
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return w.ShowDialog() == true;
    }

    public static void Error(string text) => Show(text, "Gufo Manager", MessageBoxButton.OK, MessageBoxImage.Warning);

    /// <summary>A Yes/No question. The title names the action ("Stop managing"), or is just "Gufo Manager".</summary>
    public static bool Confirm(string text, string title = "Gufo Manager") =>
        Show(text, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    /// <summary>The same, with a warning sign, for what can't be undone or reaches beyond this PC.</summary>
    public static bool ConfirmRisky(string text, string title = "Gufo Manager") =>
        Show(text, title, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private static MessageBoxResult Show(string text, string title, MessageBoxButton buttons, MessageBoxImage image) =>
        Application.Current?.MainWindow is { IsVisible: true } w
            ? MessageBox.Show(w, text, title, buttons, image)
            : MessageBox.Show(text, title, buttons, image);

    /// <summary>
    /// 0.64.0: owned by the main window when it shows; otherwise (Gufo Manager in the tray) on top and activated,
    /// so the question can't open hidden behind other windows with no taskbar button.
    /// </summary>
    private static void OwnOrFront(Window win)
    {
        if (Application.Current?.MainWindow is { IsVisible: true } owner && owner != win) { win.Owner = owner; return; }
        win.Topmost = true;
        win.Loaded += (_, _) => win.Activate();
    }

    /// <summary>0.64.0: a message with a few buttons (the first is the default; the last closes it, Esc too); the index pressed.</summary>
    public static int AskButtons(string title, string text, IReadOnlyList<string> buttons)
    {
        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 520, Margin = new Thickness(0, 0, 0, 12) });
        var row = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.Add(row);
        var win = new Window
        {
            Title = title, Content = panel, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = Application.Current?.MainWindow is { IsVisible: true } ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ShowInTaskbar = false,
        };
        OwnOrFront(win);
        int pressed = buttons.Count - 1;
        for (int i = 0; i < buttons.Count; i++)
        {
            int index = i;
            var b = new System.Windows.Controls.Button { Content = buttons[i], MinWidth = 90, Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0), IsDefault = i == 0, IsCancel = i == buttons.Count - 1 };
            b.Click += (_, _) => { pressed = index; win.DialogResult = true; };
            row.Children.Add(b);
        }
        win.ShowDialog();
        return pressed;
    }

    /// <summary>Asks for one line of text (a name); null when cancelled or left empty.</summary>
    /// <summary>One choice out of a few (radio buttons, the first one picked); the index, or null when cancelled.</summary>
    public static int? AskChoice(string title, string prompt, IReadOnlyList<(string Label, string Detail)> choices, string okText = "OK", string cancelText = "Cancel")
    {
        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Margin = new Thickness(0, 0, 0, 10) });
        var radios = new List<System.Windows.Controls.RadioButton>();
        foreach (var (label, detail) in choices)
        {
            var text = new System.Windows.Controls.StackPanel();
            text.Children.Add(new System.Windows.Controls.TextBlock { Text = label, FontWeight = FontWeights.SemiBold });
            if (detail.Length > 0) text.Children.Add(new System.Windows.Controls.TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Opacity = 0.75 });
            var r = new System.Windows.Controls.RadioButton { Content = text, GroupName = "choice", Margin = new Thickness(0, 0, 0, 8), IsChecked = radios.Count == 0 };
            System.Windows.Automation.AutomationProperties.SetName(r, label);
            radios.Add(r);
            panel.Children.Add(r);
        }
        var ok = new System.Windows.Controls.Button { Content = okText, IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 8, 8, 0) };
        var cancel = new System.Windows.Controls.Button { Content = cancelText, IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 8, 0, 0) };
        var buttons = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        var win = new Window
        {
            Title = title, Content = panel, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = Application.Current?.MainWindow is { IsVisible: true } ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ShowInTaskbar = false,
        };
        OwnOrFront(win);
        ok.Click += (_, _) => win.DialogResult = true;
        if (win.ShowDialog() != true) return null;
        var picked = radios.FindIndex(r => r.IsChecked == true);
        return picked >= 0 ? picked : null;
    }

    public static string? AskText(string title, string prompt, string initial = "")
    {
        var box = new System.Windows.Controls.TextBox { Text = initial, MinWidth = 320, Margin = new Thickness(0, 8, 0, 16) };
        var ok = new System.Windows.Controls.Button { Content = "OK", IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new System.Windows.Controls.Button { Content = "Cancel", IsCancel = true, MinWidth = 90 };
        var buttons = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 });
        panel.Children.Add(box); panel.Children.Add(buttons);
        var win = new Window
        {
            Title = title, Content = panel, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = Application.Current?.MainWindow is { IsVisible: true } ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ShowInTaskbar = false,
        };
        OwnOrFront(win);
        ok.Click += (_, _) => win.DialogResult = true;
        win.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return win.ShowDialog() == true && box.Text.Trim() is { Length: > 0 } t ? t : null;
    }

    /// <summary>
    /// Ideas: an address as a QR code, for a phone's camera: black on white whatever the theme (scanners need the
    /// contrast), the address under it to read or copy, and a line of what to do with it. Holds no key.
    /// </summary>
    public static void ShowQr(string title, string text, string note)
    {
        var qr = Core.Util.QrCode.Encode(text);
        var geometry = new System.Windows.Media.GeometryGroup();
        for (int y = 0; y < qr.Size; y++)
            for (int x = 0; x < qr.Size; x++)
                if (qr[x, y]) geometry.Children.Add(new System.Windows.Media.RectangleGeometry(new Rect(x + 4, y + 4, 1, 1)));
        var drawing = new System.Windows.Media.DrawingGroup();
        drawing.Children.Add(new System.Windows.Media.GeometryDrawing(System.Windows.Media.Brushes.White, null, new System.Windows.Media.RectangleGeometry(new Rect(0, 0, qr.Size + 8, qr.Size + 8))));
        drawing.Children.Add(new System.Windows.Media.GeometryDrawing(System.Windows.Media.Brushes.Black, null, geometry));
        drawing.Freeze();
        var image = new System.Windows.Controls.Image
        {
            Source = new System.Windows.Media.DrawingImage(drawing), Width = 264, Height = 264, Stretch = System.Windows.Media.Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center, SnapsToDevicePixels = true,
        };
        System.Windows.Media.RenderOptions.SetEdgeMode(image, System.Windows.Media.EdgeMode.Aliased);
        System.Windows.Automation.AutomationProperties.SetName(image, $"QR code for {text}");
        var address = new System.Windows.Controls.TextBox { Text = text, IsReadOnly = true, Margin = new Thickness(0, 12, 0, 0), HorizontalContentAlignment = HorizontalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(address, "Address");
        var close = new System.Windows.Controls.Button { Content = "Close", IsDefault = true, IsCancel = true, MinWidth = 96, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(24), Width = 312 };
        panel.Children.Add(image);
        panel.Children.Add(address);
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Opacity = 0.85 });
        panel.Children.Add(close);
        var win = new Window
        {
            Title = title, Content = panel, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = Application.Current?.MainWindow is { IsVisible: true } ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ShowInTaskbar = false,
        };
        OwnOrFront(win);
        close.Click += (_, _) => win.Close();
        win.ShowDialog();
    }

    public static string? PickFolder(string title, string? start)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = title };
        if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) dlg.InitialDirectory = start;
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    }

    public static string? PickFile(string title, string filter, string? start)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter };
        if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) dlg.InitialDirectory = start;
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    public static string? PickSaveFile(string title, string filter, string fileName, string? start)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = title, Filter = filter, FileName = fileName };
        if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) dlg.InitialDirectory = start;
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }
}