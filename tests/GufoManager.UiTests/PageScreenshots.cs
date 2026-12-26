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
            }
            Open("Run", "Overview");
            GroupEditor(Path.Combine(dir, $"{width}x{height}-{++n:00}-Group-editor.png"));
            StarterGroup(Path.Combine(dir, $"{width}x{height}-{++n:00}-Starter-group.png"));
            Open("Connect", "Connections");
            AddConnection(Path.Combine(dir, $"{width}x{height}-{++n:00}-Connection-add.png"), Path.Combine(dir, $"{width}x{height}-{++n:00}-Connection-key.png"), "Test app " + width);
            Dialog("Edit Programs without a connection", "Programs without a connection", Path.Combine(dir, $"{width}x{height}-{++n:00}-Programs-access.png"));
            if (Environment.GetEnvironmentVariable("GUFOMANAGER_BUSY") == "1")
                Dialog("Edit Existing devices", "Existing devices", Path.Combine(dir, $"{width}x{height}-{++n:00}-Existing-devices-access.png"));
            Open("Run", "Overview");
            if (Environment.GetEnvironmentVariable("GUFOMANAGER_BUSY") == "1")
            {
                Open("Run", "Settings");
                ScrollTo("Recommended for this PC", "These are the recommended settings for this PC");
                Save(hwnd, Path.Combine(dir, $"{width}x{height}-{++n:00}-Run-Settings-Recommended.png"));
                Open("Work", null);
                TaskPictures(hwnd, title => Path.Combine(dir, $"{width}x{height}-{++n:00}-{title}.png"));
                Open("Run", "Overview");
                Question(hwnd, Path.Combine(dir, $"{width}x{height}-{++n:00}-Run-Question.png"), start: width > 1280);
                Open("Monitor", "Requests");
                Thread.Sleep(2500);   // its next look at the logs
                Save(hwnd, Path.Combine(dir, $"{width}x{height}-{++n:00}-Monitor-Requests-after.png"));
            }
        }
        finally
        {
            SetWindowPos(hwnd, IntPtr.Zero, before.Left, before.Top, before.Right - before.Left, before.Bottom - before.Top, 0x0014);
            Open("Run", null);
        }
    }

    private static IEnumerable<(string Page, string? Sub)> Pages()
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

    /// <summary>New group > Start empty, with its rules open; nothing is saved.</summary>
    private void GroupEditor(string path)
    {
        Invoke(app.Window, "New group");
        Invoke(AutomationElement.RootElement, "Start empty...");
        var heading = Wait(() => AutomationElement.RootElement.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window), new PropertyCondition(AutomationElement.NameProperty, "New group"))));
        Assert.True(heading is not null, "The group editor didn't open. " + app.ErrorLog());
        if (Wait(() => AppUnderTest.Find(heading!, "When an app asks for one of these models", ControlType.Group)) is { } rules)
            ((ExpandCollapsePattern)rules.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        Thread.Sleep(500);
        Save(new IntPtr(heading!.Current.NativeWindowHandle), path);
        Assert.True(AppUnderTest.Find(heading, "If the model isn't running", ControlType.ComboBox) is not null, "The group's rules don't show");
        Invoke(heading, "Cancel");
        Thread.Sleep(400);
    }

    /// <summary>New group > Starter groups > Voice: what it would use and download; nothing is saved.</summary>
    private void StarterGroup(string path)
    {
        var w = StarterGroupTests.OpenStarter(app.Window, app.Process.Id, "Voice...");
        Save(new IntPtr(w.Current.NativeWindowHandle), path);
        Invoke(w, "Cancel");
        Thread.Sleep(400);
    }

    /// <summary>Scrolls the page until one of these texts shows (as far as it goes when none does).</summary>
    private void ScrollTo(params string[] texts)
    {
        var text = texts.Select(t => AppUnderTest.Find(app.Window, t, ControlType.Text)).FirstOrDefault(e => e is not null);
        for (var e = text; e is not null && e != app.Window; e = TreeWalker.ControlViewWalker.GetParent(e))
            if (e.TryGetCurrentPattern(ScrollPattern.Pattern, out var p) && p is ScrollPattern { Current.VerticallyScrollable: true } scroll)
            {
                for (int i = 0; i < 20 && text!.Current.BoundingRectangle is var r && (r.IsEmpty || r.Bottom > e.Current.BoundingRectangle.Bottom - 220); i++)
                {
                    scroll.ScrollVertical(ScrollAmount.SmallIncrement); scroll.ScrollVertical(ScrollAmount.SmallIncrement);
                    Thread.Sleep(60);
                }
                break;
            }
        Thread.Sleep(300);
    }

    /// <summary>A task with its steps open, then the two task windows. Nothing is started or saved.</summary>
    private void TaskPictures(IntPtr hwnd, Func<string, string> path)
    {
        var list = Wait(() => AppUnderTest.Find(app.Window, "Agents' tasks", ControlType.List));
        Assert.True(list is not null, "The tasks aren't on the Work page. " + app.ErrorLog());
        var first = Wait(() => list!.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)));
        ((SelectionItemPattern)first!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(400);
        Save(hwnd, path("Work-Task"));
        Dialog("Start a task...", "Start a task", path("Start-a-task"));
        Invoke(app.Window, "More for tasks");
        Dialog("Task settings...", "Task settings", path("Task-settings"), AutomationElement.RootElement);
    }

    private void Dialog(string button, string title, string path, AutomationElement? from = null)
    {
        Invoke(from ?? app.Window, button);
        var w = Wait(() => AutomationElement.RootElement.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window), new PropertyCondition(AutomationElement.NameProperty, title))));
        Assert.True(w is not null, $"{title} didn't open. " + app.ErrorLog());
        Thread.Sleep(400);
        Save(new IntPtr(w!.Current.NativeWindowHandle), path);
        Invoke(w, "Cancel");
        Thread.Sleep(400);
    }

    /// <summary>Adds an app on this PC: the window, then its key, then its row on the page.</summary>
    private void AddConnection(string path, string keyPath, string name)
    {
        AutomationElement? Open(string title) => Wait(() => AutomationElement.RootElement.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window), new PropertyCondition(AutomationElement.NameProperty, title))));
        void Pick(AutomationElement w, string radio) =>
            ((SelectionItemPattern)AppUnderTest.Find(w, radio, ControlType.RadioButton)!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Invoke(app.Window, "Add a connection...");
        var add = Open("Add a connection");
        Assert.True(add is not null, "Add a connection didn't open. " + app.ErrorLog());
        ((ValuePattern)AppUnderTest.Find(add!, "Connection name", ControlType.Edit)!.GetCurrentPattern(ValuePattern.Pattern)).SetValue(name);
        Thread.Sleep(300);
        Save(new IntPtr(add!.Current.NativeWindowHandle), path);
        Pick(add, "An app on this PC");
        Pick(add, "All models");
        Invoke(add, "Add");
        var key = Open("Connect " + name);
        Assert.True(key is not null, "The key didn't show. " + app.ErrorLog());
        Thread.Sleep(300);
        Save(new IntPtr(key!.Current.NativeWindowHandle), keyPath);
        Assert.StartsWith("gm-", ((ValuePattern)AppUnderTest.Find(key, "Key", ControlType.Edit)!.GetCurrentPattern(ValuePattern.Pattern)).Current.Value);
        Invoke(key, "Done");
        Assert.True(Wait(() => AppUnderTest.Find(app.Window, "Edit " + name, ControlType.Button)) is not null, "The new connection isn't on the page. " + app.ErrorLog());
    }

    /// <summary>An app asks the Gateway for a stopped model whose group asks first: the question shows, and its answer is followed.</summary>
    private void Question(IntPtr hwnd, string path, bool start)
    {
        using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        // The other size's run may have started it: only a stopped model is asked about.
        void StopPictures()
        {
            if (AppUnderTest.Find(app.Window, "Stop Art", ControlType.Button) is not { } stop) return;
            ((InvokePattern)stop.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            // The fake server's log has a request in progress, so stopping it asks first.
            bool said = false;
            Assert.True(Wait(() =>
            {
                if (!said && AppUnderTest.Find(app.Window, "Yes", ControlType.Button) is { } yes)
                {
                    said = true;
                    ((InvokePattern)yes.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                }
                return AppUnderTest.Find(app.Window, "Stop Art", ControlType.Button) is null ? app.Window : null;
            }) is not null, "The Art group didn't stop. " + app.ErrorLog());
        }
        StopPictures();
        var request = http.PostAsync($"http://127.0.0.1:{AppUnderTest.GatewayPort}/v1/chat/completions",
            new System.Net.Http.StringContent("{\"model\":\"qwen-image-2.1-turbo\"}", System.Text.Encoding.UTF8, "application/json"));
        AutomationElement? Button(string text) => app.Window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
            .Cast<AutomationElement>().FirstOrDefault(b => b.Current.Name.StartsWith(text, StringComparison.Ordinal));
        var button = Wait(() => Button(start ? "Start it: " : "Don't start: "));
        Assert.True(button is not null, "No question on the Run page. " + (request.IsCompleted ? request.Result.Content.ReadAsStringAsync().Result : "The request is still waiting. ") + app.ErrorLog());
        Save(hwnd, path);
        ((InvokePattern)button!.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        Assert.True(request.Wait(TimeSpan.FromSeconds(60)), "The request got no answer after the question was answered");
        var text = request.Result.Content.ReadAsStringAsync().Result;
        if (start) Assert.True(request.Result.Headers.Contains("X-Gufo-Served-By"), "It wasn't started: " + text);
        else Assert.Contains("declined in Gufo Manager", text);
        Assert.True(Wait(() => Button("Don't start: ") is null ? app.Window : null) is not null, "The question stayed after its answer");
    }

    private static AutomationElement? Wait(Func<AutomationElement?> find)
    {
        AutomationElement? found = null;
        for (int i = 0; i < 40 && (found = find()) is null; i++) Thread.Sleep(250);
        return found;
    }

    private void Invoke(AutomationElement root, string name)
    {
        var e = Wait(() => AppUnderTest.Find(root, name));
        Assert.True(e is not null, $"\"{name}\" not found. {app.ErrorLog()}");
        ((InvokePattern)e!.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
    }

    private void Open(string page, string? sub)
    {
        app.OpenPage(page, sub);
        Thread.Sleep(200);
    }

    internal static void Save(IntPtr hwnd, string path)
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
