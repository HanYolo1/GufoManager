using System.Runtime.InteropServices;
using Rect = System.Windows.Rect;
using System.Windows.Automation;

namespace GufoManager.UiTests;

/// <summary>
/// 0.28.0: every page at the smallest layout space the app is used at, with nothing cut off at the right edge and no
/// two controls on top of each other. The Z13's screen gives about 1280x800 of layout space at its Windows scaling,
/// 752 tall without the taskbar; 1920x1080 at 150% gives 1280x720, 672 without it. Sizes are in layout units (1/96
/// inch), so the test means the same at any scaling.
/// </summary>
[Collection("app")]
public class SmallWindowTests(AppUnderTest app)
{
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect32 rect);
    [StructLayout(LayoutKind.Sequential)] private struct Rect32 { public int Left, Top, Right, Bottom; }

    private static readonly ControlType[] Controls =
    {
        ControlType.Button, ControlType.CheckBox, ControlType.ComboBox, ControlType.RadioButton, ControlType.Edit, ControlType.Hyperlink, ControlType.TabItem,
    };

    public static TheoryData<int, int> Sizes => new() { { 1280, 752 }, { 1280, 672 } };

    [Theory, MemberData(nameof(Sizes))]
    public void NothingIsCutOffOrOverlapsAtTheSmallestSize(int width, int height)
    {
        SetProcessDpiAwarenessContext(new IntPtr(-4));   // per-monitor v2: window and UIA coordinates in real pixels
        var hwnd = new IntPtr(app.Window.Current.NativeWindowHandle);
        if (app.Window.GetCurrentPattern(WindowPattern.Pattern) is WindowPattern wp && wp.Current.WindowVisualState != WindowVisualState.Normal)
            wp.SetWindowVisualState(WindowVisualState.Normal);
        GetWindowRect(hwnd, out var before);
        var scale = GetDpiForWindow(hwnd) / 96.0;
        var problems = new List<string>();
        try
        {
            SetWindowPos(hwnd, IntPtr.Zero, before.Left, before.Top, (int)(width * scale), (int)(height * scale), 0x0014 /* no z-order, no activate */);
            Thread.Sleep(800);
            foreach (var (page, sub) in AllPages())
            {
                Open(page, sub);
                problems.AddRange(Check(page + (sub is null ? "" : " / " + sub), scale));
            }
        }
        finally
        {
            SetWindowPos(hwnd, IntPtr.Zero, before.Left, before.Top, before.Right - before.Left, before.Bottom - before.Top, 0x0014);
            Open("Run", null);
        }
        Assert.True(problems.Count == 0, $"At {width}x{height}:\n" + string.Join("\n", problems));
    }

    private static IEnumerable<(string Page, string? Sub)> AllPages()
    {
        foreach (var sub in new[] { "Overview", "Settings", "Log", "Benchmarks", "Test chat" }) yield return ("Run", sub);
        // Redesign: the sidebar's pages, and the views inside Connect and Settings
        yield return ("Models", null);
        yield return ("Connect", "Connections");
        yield return ("Connect", "On this PC");
        yield return ("Connect", "Other devices");
        yield return ("Work", null);
        foreach (var sub in new[] { "Live", "Requests", "Speed", "Usage", "Hardware", "Activity" }) yield return ("Monitor", sub);
        yield return ("Settings", "Options");
        yield return ("Settings", "Updates");
        yield return ("Settings", "Privacy");
        yield return ("Help", null);
    }

    private void Open(string page, string? sub)
    {
        app.OpenPage(page, sub);
        Thread.Sleep(200);
    }

    private List<string> Check(string where, double scale)
    {
        var window = app.Window.Current.BoundingRectangle;
        var right = window.Right - 2;
        var found = new List<(string Name, Rect Box)>();
        Condition any = new OrCondition(Controls.Select(t => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray());
        foreach (AutomationElement e in app.Window.FindAll(TreeScope.Descendants, any))
        {
            var c = e.Current;
            if (c.IsOffscreen || c.BoundingRectangle.IsEmpty || c.BoundingRectangle.Width < 2) continue;
            if (c.AutomationId is "PageUp" or "PageDown" or "LineUp" or "LineDown" or "PageLeft" or "PageRight" or "LineLeft" or "LineRight") continue;
            // Scroll bars lie over the content they scroll, on purpose.
            if (c.ControlType == ControlType.Button && TreeWalker.ControlViewWalker.GetParent(e) is { } parent && parent.Current.ControlType == ControlType.ScrollBar) continue;
            var name = $"{c.ControlType.ProgrammaticName.Replace("ControlType.", "", StringComparison.Ordinal)} \"{c.Name}\"";
            var box = c.BoundingRectangle;
            // An "About ..." icon's touch area reaches into the rows above and below (Info style); judge it by its icon.
            if (c.AutomationId == "InfoTip") box = new Rect(box.X, box.Y + box.Height / 2 - 8 * scale, box.Width, 16 * scale);
            found.Add((name, box));
        }
        var problems = new List<string>();
        foreach (var (name, box) in found)
            if (box.Right > right + 1 * scale) problems.Add($"{where}: {name} is cut off at the right ({box.Right - right:N0} px past the window)");
        // Two controls on top of each other; one inside the other (a combo box's own button, an expander's header) is fine.
        for (int i = 0; i < found.Count; i++)
            for (int j = i + 1; j < found.Count; j++)
            {
                var a = found[i].Box; var b = found[j].Box;
                if (a.Contains(b) || b.Contains(a)) continue;
                var x = Rect.Intersect(a, b);
                if (!x.IsEmpty && x.Width > 3 * scale && x.Height > 3 * scale)
                    problems.Add($"{where}: {found[i].Name} overlaps {found[j].Name}");
            }
        return problems;
    }
}
