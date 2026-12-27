using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Automation;

namespace GufoManager.UiTests;

/// <summary>
/// Starter groups in the running app, in its own test copy: no settings yet, and a Gufo with no models installed. The
/// first start's step, then one made from the Run page and undone. The fake gufo "downloads" nothing. In the app's
/// collection, so only one copy is used at a time.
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
    internal static AutomationElement OpenStarter(AutomationElement window, int pid, string starter)
    {
        var run = Wait(() => AppUnderTest.Find(window, "Run", ControlType.TabItem));
        Assert.True(run is not null, "No Run page in the sidebar");
        ((SelectionItemPattern)run!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(400);
        Press(window, "New group");
        var menu = Wait(() => AppUnderTest.Find(AutomationElement.RootElement, "Starter groups", ControlType.MenuItem));
        Assert.True(menu is not null, "No Starter groups in the New group menu");
        ((ExpandCollapsePattern)menu!.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        var item = Wait(() => AppUnderTest.Find(menu, starter, ControlType.MenuItem) ?? AppUnderTest.Find(AutomationElement.RootElement, starter, ControlType.MenuItem));
        Assert.True(item is not null, $"No {starter} under Starter groups");
        ((InvokePattern)item!.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        var w = Wait(() => Dialog(pid, "Starter group"));
        Assert.True(w is not null, "The starter group's window didn't open");
        Thread.Sleep(500);
        return w!;
    }

    private static string Groups(string root)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "settings.json")));
        return doc.RootElement.TryGetProperty("Groups", out var g) ? string.Join(",", g.EnumerateArray().Select(x => x.GetProperty("Name").GetString())) : "";
    }

    [Fact]
    public void The_first_start_suggests_a_group_and_nothing_is_made_before_Create()
    {
        var root = Directory.CreateTempSubdirectory("gm-first").FullName;
        var config = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}") ? "Debug" : "Release";
        var repo = AppUnderTest.RepoRoot();
        var screens = Environment.GetEnvironmentVariable("GUFOMANAGER_SCREENS") is { Length: > 0 } d ? d : Path.Combine(repo, "TestResults", "screens");
        Directory.CreateDirectory(screens);
        void Picture(AutomationElement w, string name)
        {
            Thread.Sleep(500);
            PageScreenshots.Save(new IntPtr(w.Current.NativeWindowHandle), Path.Combine(screens, name + ".png"));
        }
        var psi = new ProcessStartInfo(app.Exe) { UseShellExecute = false };
        psi.Environment["GUFOMANAGER_TEST_ROOT"] = root;
        psi.Environment["PATH"] = Path.Combine(repo, "tests", "FakeGufo", "bin", config, "net10.0") + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");   // where a new copy finds Gufo
        psi.Environment["FAKE_GUFO_FIXTURES"] = Path.Combine(repo, "tests", "GufoManager.Tests", "Fixtures", "gufo-0.40.0");   // its catalog has nothing installed
        using var p = Process.Start(psi)!;
        try
        {
            // The first start: what it found, then what it's for. Skip changes nothing.
            var found = Wait(() => Dialog(p.Id, "Gufo Manager: what it found"), 90);
            Assert.True(found is not null, "The first start's summary didn't show. " + Log(root));
            Press(found!, "OK, close what Gufo Manager found");
            var w = Wait(() => Dialog(p.Id, "What will you use Gufo for?"), 30);
            Assert.True(w is not null, "The first start didn't ask what it's for. " + Log(root));
            Picture(w!, "First-start-1");
            foreach (var use in new[] { "Chatting", "Documents" })
                ((TogglePattern)AppUnderTest.Find(w!, use, ControlType.CheckBox)!.GetCurrentPattern(TogglePattern.Pattern)).Toggle();
            Assert.True(Wait(() => AppUnderTest.Find(w!, "Create and download", ControlType.Button)) is not null, "Nothing to download on a PC without models");
            Picture(w!, "First-start-2");
            Press(w!, "Skip");
            var window = Wait(() => Dialog(p.Id, "Gufo Manager"));
            Assert.True(window is not null, "No main window after Skip. " + Log(root));
            Assert.True(Wait(() => File.Exists(Path.Combine(root, "settings.json")) ? window : null) is not null, "The settings weren't saved");
            Assert.Equal("", Groups(root));

            // New group > Starter groups > Voice, without the large text model (so it doesn't depend on the PC's free space).
            var voice = OpenStarter(window!, p.Id, "Voice...");
            Picture(voice, "Starter-group-downloads");
            var chat = AppUnderTest.Find(voice, "Chat model", ControlType.ComboBox);
            Assert.True(chat is not null, "No chat model in the Voice starter");
            ((ExpandCollapsePattern)chat!.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
            var leave = Wait(() => AppUnderTest.Find(chat, "Leave out", ControlType.ListItem));
            Assert.True(leave is not null, "The download can't be left out");
            ((SelectionItemPattern)leave!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            ((ExpandCollapsePattern)chat.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Collapse();
            Assert.Equal("", Groups(root));
            Press(voice, "Create and download");
            Assert.True(Wait(() => AppUnderTest.Find(window!, "More for Voice", ControlType.Button)) is not null, "The group isn't on the Run page. " + Log(root));
            Assert.True(Wait(() => AppUnderTest.Find(window!, "Stopped  ·  2 models not downloaded", ControlType.Text)) is not null, "The card doesn't say its models aren't downloaded");
            Picture(window!, "Starter-group-made");
            Assert.Equal("Voice", Groups(root));
            Press(window!, "Undo");
            Assert.True(Wait(() => Groups(root).Length == 0 ? window : null) is not null, "Undo left the group");
            Assert.False(p.HasExited, "Gufo Manager closed. " + Log(root));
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
