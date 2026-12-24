using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Windows.Automation;

namespace GufoManager.UiTests;

/// <summary>
/// Starts the built Gufo Manager once as a test copy (GUFOMANAGER_TEST_ROOT in a temp folder, the fake gufo.exe,
/// a text server on an unused port, no update checks, no MCP) and closes it with --quit afterwards.
/// Nothing is clicked that changes anything: the tests only open pages and look.
/// </summary>
public sealed class AppUnderTest : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("gm-ui").FullName;
    public string Exe { get; }
    public Process Process { get; }
    public AutomationElement Window { get; }

    public AppUnderTest()
    {
        var repo = RepoRoot();
        var config = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}") ? "Debug" : "Release";
        // GUFOMANAGER_UI_EXE: a copy in a short folder (WPF's pen support can't load from paths over 260 characters).
        Exe = Environment.GetEnvironmentVariable("GUFOMANAGER_UI_EXE") is { Length: > 0 } e ? e
            : Path.Combine(repo, "src", "GufoManager.App", "bin", config, "net10.0-windows", "win-x64", "GufoManager.exe");
        var fakeDir = Path.Combine(repo, "tests", "FakeGufo", "bin", config, "net10.0");
        if (!File.Exists(Exe)) throw new FileNotFoundException("Build the app first", Exe);
        if (!File.Exists(Path.Combine(fakeDir, "gufo.exe"))) throw new FileNotFoundException("Build tests/FakeGufo first", fakeDir);
        // 0.59.4: GUFOMANAGER_UI_GUFO copies the fake gufo to that folder and uses it there, so the pictures show a
        // normal Gufo folder (C:\Gufo on CI) instead of the build path. Set only on CI's throwaway machines: never
        // point it at a real Gufo folder, since its files are overwritten.
        if (Environment.GetEnvironmentVariable("GUFOMANAGER_UI_GUFO") is { Length: > 0 } shown)
        {
            foreach (var f in Directory.EnumerateFiles(fakeDir, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(shown, Path.GetRelativePath(fakeDir, f));
                // The same file from an earlier step is left alone: a fake server from that step may still have it open.
                var a = new FileInfo(f); var b = new FileInfo(to);
                if (b.Exists && b.Length == a.Length && b.LastWriteTimeUtc == a.LastWriteTimeUtc) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(f, to, overwrite: true);
            }
            fakeDir = shown;
        }

        var local = Path.Combine(Root, "Local", "GufoManager");
        var settings = new Dictionary<string, object?>
        {
            ["GufoDir"] = fakeDir,
            ["ModelsDir"] = Path.Combine(Root, "models"),
            ["HfHome"] = Path.Combine(Root, "hf"),
            ["LogDir"] = Path.Combine(local, "logs"),
            ["CheckForUpdatesOnStart"] = false,
            ["CheckForAppUpdates"] = false,
            ["ShowNotifications"] = false,
            ["HideProblemNotices"] = true,
            ["McpEnabled"] = false,
            // Redesign: settings already in the setups layout, so the first start keeps these servers and groups
            ["Layout"] = 2,
            ["Servers"] = new[] { new Dictionary<string, object?> { ["Id"] = "text", ["Name"] = "Test text", ["Kind"] = "Llm", ["Model"] = "qwen27-q8", ["Port"] = 39281 } },
        };
        // 0.59.1: GUFOMANAGER_BUSY=1 (with FAKE_GUFO_SERVE=1, so the fake gufo answers) is the busy case for the pictures:
        // three servers that start on their own, a fourth that stays stopped, and a week of usage.
        if (Environment.GetEnvironmentVariable("GUFOMANAGER_BUSY") == "1")
        {
            Dictionary<string, object?> Server(string id, string name, string kind, string model, int port, bool auto) => new()
            { ["Id"] = id, ["Name"] = name, ["Kind"] = kind, ["Model"] = model, ["Port"] = port, ["StartAutomatically"] = auto };
            // One of the user's own models: a GGUF with just its header.
            var own = Path.Combine(Root, "own", "My-Qwen4-fine-tune-Q8_0.gguf");
            Directory.CreateDirectory(Path.GetDirectoryName(own)!);
            using (var w = new BinaryWriter(File.Create(own)))
            {
                void Text(string s) { var b = System.Text.Encoding.UTF8.GetBytes(s); w.Write((ulong)b.Length); w.Write(b); }
                w.Write("GGUF"u8); w.Write(3u); w.Write(0ul); w.Write(1ul);
                Text("general.architecture"); w.Write(8u); Text("qwen4moe");
            }
            // The text server's model, with the header its memory and recommended settings are worked out from.
            var weights = Path.Combine(Root, "models", "qwen27-q8", "Qwen3.8-27B-UD-Q8_K_XL.gguf");
            Directory.CreateDirectory(Path.GetDirectoryName(weights)!);
            using (var w = new BinaryWriter(File.Create(weights)))
            {
                void Text(string s) { var b = System.Text.Encoding.UTF8.GetBytes(s); w.Write((ulong)b.Length); w.Write(b); }
                var numbers = new (string Key, uint Value)[] { ("block_count", 64), ("context_length", 262144), ("embedding_length", 5120), ("attention.head_count", 40),
                    ("attention.head_count_kv", 8), ("attention.key_length", 128), ("attention.value_length", 128), ("full_attention_interval", 4) };
                w.Write("GGUF"u8); w.Write(3u); w.Write(0ul); w.Write((ulong)numbers.Length + 1);
                Text("general.architecture"); w.Write(8u); Text("qwen38");
                foreach (var (key, value) in numbers) { Text("qwen38." + key); w.Write(4u); w.Write(value); }
            }
            File.WriteAllText(Path.Combine(Root, "models", "installed.json"),
                """{"schema":1,"models":[{"id":"qwen27-q8","components":[{"role":"weights","entry":"Qwen3.8-27B-UD-Q8_K_XL.gguf"}]}]}""");
            settings["MeasuredGpuBytes"] = new Dictionary<string, long> { ["qwen27-q8"] = 33_300_000_000 };
            settings["MeasuredGpuShapes"] = new Dictionary<string, string> { ["qwen27-q8"] = "32768x1" };
            settings["OwnModels"] = new[] { new Dictionary<string, object?> { ["Id"] = "own1", ["Name"] = "My Qwen4 fine-tune", ["Path"] = own } };
            settings["Servers"] = new[]
            {
                Server("text", "Test text", "Llm", "qwen27-q8", 39281, true),
                Server("asr", "Speech", "Asr", "qwen3-asr", 39282, true),
                Server("embed", "Embeddings", "Embedding", "embeddinggemma-2", 39283, true),
                Server("image", "Pictures", "Image", "qwen-image-2.1-turbo", 39284, false),
                // 0.59.2: a long GGUF file name, stopped, to show it ends in an ellipsis instead of being cut mid-letter
                Server("gguf", "Fine-tune", "Llm", @"C:\Models\Qwen3.8-27B-TURBO-Fable-Cold-Fusion-735-IQ4_XS-imatrix-v2.gguf", 39285, false),
            };
            // 0.59.2: a nickname, shown on the text card, in the sidebar and in Usage
            settings["ModelNicknames"] = new Dictionary<string, string> { ["qwen27-q8"] = "Qwen 27 Main" };   // moved onto its setup at start
            // 0.61.0: the Gateway on, with other devices allowed (own network and a VPN range, a sample key)
            settings["GatewayEnabled"] = true;
            settings["GatewayStartOnDemand"] = true;
            settings["GatewayStartAny"] = true;
            settings["GatewayPort"] = GatewayPort;
            settings["GatewayNetwork"] = true;
            // Agent tools on: programs may start models with the token, and so may devices with the shared key
            settings["McpEnabled"] = true;
            settings["McpPort"] = 39291;
            settings["McpControl"] = true;
            settings["McpTokenRequired"] = true;
            settings["GatewayMcp"] = true;
            settings["GatewayMcpControl"] = true;
            settings["GatewayRanges"] = new[] { "100.64.0.0/10 NetBird" };
            Directory.CreateDirectory(local);
            var rows = new List<object>();
            for (int d = 0; d < 7; d++)
            {
                var day = DateTime.Today.AddDays(-d).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                rows.Add(new { Day = day, Server = "Text: qwen27-q8", Client = "Code", Requests = 120 + 17 * d, PromptTokens = 900_000L + 40_000L * d, GeneratedTokens = 80_000L + 5_000L * d, DecodeSeconds = 2_600.0, TimedTokens = 80_000L });
                rows.Add(new { Day = day, Server = "Text: qwen27-q8", Client = "hermes", Requests = 35 + 3 * d, PromptTokens = 210_000L, GeneratedTokens = 21_000L, DecodeSeconds = 700.0, TimedTokens = 21_000L });
                rows.Add(new { Day = day, Server = "Embeddings: embeddinggemma-2", Client = "Code", Requests = 400 + 9 * d, PromptTokens = 160_000L, GeneratedTokens = 0L, DecodeSeconds = 0.0, TimedTokens = 0L });
            }
            File.WriteAllText(Path.Combine(local, "usage.json"), JsonSerializer.Serialize(rows));
            // Redesign: two groups and some activity, for the Run and Activity pages
            settings["Groups"] = new[]
            {
                new Dictionary<string, object?> { ["Id"] = "voice", ["Name"] = "Voice chat", ["Models"] = new[] { "text", "asr" } },
                new Dictionary<string, object?> { ["Id"] = "coding", ["Name"] = "Coding", ["Models"] = new[] { "text", "embed" } },
                // Asks before an app starts its model (PageScreenshots answers)
                new Dictionary<string, object?> { ["Id"] = "art", ["Name"] = "Art", ["Models"] = new[] { "image" }, ["Rules"] = new Dictionary<string, object?> { ["OnDemand"] = "AskFirst" } },
            };
            var now = DateTime.Now;
            var activity = new[]
            {
                new { Time = now.AddHours(-26), Text = "Switched to Coding: started Embeddings", Problem = false },
                new { Time = now.AddHours(-5), Text = "Pictures stopped unexpectedly (out of GPU memory)", Problem = true },
                new { Time = now.AddHours(-4), Text = "Gufo updated from 0.9.1 to 0.9.2", Problem = false },
                new { Time = now.AddMinutes(-40), Text = "Connected: Hermes uses Qwen 27 Main", Problem = false },
                new { Time = now.AddMinutes(-3), Text = "Run: Speech", Problem = false },
            };
            object Step(string name, DateTime at, params object[] models) => new { Name = name, Started = at, Models = models };
            object Used(string model, int requests, int failed, long tokensIn, long tokensOut, double ms) =>
                new { Model = model, Requests = requests, Failed = failed, TokensIn = tokensIn, TokensOut = tokensOut, Milliseconds = ms };
            var t0 = DateTime.Now;
            File.WriteAllText(Path.Combine(local, "work.json"), JsonSerializer.Serialize(new object[]
            {
                new { Id = "w1", ConnectionId = "hermes", App = "Hermes", Name = "Sort the release notes", Started = t0.AddMinutes(-9), Last = t0, Ended = (DateTime?)null, State = 0, Steps = new[]
                {
                    Step("Reading the changes", t0.AddMinutes(-9), Used("Qwen 27 Main", 6, 0, 48_200, 2_100, 74_000)),
                    Step("Writing the draft", t0.AddMinutes(-4), Used("Qwen 27 Main", 3, 1, 31_000, 4_800, 102_000), Used("Embeddings", 12, 0, 9_400, 0, 1_900)),
                } },
                new { Id = "w2", ConnectionId = "hermes", App = "Hermes", Name = "", Started = t0.AddHours(-2), Last = t0.AddHours(-1.8), Ended = (DateTime?)null, State = 0, Steps = new[]
                    { Step("", t0.AddHours(-2), Used("Qwen 27 Main", 14, 0, 120_000, 9_000, 260_000)) } },
                new { Id = "w3", ConnectionId = "hermes", App = "Hermes", Name = "Check the links in the guide", Started = t0.AddDays(-1), Last = t0.AddDays(-1).AddMinutes(6), Ended = (DateTime?)t0.AddDays(-1).AddMinutes(6), State = 2, Steps = new[]
                    { Step("Opening each page", t0.AddDays(-1), Used("Qwen 27 Main", 8, 2, 60_000, 3_000, 90_000)) } },
            }));
            File.WriteAllText(Path.Combine(local, "activity.jsonl"), string.Join("\n", activity.Select(a => JsonSerializer.Serialize(a))) + "\n");
        }
        if (Environment.GetEnvironmentVariable("GUFOMANAGER_BUSY") == "1")
        {
            // Redesign: sample connections (made-up hashes: no key opens them) and the shared key from before
            Dictionary<string, object?> Conn(string id, string name, string kind, string level, string[] groups, int hash, bool paused = false) => new()
            { ["Id"] = id, ["Name"] = name, ["Kind"] = kind, ["Level"] = level, ["Groups"] = groups, ["AllModels"] = groups.Length == 0, ["KeyHash"] = new string((char)('0' + hash), 64),
              ["KeyMade"] = DateTime.UtcNow, ["Approved"] = true, ["Paused"] = paused, ["LastSeen"] = DateTime.UtcNow.AddMinutes(-12) };
            File.WriteAllText(Path.Combine(Root, "connections.json"), JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["Format"] = 1, ["ExistingKeyHash"] = new string('9', 64),
                ["Tasks"] = new { FromDevices = true, Agents = new[] { new { Name = "Codex", Path = Exe } }, Folders = new[] { @"C:\Projects\notes", @"C:\Projects\notes\drafts" }, ChangeFolders = new[] { @"C:\Projects\notes" } },
                ["Connections"] = new[]
                {
                    Conn("phone", "My phone", "Device", "Start", new[] { "voice", "coding" }, 1),
                    Conn("laptop", "Laptop", "Device", "Use", Array.Empty<string>(), 2, paused: true),
                    Conn("hermes", "Hermes", "Agent", "Start", new[] { "coding" }, 3),
                },
            }));
        }
        File.WriteAllText(Path.Combine(Root, "settings.json"), JsonSerializer.Serialize(settings));

        var psi = new ProcessStartInfo(Exe) { UseShellExecute = false };
        psi.Environment["GUFOMANAGER_TEST_ROOT"] = Root;
        Process = Process.Start(psi)!;
        Window = WaitForWindow(TimeSpan.FromSeconds(90));
    }

    private AutomationElement WaitForWindow(TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (Process.HasExited) throw new InvalidOperationException($"Gufo Manager exited at start (code {Process.ExitCode}). {ErrorLog()}");
            Process.Refresh();
            if (Process.MainWindowHandle != IntPtr.Zero)
            {
                var w = AutomationElement.FromHandle(Process.MainWindowHandle);
                // The main window, not a dialog in front of it.
                if (w.Current.Name == "Gufo Manager" && Find(w, "Run", ControlType.TabItem) is not null) return w;
            }
            Thread.Sleep(500);
        }
        throw new TimeoutException("Gufo Manager's window didn't appear. " + ErrorLog());
    }

    public string ErrorLog()
    {
        var path = Path.Combine(Root, "Local", "GufoManager", "errors.log");
        return File.Exists(path) ? "errors.log:\n" + File.ReadAllText(path) : "";
    }

    public const int GatewayPort = 39290;

    public static AutomationElement? Find(AutomationElement root, string name, ControlType? type = null)
    {
        Condition c = new PropertyCondition(AutomationElement.NameProperty, name);
        if (type is not null) c = new AndCondition(c, new PropertyCondition(AutomationElement.ControlTypeProperty, type));
        return root.FindFirst(TreeScope.Descendants, c);
    }

    /// <summary>
    /// 0.59.0: the Run page is a list; each server opens its own page (Settings, Log, Benchmarks, Test chat) with a
    /// way back. "Overview" goes back to the list; any other name opens the test server's page on that tab.
    /// </summary>
    /// <summary>
    /// Redesign: a sidebar page, and for Connect and Settings one of its views ("On this PC" or "Other devices";
    /// "Options" or "Updates"). Without a view those two open their first one.
    /// </summary>
    public void OpenPage(string page, string? sub = null)
    {
        if (page == "Run") { OpenServerPage(sub ?? "Overview"); return; }
        var tab = SidebarTab(page);
        ((SelectionItemPattern)tab.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(400);
        sub ??= page switch { "Connect" => "On this PC", "Settings" => "Options", "Monitor" => "Live", _ => null };
        if (sub is not null && Find(Window, sub, ControlType.RadioButton) is { } view)
            ((SelectionItemPattern)view.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(400);
    }

    /// <summary>A sidebar page's tab. Right after the window is resized it can be missing for a moment.</summary>
    private AutomationElement SidebarTab(string page)
    {
        for (int i = 0; i < 40; i++)
        {
            if (Process.HasExited) throw new InvalidOperationException($"Gufo Manager closed by itself (code {Process.ExitCode}). {ErrorLog()}");
            if (Find(Window, page, ControlType.TabItem) is { } tab) return tab;
            Thread.Sleep(250);
        }
        throw new TimeoutException($"The sidebar's {page} didn't show for 10 seconds. {ErrorLog()}");
    }

    /// <summary>Redesign: a text model's settings button on the Run page (a "Ready to run" row's ›).</summary>
    private AutomationElement? TextModelButton()
    {
        var buttons = Window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))
            .Cast<AutomationElement>().Where(b => b.Current.Name.StartsWith("More for ", StringComparison.Ordinal)).ToList();
        return buttons.FirstOrDefault(b => b.Current.Name.Contains("wen", StringComparison.Ordinal)) ?? buttons.FirstOrDefault();
    }

    public void OpenServerPage(string sub)
    {
        var tab = SidebarTab("Run");
        ((SelectionItemPattern)tab.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(400);
        if (sub == "Overview")
        {
            if (Find(Window, "Back to Run", ControlType.Button) is { } back)
                ((InvokePattern)back.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            Thread.Sleep(400);
            return;
        }
        if (Find(Window, sub, ControlType.RadioButton) is null && TextModelButton() is { } open)
        {
            // A Ready to run row's "..." menu: Settings opens the model's own page
            ((InvokePattern)open.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            Thread.Sleep(500);
            AutomationElement? item = null;
            for (int i = 0; i < 10 && item is null; i++) { item = Find(AutomationElement.RootElement, "Settings", ControlType.MenuItem); if (item is null) Thread.Sleep(200); }
            if (item is not null) ((InvokePattern)item.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            Thread.Sleep(600);
        }
        if (Find(Window, sub, ControlType.RadioButton) is { } segment)
            ((SelectionItemPattern)segment.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(400);
    }

    public static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "GufoManager.sln"))) return d.FullName;
        throw new DirectoryNotFoundException("GufoManager.sln not found");
    }

    public void Dispose()
    {
        try
        {
            if (!Process.HasExited)
            {
                var psi = new ProcessStartInfo(Exe, "--quit") { UseShellExecute = false };
                psi.Environment["GUFOMANAGER_TEST_ROOT"] = Root;
                Process.Start(psi)?.WaitForExit(30_000);
                if (!Process.WaitForExit(30_000)) Process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception) { }
        try { Directory.Delete(Root, true); } catch (Exception) { }
    }
}

[CollectionDefinition("app")]
public sealed class AppCollection : ICollectionFixture<AppUnderTest> { }

[Collection("app")]
public class SmokeTests(AppUnderTest app)
{
    /// <summary>Each page, and a control that's always on it.</summary>
    public static TheoryData<string, string> Pages => new()
    {
        { "Run", "Search installed models" },
        { "Run", "New group" },
        { "Models", "Get models" },
        { "Connect", "About connected apps" },
        { "Work", "About agents' tasks" },
        { "Monitor", "Requests so far" },
        { "Settings", "Reset to defaults..." },
        { "Help", "Copy diagnostics" },
    };

    /// <summary>Redesign: the views inside a page (Connect's Other devices is the Gateway; Settings' Updates).</summary>
    public static TheoryData<string, string, string> PageViews => new()
    {
        { "Connect", "Connections", "Add a connection..." },
        { "Connect", "Other devices", "About the Gateway" },
        { "Monitor", "Requests", "Search requests" },
        { "Monitor", "Speed", "About benchmarks" },
        { "Monitor", "Usage", "Clear..." },
        { "Monitor", "Hardware", "About power modes" },
        { "Monitor", "Activity", "Search activity" },
        { "Settings", "Updates", "Check now" },
        { "Settings", "Privacy", "Only allow requests from this device" },
        { "Connect", "On this PC", "About connected apps" },
        { "Settings", "Options", "Reset to defaults..." },
    };

    [Theory, MemberData(nameof(PageViews))]
    public void EveryViewOpens(string page, string view, string control)
    {
        app.OpenPage(page, view);
        AutomationElement? found = null;
        for (int i = 0; i < 20 && found is null; i++)
        {
            Thread.Sleep(250);
            found = AppUnderTest.Find(app.Window, control);
            if (found is not null && found.Current.IsOffscreen && i < 19) found = null;
        }
        Assert.False(app.Process.HasExited, $"Gufo Manager closed while opening {page}, {view}. " + app.ErrorLog());
        Assert.True(found is not null, $"\"{control}\" not found on {page}, {view}. {app.ErrorLog()}");
    }

    [Theory, MemberData(nameof(Pages))]
    public void EveryPageOpens(string page, string control)
    {
        if (page == "Run") app.OpenServerPage("Overview");
        var tab = AppUnderTest.Find(app.Window, page, ControlType.TabItem);
        Assert.NotNull(tab);
        app.OpenPage(page);
        AutomationElement? found = null;
        for (int i = 0; i < 20 && found is null; i++)
        {
            Thread.Sleep(250);
            found = AppUnderTest.Find(app.Window, control);
            if (found is not null && found.Current.IsOffscreen && i < 19) found = null;   // still the old page
        }
        Assert.False(app.Process.HasExited, "Gufo Manager closed while opening " + page + ". " + app.ErrorLog());
        Assert.True(found is not null, $"\"{control}\" not found on the {page} page. {app.ErrorLog()}");
        Assert.True(((SelectionItemPattern)tab.GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected);
    }

    /// <summary>The Run page's sub-pages, and a control on each (0.28.0: Benchmarks and Test chat).</summary>
    public static TheoryData<string, string> ServerPages => new()
    {
        { "Benchmarks", "Measure speed" },
        { "Test chat", "New chat" },
        { "Overview", "Search installed models" },
    };

    [Theory, MemberData(nameof(ServerPages))]
    public void EveryServerSubPageOpens(string subPage, string control)
    {
        app.OpenServerPage(subPage);
        if (subPage != "Overview")
            Assert.True(AppUnderTest.Find(app.Window, subPage, ControlType.RadioButton) is not null, $"no \"{subPage}\" on the server's page");
        AutomationElement? found = null;
        for (int i = 0; i < 20 && found is null; i++)
        {
            Thread.Sleep(250);
            found = AppUnderTest.Find(app.Window, control);
            if (found is not null && found.Current.IsOffscreen && i < 19) found = null;
        }
        Assert.False(app.Process.HasExited, "Gufo Manager closed while opening " + subPage + ". " + app.ErrorLog());
        Assert.True(found is not null, $"\"{control}\" not found on {subPage}. {app.ErrorLog()}");
    }

    [Fact]
    public void ButtonsOnScreenHaveNames()
    {
        var unnamed = new List<string>();
        foreach (var (page, _) in Pages.Select(r => ((string)r[0], (string)r[1])))
        {
            var tab = AppUnderTest.Find(app.Window, page, ControlType.TabItem)!;
            ((SelectionItemPattern)tab.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            Thread.Sleep(600);
            var buttons = app.Window.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            foreach (AutomationElement b in buttons)
                if (!b.Current.IsOffscreen && string.IsNullOrWhiteSpace(b.Current.Name) &&
                    b.Current.AutomationId is not ("PageUp" or "PageDown" or "LineUp" or "LineDown" or "PageLeft" or "PageRight" or "LineLeft" or "LineRight"))   // scroll bar parts
                    unnamed.Add($"{page}: button {b.Current.AutomationId} at {b.Current.BoundingRectangle}");
        }
        Assert.True(unnamed.Count == 0, "Buttons without a name:\n" + string.Join("\n", unnamed));
    }

    [Fact]
    public void NoErrorsLogged()
    {
        // Open every page first, so a page that throws while loading shows up here.
        foreach (var row in Pages)
        {
            var tab = AppUnderTest.Find(app.Window, (string)row[0], ControlType.TabItem)!;
            ((SelectionItemPattern)tab.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            Thread.Sleep(400);
        }
        Assert.False(app.Process.HasExited);
        var log = app.ErrorLog();
        Assert.DoesNotContain("Unhandled", log, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Exception", log, StringComparison.Ordinal);
    }
}
