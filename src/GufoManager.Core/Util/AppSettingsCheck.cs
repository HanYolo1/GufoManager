using System.Text.RegularExpressions;

namespace GufoManager.Core.Util;

/// <summary>A Gufo server as the check sees it: where it listens, the model it serves, its context.</summary>
/// <param name="NameKnown">0.59.2: whether <paramref name="Model"/> is the name the server answers to (it runs, or ran
/// it before); a stopped server's install id isn't, so the file's model name isn't compared then.</param>
public sealed record CheckServer(string Name, int Port, string Model, bool Running, int? Context, bool NameKnown = true);

/// <summary>An app settings file the check reads (never writes).</summary>
public sealed record AppConfigFile(string App, string Path);

/// <summary>What the check found in one app's file. <paramref name="Problem"/> ones stop the app from working.</summary>
public sealed record AppFinding(string App, string Path, bool Problem, string Text)
{
    public string Line => $"{App}: {Text}";
    /// <summary>0.55.0: the app one-click Connect can fix, for a problem in a file it writes (else null).</summary>
    public string? FixApp => Problem && !Text.StartsWith("Gufo Manager's tools", StringComparison.Ordinal) ? AppConnect.IdForCheckedApp(App) : null;
    /// <summary>Only the app's first finding shows Fix (one Fix per app); set by the page.</summary>
    public bool FirstForApp { get; init; } = true;
    public bool CanFix => FixApp is not null && FirstForApp;
    public override string ToString() => Line;
}

/// <summary>
/// 0.34.0: do the apps set up for Gufo still match the servers? Reads each app's own settings file, finds the local
/// addresses in it and checks each against the servers: is there still a Gufo server on that port, does the file name
/// the model it serves (Gufo refuses requests for any other model: "model '...' is not served by this process"), is
/// the context the app was told no larger than the server's, and do Gufo Manager's tools (MCP) point at the port the
/// endpoint uses now. Read only: the check never changes these files (0.55.0: Fix goes through one-click Connect).
/// </summary>
public static class AppSettingsCheck
{
    /// <summary>The files the check reads, for the apps Connect apps sets up.</summary>
    public static IReadOnlyList<AppConfigFile> Files(string home, string? appData, string hermesConfig, string copilotHome) => new[]
    {
        new AppConfigFile("VS Code", System.IO.Path.Combine(appData ?? System.IO.Path.Combine(home, "AppData", "Roaming"), "Code", "User", "chatLanguageModels.json")),
        new AppConfigFile("GitHub Copilot", System.IO.Path.Combine(copilotHome, "providers.json")),
        new AppConfigFile("GitHub Copilot (tools)", System.IO.Path.Combine(copilotHome, "mcp-config.json")),
        new AppConfigFile("Continue", System.IO.Path.Combine(home, ".continue", "config.yaml")),
        new AppConfigFile("Hermes", hermesConfig),
        new AppConfigFile("OpenCode", System.IO.Path.Combine(home, ".config", "opencode", "opencode.json")),
        new AppConfigFile("Cline", System.IO.Path.Combine(home, ".cline", "data", "settings", "models.json")),
        new AppConfigFile("OpenClaw", System.IO.Path.Combine(home, ".openclaw", "openclaw.json")),
        new AppConfigFile("LM Studio (tools)", System.IO.Path.Combine(home, ".lmstudio", "mcp.json")),
    };

    private static readonly Regex LocalUrl = new(
        @"(?:https?://)?(?:127\.0\.0\.1|localhost|\[::1\]):(?<port>\d{2,5})(?<path>/[A-Za-z0-9_\-./]*)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ContextKey = new(
        @"""?(?:maxInputTokens|maxContextWindowTokens|maxPromptTokens|contextWindow|context_length|contextLength|context)""?\s*:\s*(?<n>\d{3,8})",
        RegexOptions.CultureInvariant);

    /// <summary>How far around an address to look for the words that belong to its entry.</summary>
    private const int Near = 600;

    private static string Around(string text, int at, int before, int after) =>
        text.Substring(Math.Max(0, at - before), Math.Min(text.Length, at + after) - Math.Max(0, at - before));

    /// <summary>A key that opens another entry: "name": { in JSON, or a "name:" line with nothing after it in YAML.</summary>
    private static readonly Regex EntryStart = new(@"""[^""\r\n]+""\s*:\s*\{|^[ \t]*-?[ \t]*[\w.\-]+:[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>Whether the address at <paramref name="at"/> belongs to Gufo Manager's own MCP entry (and not a later one).</summary>
    private static bool InGufoManagerEntry(string text, int at)
    {
        int key = text.LastIndexOf(Mcp.McpServer.Name, at, StringComparison.OrdinalIgnoreCase);
        if (key < 0 || at - key > 300) return false;
        // Between the key and the address no other entry may start.
        return !EntryStart.IsMatch(text[(key + Mcp.McpServer.Name.Length)..at]);
    }

    /// <summary>
    /// 0.42.0 (move file): what an app's settings file uses Gufo for, as short names ("Text model", "Gufo Manager's
    /// tools"): the servers whose ports it names, and Gufo Manager's MCP entry. No paths, no other content.
    /// </summary>
    public static List<string> Uses(string text, IReadOnlyList<CheckServer> servers, int mcpPort)
    {
        var uses = new List<string>();
        foreach (Match m in LocalUrl.Matches(text))
        {
            int port = int.Parse(m.Groups["port"].Value, System.Globalization.CultureInfo.InvariantCulture);
            string? use = m.Groups["path"].Value.StartsWith("/mcp", StringComparison.OrdinalIgnoreCase)
                ? (InGufoManagerEntry(text, m.Index) ? "Gufo Manager's tools" : null)
                : servers.FirstOrDefault(sv => sv.Port == port)?.Name;
            if (use is not null && !uses.Contains(use)) uses.Add(use);
        }
        return uses;
    }

    public static List<AppFinding> Check(AppConfigFile file, string text, IReadOnlyList<CheckServer> servers, int mcpPort)
    {
        var found = new List<AppFinding>();
        void Add(bool problem, string what) { if (found.All(f => f.Text != what)) found.Add(new AppFinding(file.App, file.Path, problem, what)); }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in LocalUrl.Matches(text))
        {
            int port = int.Parse(m.Groups["port"].Value, System.Globalization.CultureInfo.InvariantCulture);
            var path = m.Groups["path"].Value;
            if (!seen.Add($"{port}{path}")) continue;
            if (path.StartsWith("/mcp", StringComparison.OrdinalIgnoreCase))
            {
                if (!InGufoManagerEntry(text, m.Index)) continue;   // another MCP server
                if (port == mcpPort) Add(false, "Gufo Manager's tools (MCP) are set up at the right address.");
                else Add(true, $"Gufo Manager's tools (MCP) are set to port {port}, but Gufo Manager's MCP endpoint is on port {mcpPort} now. Copy its MCP setting again.");
                continue;
            }
            var server = servers.FirstOrDefault(s => s.Port == port);
            var near = Around(text, m.Index, Near, Near);
            if (server is null)
            {
                if (near.Contains("gufo", StringComparison.OrdinalIgnoreCase))
                    Add(true, $"points at port {port}, where there's no Gufo server any more. Copy its settings again from the server it should use.");
                continue;
            }
            if (!server.NameKnown)
                Add(false, $"uses {server.Name} (port {port}), which is stopped now. Its model name is checked once it runs.");
            else if (server.Model.Length > 0 && !text.Contains(server.Model, StringComparison.OrdinalIgnoreCase))
                Add(true, $"uses {server.Name} (port {port}) but doesn't name the model it serves, {server.Model}. Gufo refuses requests for any other model: connect it again, or copy its settings again.");
            else
                Add(false, $"uses {server.Name} (port {port}, {server.Model})" + (server.Running ? "." : ", which is stopped now."));
            if (server.Context is { } ctx && ctx > 0)   // 0: not known, nothing to compare
                foreach (Match c in ContextKey.Matches(near))
                {
                    int told = int.Parse(c.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
                    if (told > ctx)
                    {
                        Add(true, $"was told the model's context is {told:N0} tokens, but {server.Name} runs with {ctx:N0}. Long conversations will fail: connect it again, or copy its settings again.");
                        break;
                    }
                }
        }
        return found;
    }

    /// <summary>Every file that exists, checked; files that mention no local address are left out.</summary>
    public static List<AppFinding> CheckAll(IEnumerable<AppConfigFile> files, IReadOnlyList<CheckServer> servers, int mcpPort)
    {
        var all = new List<AppFinding>();
        foreach (var f in files)
        {
            string text;
            try
            {
                if (!File.Exists(f.Path) || new FileInfo(f.Path).Length > 4 * 1024 * 1024) continue;
                text = File.ReadAllText(f.Path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            all.AddRange(Check(f, text, servers, mcpPort));
        }
        return all;
    }

    /// <summary>A short line for a notification: the problems, one per app.</summary>
    public static string Summary(IEnumerable<AppFinding> problems) =>
        string.Join(" ", problems.GroupBy(p => p.App).Select(g => g.First().Line));
}
