using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace GufoManager.UiTests;

/// <summary>
/// 0.59.0: a picture of every page at the Z13's layout size (1280x752) and at 1080p (1920x1040), saved as PNG files
/// for the design review. CI uploads them as the "screens" artifact. The window is drawn with PrintWindow, so nothing
/// else on the screen ends up in the picture. Fails only when a picture can't be taken.
/// </summary>
[Collection("app")]
public class PageScreenshots(AppUnderTest app)
{
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect32 rect);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [StructLayout(LayoutKind.Sequential)] private struct Rect32 { public int Left, Top, Right, Bottom; }

    public static TheoryData<int, int> Sizes => new() { { 1280, 752 }, { 1920, 1040 } };

    [Theory, MemberData(nameof(Sizes))]
    public void EveryPage(int width, int height)
    {
        var dir = Environment.GetEnvironmentVariable("GUFOMANAGER_SCREENS") is { Length: > 0 } d ? d
            : Path.Combine(AppUnderTest.RepoRoot(), "TestResults", "screens");
        Directory.CreateDirectory(dir);
        var hwnd = new IntPtr(app.Window.Current.NativeWindowHandle);
        if (app.Window.GetCurrentPattern(WindowPattern.Pattern) is WindowPattern wp && wp.Current.WindowVisualState != WindowVisualState.Normal)
            wp.SetWindowVisualState(WindowVisualState.Normal);
        GetWindowRect(hwnd, out var before);
        var scale = GetDpiForWindow(hwnd) / 96.0;
        try
        {
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, (int)(width * scale), (int)(height * scale), 0x0014);
            // The busy case: give the servers that start on their own time to answer.
            Thread.Sleep(Environment.GetEnvironmentVariable("GUFOMANAGER_BUSY") == "1" ? 15000 : 800);
            var n = 0;
            foreach (var (page, sub) in Pages())
            {
                Open(page, sub);
                var name = $"{width}x{height}-{++n:00}-{page}{(sub is null ? "" : "-" + sub)}".Replace(' ', '-');
                Save(hwnd, Path.Combine(dir, name + ".png"));
                // Ideas: the QR code window for the first address on Connect > Other devices (when there is one)
                if (page == "Connect" && sub == "Other devices") SaveQr(Path.Combine(dir, name + "-QR.png"));
            }
        }
        finally
        {
            SetWindowPos(hwnd, IntPtr.Zero, before.Left, before.Top, before.Right - before.Left, before.Bottom - before.Top, 0x0014);
            Open("Server", null);
        }
    }

    private static IEnumerable<(string Page, string? Sub)> Pages()
    {
        foreach (var sub in new[] { "Overview", "Settings", "Log", "Benchmarks", "Test chat" }) yield return ("Server", sub);
        // Redesign: the sidebar's pages, and the views inside Connect and Settings
        yield return ("Profiles", null);
        yield return ("Models", null);
        yield return ("Connect", "On this PC");
        yield return ("Connect", "Other devices");
        foreach (var page in new[] { "Privacy", "Usage", "Benchmarks", "Hardware", "Activity" }) yield return (page, null);
        yield return ("Settings", "Options");
        yield return ("Settings", "Updates");
        yield return ("Help", null);
    }

    /// <summary>
    /// Opens the first address's QR code, saves a picture of its window and closes it. Best effort: CI runners without
    /// an allowed address show no QR button, and then there's no picture. The click runs apart, since the window is modal.
    /// </summary>
    private void SaveQr(string path)
    {
        var button = app.Window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
            .Cast<AutomationElement>().FirstOrDefault(b => b.Current.Name.StartsWith("QR code for ", StringComparison.Ordinal));
        if (button is null) return;
        _ = Task.Run(() => { try { ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke(); } catch (Exception) { } });
        AutomationElement? win = null;
        var cond = new AndCondition(new PropertyCondition(AutomationElement.NameProperty, "Connect an app"),
            new PropertyCondition(AutomationElement.ProcessIdProperty, app.Process.Id));
        for (int i = 0; i < 25 && win is null; i++)
        {
            Thread.Sleep(200);
            win = AutomationElement.RootElement.FindFirst(TreeScope.Children, cond) ?? app.Window.FindFirst(TreeScope.Children, cond);
        }
        if (win is null) return;
        Thread.Sleep(300);
        Save(new IntPtr(win.Current.NativeWindowHandle), path);
        if (win.GetCurrentPattern(WindowPattern.Pattern) is WindowPattern close) close.Close();
        Thread.Sleep(300);
    }

    private void Open(string page, string? sub)
    {
        app.OpenPage(page, sub);
        Thread.Sleep(200);
    }

    private static void Save(IntPtr hwnd, string path)
    {
        GetWindowRect(hwnd, out var r);
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        var screen = GetDC(IntPtr.Zero);
        var mem = CreateCompatibleDC(screen);
        var bmp = CreateCompatibleBitmap(screen, w, h);
        var old = SelectObject(mem, bmp);
        try
        {
            Assert.True(PrintWindow(hwnd, mem, 2 /* PW_RENDERFULLCONTENT */), "PrintWindow failed for " + path);
            SelectObject(mem, old);
            var source = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(source));
            using var f = File.Create(path);
            png.Save(f);
        }
        finally
        {
            DeleteObject(bmp);
            DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
