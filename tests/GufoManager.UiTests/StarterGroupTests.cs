using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Automation;

namespace GufoManager.UiTests;

/// <summary>
/// Starter groups in the running app: the first start's step (its own test copy with no settings yet), and one made from
/// the Run page and undone. The fake gufo "downloads" nothing. In the app's collection, so only one copy has the screen.
/// </summary>
[Collection("app")]
public class StarterGroupTests(AppUnderTest app)
{
    private static AutomationElement? Wait(Func<AutomationElement?> find, int seconds = 10)
    {
        for (int i = 0; i < seconds * 4; i++)
        {
            if (find() is { } e) return e;
            Thread.Sleep(250);
        }
        return null;
    }

    private static AutomationElement? Dialog(int pid, string title) => AutomationElement.RootElement.FindFirst(TreeScope.Descendants, new AndCondition(
        new PropertyCondition(AutomationElement.ProcessIdProperty, pid), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window),
        new PropertyCondition(AutomationElement.NameProperty, title)));

    private static void Press(AutomationElement root, string name) =>
        ((InvokePattern)(Wait(() => AppUnderTest.Find(root, name, ControlType.Button)) ?? throw new InvalidOperationException($"No \"{name}\" button"))
            .GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    /// <summary>Opens New group > Starter groups > <paramref name="starter"/> and returns its window.</summary>
    internal static AutomationElement OpenStarter(AppUnderTest app, string starter)
    {
        app.OpenPage("Run");
        Press(app.Window, "New group");
        var menu = Wait(() => AppUnderTest.Find(AutomationElement.RootElement, "Starter groups", ControlType.MenuItem));
        Assert.True(menu is not null, "No Starter groups in the New group menu. " + app.ErrorLog());
        ((ExpandCollapsePattern)menu!.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        var item = Wait(() => AppUnderTest.Find(menu, starter, ControlType.MenuItem) ?? AppUnderTest.Find(AutomationElement.RootElement, starter, ControlType.MenuItem));
        Assert.True(item is not null, $"No {starter} under Starter groups. " + app.ErrorLog());
        ((InvokePattern)item!.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        var w = Wait(() => Dialog(app.Process.Id, "Starter group"));
        Assert.True(w is not null, "The starter group's window didn't open. " + app.ErrorLog());
        Thread.Sleep(500);
        return w!;
    }

    private static string Groups(string root)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "settings.json")));
        return doc.RootElement.TryGetProperty("Groups", out var g) ? string.Join(",", g.EnumerateArray().Select(x => x.GetProperty("Name").GetString())) : "";
    }

    [Fact]
    public void A_starter_group_is_made_only_on_Create_and_can_be_undone()
    {
        var before = Groups(app.Root);
        var w = OpenStarter(app, "Voice...");
        Assert.Equal(before, Groups(app.Root));
        // Without the large text model, so it doesn't depend on the test PC's free space.
        var chat = AppUnderTest.Find(w, "Chat model", ControlType.ComboBox);
        Assert.True(chat is not null, "No chat model in the Voice starter");
        ((ExpandCollapsePattern)chat!.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        var leave = Wait(() => AppUnderTest.Find(chat, "Leave out", ControlType.ListItem));
        Assert.True(leave is not null, "The download can't be left out");
        ((SelectionItemPattern)leave!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        ((ExpandCollapsePattern)chat.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Collapse();
        Press(w, "Create and download");
        Assert.True(Wait(() => AppUnderTest.Find(app.Window, "More for Voice", ControlType.Button)) is not null, "The group isn't on the Run page. " + app.ErrorLog());
        Assert.True(Wait(() => AppUnderTest.Find(app.Window, "Stopped  ·  2 models not downloaded", ControlType.Text)) is not null, "The card doesn't say its models aren't downloaded");
        var dir = Environment.GetEnvironmentVariable("GUFOMANAGER_SCREENS") is { Length: > 0 } d ? d : Path.Combine(AppUnderTest.RepoRoot(), "TestResults", "screens");
        Directory.CreateDirectory(dir);
        PageScreenshots.Save(new IntPtr(app.Window.Current.NativeWindowHandle), Path.Combine(dir, "Starter-group-made.png"));
        Press(app.Window, "Undo");
        for (int i = 0; i < 40 && Groups(app.Root) != before; i++) Thread.Sleep(250);
        Assert.Equal(before, Groups(app.Root));
    }

    [Fact]
    public void The_first_start_asks_what_its_for_and_Skip_changes_nothing()
    {
        var root = Directory.CreateTempSubdirectory("gm-first").FullName;
        var config = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}") ? "Debug" : "Release";
        var fake = Path.Combine(AppUnderTest.RepoRoot(), "tests", "FakeGufo", "bin", config, "net10.0");
        var psi = new ProcessStartInfo(app.Exe) { UseShellExecute = false };
        psi.Environment["GUFOMANAGER_TEST_ROOT"] = root;
        psi.Environment["PATH"] = fake + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");   // where a new copy finds Gufo
        using var p = Process.Start(psi)!;
        try
        {
            var found = Wait(() => Dialog(p.Id, "Gufo Manager: what it found"), 90);
            Assert.True(found is not null, "The first start's summary didn't show. " + Log(root));
            Press(found!, "OK, close what Gufo Manager found");
            var w = Wait(() => Dialog(p.Id, "What will you use Gufo for?"), 30);
            Assert.True(w is not null, "The first start didn't ask what it's for. " + Log(root));
            var dir = Environment.GetEnvironmentVariable("GUFOMANAGER_SCREENS") is { Length: > 0 } d ? d : Path.Combine(AppUnderTest.RepoRoot(), "TestResults", "screens");
            Directory.CreateDirectory(dir);
            Thread.Sleep(500);
            PageScreenshots.Save(new IntPtr(w!.Current.NativeWindowHandle), Path.Combine(dir, "First-start-1.png"));
            foreach (var use in new[] { "Chatting", "Documents" })
                ((TogglePattern)AppUnderTest.Find(w, use, ControlType.CheckBox)!.GetCurrentPattern(TogglePattern.Pattern)).Toggle();
            Assert.True(Wait(() => AppUnderTest.Find(w, "Create and download", ControlType.Button)) is not null, "Nothing to download on a PC without models");
            Thread.Sleep(300);
            PageScreenshots.Save(new IntPtr(w.Current.NativeWindowHandle), Path.Combine(dir, "First-start-2.png"));
            Press(w, "Skip");
            Thread.Sleep(1500);
            Assert.False(p.HasExited, "Gufo Manager closed. " + Log(root));
            Assert.Equal("", Groups(root));
            Assert.DoesNotContain("Exception", Log(root), StringComparison.Ordinal);
        }
        finally
        {
            if (!p.HasExited) { p.Kill(entireProcessTree: true); p.WaitForExit(10_000); }
            try { Directory.Delete(root, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string Log(string root) => Path.Combine(root, "Local", "GufoManager", "errors.log") is var f && File.Exists(f) ? "errors.log:\n" + File.ReadAllText(f) : "";
}
