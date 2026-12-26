using System.Text.RegularExpressions;

namespace GufoManager.Tests;

/// <summary>
/// 0.25.0: every command of the app's view models has a Ctrl+K entry (MainViewModel.Commands.cs), or is listed
/// here with the reason it hasn't. A new [RelayCommand] fails this test until it is added to one or the other,
/// so the command search doesn't fall behind the buttons again.
/// </summary>
public class CommandSearchCoverageTests
{
    private const string Row = "acts on a row, card or item the user picks first";
    private const string InPage = "a step inside what the page shows (a form, a chat, a banner, a running job)";

    /// <summary>Commands without a Ctrl+K entry of their own, and why.</summary>
    private static readonly Dictionary<string, string> NotInSearch = new()
    {
        ["BackToServers"] = "the back link on a server's own page; Go to Server opens the list",
        ["ShowOtherDevices"] = "a link on Connect > On this PC; Ctrl+K has Connect: other devices",
        ["ShowConnections"] = "a link on Connect > Other devices; Ctrl+K has What agents may do",
        ["EditPrograms"] = "the Programs without a connection row's Edit button on Connect; What agents may do is listed",
        ["EditExisting"] = "the Existing devices row's Edit button on Connect; What agents may do is listed",
        // Redesign: per row or per card; Ctrl+K lists the pages, the groups (Switch to) and New group.
        ["DuplicateGroup"] = "a group card's menu",
        ["MakeDefaultSetup"] = "a server page's Setup... menu (per setup)",
        ["CopySetup"] = "a server page's Setup... menu (per setup)",
        ["DeleteSetup"] = "a server page's Setup... menu (per setup)",
        ["AutoPortSetup"] = "a server page's Reset to automatic link (per setup)",
        ["StopTask"] = "a button on a task on the Work page; Stop all tasks is listed",
        ["OpenWorkRequests"] = "a button on a task on the Work page",
        ["Answer"] = "the buttons of a question on the Run page",
        ["ToggleStartupGroup"] = "a group card's menu",
        ["RenameGroup"] = "a group card's menu",
        ["DeleteGroup"] = "a group card's menu (with Undo)",
        ["UseRecommended"] = "a button in a server's Settings (per setup, with Undo)",
        ["MoveToGufo"] = Row, ["MoveBack"] = Row, ["OpenOwnSettings"] = Row + " (Bring your own model is listed)",
        ["LookOnThisPc"] = "a button under Get models; Find models on this PC is listed",
        ["EditGroup"] = "a group card's Edit button",
        ["MoveGroupUp"] = "a group card's menu",
        ["MoveGroupDown"] = "a group card's menu",
        ["ExportGroup"] = "a group card's menu",
        ["ClearActivity"] = "the Activity page's Clear button, which asks first",
        ["OpenBenchmarks"] = "a server's Benchmarks tab (Go to Benchmarks is listed)",
        ["OpenSetup"] = "a Ready to run row's settings arrow",
        ["RunReady"] = "a Ready to run row's Run button",
        ["StopCard"] = "a Running card's Stop button",
        ["OpenRunning"] = "a Running row's \"...\" menu (test chat, settings, log, copy...)",
        ["ShowAllReady"] = "the \"Show all N\" link under Ready to run",
        ["GetModels"] = "the Run page's empty state; Go to Models is listed",
        // Rows, cards and items.
        ["NewMcpToken"] = "replaces the MCP token, cutting off connected apps: kept to its own button beside Copy token on purpose",
        ["OpenServers"] = "the Gateway's empty state button; Ctrl+K already lists the Run page",
        ["StartText"] = "the Start button beside \"Start the text server to measure\" on the Hardware page; the server starts from its card too",
        ["RenameModel"] = Row + " (a model's nickname: its ... menu on Models, or Nickname beside Model in a server's Settings)", ["RenameOwn"] = Row,
        ["StartFromSettings"] = "the picked server's Start on its Settings page; the Overview cards start servers",
        ["OpenStatusItem"] = "a button on each line under the Overview's status line; it opens that line's page",
        ["SavePort"] = "needs the port typed beside it (Connect > Other devices, Port)",
        ["AddRange"] = "needs a range typed beside it (Connect > Other devices, Other devices)",
        ["RemoveRange"] = "a button on each network's own row (Connect > Other devices, Other devices)",
        ["NewKey"] = "the Existing devices row's menu on Connect",
        ["RemoveExistingKey"] = "the Existing devices row's menu on Connect",
        ["OpenRequestLog"] = "a request's button under Monitor > Requests",
        ["EditConnection"] = "a connection's row on Connect",
        ["PauseConnection"] = "a connection's row menu on Connect",
        ["RenewConnection"] = "a connection's row menu on Connect",
        ["RemoveConnection"] = "a connection's row menu on Connect",
        ["AllowConnection"] = "a connection's row on Connect, when it first connects",
        ["RefuseConnection"] = "a connection's row on Connect, when it first connects",
        ["CopyDeviceUrl"] = "a button on each address's own row (Connect > Other devices, Other devices)",
        ["CopyMcpToken"] = "a secret: copied only from beside its setting (Connect > Connections), never from search",
        ["GetSelectedModel"] = "the Download beside that Start when the model isn't downloaded; Models has the download",
        ["SelectServer"] = Row, ["OpenSettingsFor"] = Row, ["OpenLogFor"] = Row, ["CopyUrl"] = Row,
        ["BrowseEngineFolder"] = Row, ["AddEngineFromServer"] = "the Engine row of a server's Settings; Ctrl+K has Add another engine", ["BrowseExe"] = Row, ["RemoveEngine"] = Row,
        ["OpenQualityReport"] = Row, ["Repair"] = Row, ["UpdateModel"] = Row, ["DownloadModel"] = Row, ["AddPart"] = Row,
        ["RemoveModel"] = Row, ["CheckFiles"] = Row, ["OpenModelFolder"] = Row, ["RemoveQueued"] = Row, ["CancelTask"] = InPage, ["MeasureCancel"] = InPage, ["CancelMeasureMode"] = InPage, ["ToggleBlock"] = Row, ["ClearRecent"] = InPage, ["ClearSeen"] = InPage, ["CancelSwitch"] = InPage, ["CopyBenchResults"] = InPage, ["ClearSpeedHistory"] = InPage, ["CancelFind"] = InPage,
        ["AddFoundModel"] = Row, ["AddOwnServer"] = Row, ["BrowseDrafter"] = Row, ["BrowseMmproj"] = Row, ["ClearMmproj"] = Row,
        ["OpenOwnFolder"] = Row, ["RemoveOwn"] = Row, ["RemoveOwnFolder"] = Row,
        ["ViewLog"] = Row, ["Stop"] = Row, ["Start"] = Row, ["Undo"] = Row, ["Manage"] = Row, ["Forget"] = Row,
        ["Rollback"] = "takes the kept version, picked from Previous versions",

        // Covered by another entry.
        ["Toggle"] = "the Start/Stop <server> entries built from the tray's server list",
        ["Check"] = "\"Check for Gufo updates\" runs the same check",
        ["Diagnose"] = "\"Check this PC\" runs gufo diagnose",
        ["OpenCommandSearch"] = "opens the command search itself",

        // Steps inside a page.
        ["SendChat"] = InPage, ["StopChat"] = InPage, ["NewChat"] = InPage, ["CompareChat"] = InPage,
        ["HideOutput"] = InPage, ["Cancel"] = InPage, ["CancelSchedule"] = InPage, ["DismissSpeedDrop"] = InPage,
        ["RollBackAfterSlowdown"] = InPage, ["UndoStop"] = InPage, ["ExportLogLines"] = InPage,
        ["Browse"] = InPage, ["BrowseGufo"] = InPage, ["BrowseModels"] = InPage, ["BrowseGguf"] = InPage,
        ["BrowseHf"] = InPage, ["BrowseCache"] = InPage, ["BrowseLogs"] = InPage, ["RefreshModels"] = InPage,
        ["ResetContext"] = InPage, ["ResetSessions"] = InPage, ["ToggleMemoryTable"] = InPage, ["Act"] = InPage, ["UseMemoryCell"] = InPage, ["ResetSpeedUp"] = InPage, ["ResetToGufoDefaults"] = InPage,
        ["QualityCancel"] = InPage, ["QualityCopyData"] = InPage, ["QualityShowRaw"] = Row, ["QualityDelete"] = Row,
        ["OpenQuestion"] = Row,
        ["DownloadMtpFile"] = InPage, ["CheckModelFiles"] = InPage, ["ActOnModelNotice"] = InPage, ["ForgetKind"] = Row, ["DismissChanges"] = InPage, ["OpenModelQuality"] = InPage, ["OpenStopGuide"] = InPage, ["VoteBlind"] = InPage, ["FixAppFinding"] = Row,         ["ResetToDefaults"] = "resets every setting: kept to its own button on the Settings page on purpose",
        ["FixEnvironment"] = "changes the user's environment variables: kept to its own button on the Help page on purpose",
    };

    private static string ViewModelsDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var vm = Path.Combine(d.FullName, "src", "GufoManager.App", "ViewModels");
            if (Directory.Exists(vm)) return vm;
        }
        throw new DirectoryNotFoundException("src/GufoManager.App/ViewModels not found above the test output");
    }

    /// <summary>The names the toolkit gives the commands: the method's name without "Async", as in SaveGroup.</summary>
    internal static SortedSet<string> CommandNames(string source)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(source,
                     @"\[(?:CommunityToolkit\.Mvvm\.Input\.)?RelayCommand(?:\([^\]]*\))?\]\s*(?:\[[^\]]*\]\s*)*(?:(?:private|public|internal|protected|static|async|partial)\s+)+[\w<>?,.\[\] ]+?\s+(\w+)\s*\("))
        {
            var name = m.Groups[1].Value;
            if (name.EndsWith("Async", StringComparison.Ordinal)) name = name[..^5];
            names.Add(name);
        }
        return names;
    }

    private static SortedSet<string> AllCommands()
    {
        var all = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.GetFiles(ViewModelsDir(), "*.cs"))
            all.UnionWith(CommandNames(File.ReadAllText(file)));
        return all;
    }

    [Fact]
    public void FindsTheCommandsOfASource()
    {
        var names = CommandNames("""
            [RelayCommand] private void Diagnose() => x;
            [RelayCommand(CanExecute = nameof(CanUpdate))]
            private async Task UpdateAsync() { }
            [CommunityToolkit.Mvvm.Input.RelayCommand] private void OpenCommandSearch() { }
            private void NotACommand() { }
            """);
        Assert.Equal(new[] { "Diagnose", "OpenCommandSearch", "Update" }, names);
    }

    [Fact]
    public void EveryCommandHasACtrlKEntryOrAReason()
    {
        var palette = File.ReadAllText(Path.Combine(ViewModelsDir(), "MainViewModel.Commands.cs"));
        var all = AllCommands();
        Assert.True(all.Count > 80, $"only {all.Count} commands found; has the scan stopped matching?");
        var missing = all.Where(n => !NotInSearch.ContainsKey(n) && !Regex.IsMatch(palette, $@"\b{n}Command\b")).ToList();
        Assert.True(missing.Count == 0,
            "These commands have no Ctrl+K entry in MainViewModel.Commands.cs. Add one, or add them to NotInSearch with the reason: " +
            string.Join(", ", missing));
    }

    [Fact]
    public void TheReasonsNameOnlyCommandsThatExist()
    {
        var all = AllCommands();
        var stale = NotInSearch.Keys.Where(n => !all.Contains(n)).ToList();
        Assert.True(stale.Count == 0, "NotInSearch names commands that no longer exist: " + string.Join(", ", stale));
    }

    [Fact]
    public void ACommandWithAnEntryIsNotAlsoExcused()
    {
        var palette = File.ReadAllText(Path.Combine(ViewModelsDir(), "MainViewModel.Commands.cs"));
        var both = NotInSearch.Keys.Where(n => Regex.IsMatch(palette, $@"\b{n}Command\b")).ToList();
        Assert.True(both.Count == 0, "These have a Ctrl+K entry, so take them out of NotInSearch: " + string.Join(", ", both));
    }
}
