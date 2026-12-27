using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GufoManager.Core.Settings;

namespace GufoManager.Core.Mcp;

/// <summary>How a harness reaches Gufo Manager's MCP server: the local HTTP endpoint, or the program over stdio.</summary>
/// <param name="Token">0.44.0: the MCP token when the user asks for one; HTTP settings then send it as a header
/// (stdio needs none: the program reads it from settings.json).</param>
public sealed record McpConnection(bool Http, string Url, string ExePath, string? Token = null)
{
    public const string StdioFlag = "--mcp";
    public bool SendsToken => Http && !string.IsNullOrEmpty(Token);
    public string Bearer => "Bearer " + Token;
}

/// <summary>
/// MCP settings for each harness, checked against their docs on 6 Dec 2026. Claude Code: `claude mcp add`
/// (--transport http|stdio, --scope user). VS Code with Copilot: ~/.copilot/mcp-config.json (or $COPILOT_HOME),
/// "mcpServers" with type "http" (url) or "stdio" (command, args). Hermes: config.yaml in its folder
/// (%LOCALAPPDATA%\hermes on Windows, ~/.hermes elsewhere, or $HERMES_HOME; 7 Dec 2026), "mcp_servers"
/// with url, or command and args. Continue: an mcpServers block (type streamable-http with url, or stdio with
/// command and args), as a file in a workspace's .continue/mcpServers folder or in config.yaml.
/// </summary>
public static class McpClientConfig
{
    public const string Key = McpServer.Name;

    /// <summary>The user's home folder; a test copy (GUFOMANAGER_TEST_ROOT) uses its own "Home" folder instead, so it never touches real configs.</summary>
    public static string Home => SettingsStore.TestRoot is { } root
        ? Path.Combine(root, "Home")
        : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static string CopilotConfigPath =>
        SettingsStore.TestRoot is null && Environment.GetEnvironmentVariable("COPILOT_HOME") is { Length: > 0 } ch
            ? Path.Combine(ch, "mcp-config.json")
            : Path.Combine(Home, ".copilot", "mcp-config.json");

    /// <summary>
    /// Hermes's own folder, found the way Hermes finds it: HERMES_HOME when it's set, otherwise %LOCALAPPDATA%\hermes
    /// on Windows (~/.hermes is its folder on Linux and macOS, and so inside WSL).
    /// </summary>
    public static string HermesHome(string? hermesHomeVariable, string? localAppData, string userHome)
    {
        if (hermesHomeVariable?.Trim() is { Length: > 0 } h)
        {
            h = Environment.ExpandEnvironmentVariables(h);
            if (h == "~" || h.StartsWith("~/", StringComparison.Ordinal) || h.StartsWith("~\\", StringComparison.Ordinal)) h = userHome + h[1..];
            return h;
        }
        var local = localAppData?.Trim() is { Length: > 0 } l ? l : Path.Combine(userHome, "AppData", "Local");
        return Path.Combine(local, "hermes");
    }

    /// <summary>Where Hermes's config.yaml may be, most likely first: Hermes's folder, then ~/.hermes (where older Windows setups kept it).</summary>
    public static IReadOnlyList<string> HermesConfigCandidates =>
        (SettingsStore.TestRoot is null
            ? new[] { HermesHome(Environment.GetEnvironmentVariable("HERMES_HOME"), Environment.GetEnvironmentVariable("LOCALAPPDATA"), Home), Path.Combine(Home, ".hermes") }
            : new[] { HermesHome(null, null, Home), Path.Combine(Home, ".hermes") })
        .Select(d => Path.Combine(d, "config.yaml")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The Hermes config.yaml that exists, or where Hermes would keep it when there's none yet.</summary>
    public static string HermesConfigPath => HermesConfigCandidates.FirstOrDefault(File.Exists) ?? HermesConfigCandidates[0];

    private static string Arg(string s) => s.Contains(' ') || s.Contains('"') ? "\"" + s.Replace("\"", "\\\"") + "\"" : s;

    /// <summary>YAML single-quoted string: backslashes stay as they are, a quote is doubled.</summary>
    private static string Sq(string s) => "'" + s.Replace("'", "''") + "'";

    public static string ClaudeCode(McpConnection c) => c.Http
        ? $"claude mcp add --transport http --scope user {Key} {c.Url}" + (c.SendsToken ? $" --header \"Authorization: {c.Bearer}\"" : "")
        : $"claude mcp add --transport stdio --scope user {Key} -- {Arg(c.ExePath)} {McpConnection.StdioFlag}";

    public static JsonObject CopilotEntry(McpConnection c) => c.Http
        ? WithHeader(new JsonObject { ["type"] = "http", ["url"] = c.Url, ["tools"] = new JsonArray("*") }, c)
        : new JsonObject { ["type"] = "stdio", ["command"] = c.ExePath, ["args"] = new JsonArray(McpConnection.StdioFlag), ["tools"] = new JsonArray("*") };

    private static JsonObject WithHeader(JsonObject entry, McpConnection c)
    {
        if (c.SendsToken) entry["headers"] = new JsonObject { ["Authorization"] = c.Bearer };
        return entry;
    }

    public static string Copilot(McpConnection c) =>
        new JsonObject { ["mcpServers"] = new JsonObject { [Key] = CopilotEntry(c) } }.ToJsonString(McpJson.Indented);

    public static string HermesBlock(McpConnection c) => string.Join("\n", c.Http
        ? new[] { "mcp_servers:", $"  {Key}:", $"    url: {Sq(c.Url)}" }.Concat(c.SendsToken ? new[] { "    headers:", $"      Authorization: {Sq(c.Bearer)}" } : Array.Empty<string>()).ToArray()
        : new[] { "mcp_servers:", $"  {Key}:", $"    command: {Sq(c.ExePath)}", $"    args: [{Sq(McpConnection.StdioFlag)}]" });

    public static string Hermes(McpConnection c) =>
        "# Gufo Manager's MCP server, for Hermes's config.yaml (on Windows in %LOCALAPPDATA%\\hermes)\n" + HermesBlock(c);

    /// <summary>Added: a new entry. AlreadyThere: the entry matches. Updated: the entry's address, token or command changed. CantMerge: left alone.</summary>
    public enum HermesChange { Added, AlreadyThere, Updated, CantMerge }

    /// <summary>What adding or updating Gufo Manager's Hermes entry would do: the new file text and the entry before and after (tokens hidden).</summary>
    public sealed record McpFilePlan(HermesChange Change, string? Text, string? OldEntry, string? NewEntry);

    /// <summary>The settings Gufo Manager writes in its own entry; anything else in it (enabled, timeout...) is Hermes's or yours, and kept.</summary>
    private static readonly string[] OwnedKeys = { "url", "command", "args", "headers" };

    /// <summary>A token shown as its last 4 characters, for previews.</summary>
    public static string HideTokens(string text) =>
        Regex.Replace(Regex.Replace(text, @"(Bearer\s+)([^'""\s]+)", m => m.Groups[1].Value + (m.Groups[2].Value.Length > 4 ? "…" + m.Groups[2].Value[^4..] : "…")),
            @"\bgm-[A-Za-z0-9_\-]{8,}", m => "…" + m.Value[^4..]);

    /// <summary>What "claude" is run with to add Gufo Manager's tools (the same command as <see cref="ClaudeCode"/>, one argument each).</summary>
    public static IReadOnlyList<string> ClaudeAdd(McpConnection c) => new[] { "mcp", "add", "--transport", "http", "--scope", "user", Key, c.Url }
        .Concat(c.SendsToken ? new[] { "--header", "Authorization: " + c.Bearer } : Array.Empty<string>()).ToList();
    public static IReadOnlyList<string> ClaudeRemove { get; } = new[] { "mcp", "remove", "--scope", "user", Key };

    /// <summary>Claude Code's program: on the PATH, or where its installer puts it. Null when it isn't found.</summary>
    public static string? FindClaude(string? path, string home, Func<string, bool> exists)
    {
        var folders = (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => d.Trim('"')).Where(Path.IsPathFullyQualified).Append(Path.Combine(home, ".local", "bin"));
        return folders.Select(d => Path.Combine(d, "claude.exe")).FirstOrDefault(exists);
    }

    /// <summary>For an agent that starts its tools as programs: Gufo Manager with this connection's key in its environment.</summary>
    public static string AsProgram(string exePath, string key) => new JsonObject
    {
        ["mcpServers"] = new JsonObject
        {
            [Key] = new JsonObject { ["command"] = exePath, ["args"] = new JsonArray(McpConnection.StdioFlag), ["env"] = new JsonObject { [McpBridge.KeyVariable] = key } },
        },
    }.ToJsonString(McpJson.Indented);

    private static readonly Regex McpServersLine = new(@"^mcp_servers\s*:\s*(#.*)?$");
    private static readonly Regex AnyMcpServersKey = new(@"^mcp_servers\s*:", RegexOptions.Multiline);

    /// <summary>
    /// Gufo Manager's entry added to a Hermes config: a new mcp_servers section at the end when there's none, or the
    /// entry as the first one in the existing section (indented like the entries already there). AlreadyThere when
    /// the section has a gufo-manager entry; CantMerge (text null) when the section isn't a plain indented block,
    /// such as "mcp_servers: {}" or tab indents, so the file is left alone. Nothing else in the file changes.
    /// </summary>
    public static (HermesChange Change, string? Text) AddToHermes(string existing, McpConnection c)
    {
        var plan = PlanHermes(existing, c);
        return (plan.Change, plan.Text);
    }

    /// <summary>
    /// As <see cref="AddToHermes"/>, and an entry that's already there is compared: when its address, token or command
    /// differs from what Gufo Manager uses now, only those settings are replaced (Updated); its other settings, such as
    /// Hermes's "enabled", stay. An entry written on one line, or with headers other than Authorization, is CantMerge.
    /// </summary>
    public static McpFilePlan PlanHermes(string existing, McpConnection c)
    {
        var nl = existing.Contains("\r\n") ? "\r\n" : "\n";
        var block = HermesBlock(c).Split('\n');
        var newEntry = HideTokens(string.Join("\n", block.Skip(1)));
        if (!AnyMcpServersKey.IsMatch(existing))
        {
            var start = existing.Length == 0 || existing.EndsWith('\n') ? "" : nl;
            return new(HermesChange.Added, existing + start + nl + "# Added by Gufo Manager: its MCP server." + nl + string.Join(nl, block) + nl, null, newEntry);
        }

        var lines = existing.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        int at = lines.FindIndex(l => McpServersLine.IsMatch(l));
        if (at < 0 || lines.Count(l => AnyMcpServersKey.IsMatch(l)) > 1) return new(HermesChange.CantMerge, null, null, newEntry);

        // The section: the lines after "mcp_servers:" up to the next line that starts at the left edge.
        int end = at + 1;
        while (end < lines.Count && (lines[end].Length == 0 || lines[end][0] is ' ' or '\t' or '#')) end++;
        var body = lines.Skip(at + 1).Take(end - at - 1).Where(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#')).ToList();
        if (body.Any(l => l.StartsWith('\t') || l.TrimStart(' ').StartsWith('\t'))) return new(HermesChange.CantMerge, null, null, newEntry);

        int indent = body.Count == 0 ? 2 : body.Min(l => l.Length - l.TrimStart(' ').Length);
        if (indent == 0) return new(HermesChange.CantMerge, null, null, newEntry);
        var pad = new string(' ', indent);
        static int Depth(string l) => l.Length - l.TrimStart(' ').Length;

        // HermesBlock's entry lines are indented by 2 (name) and 4 (settings); indent them like this file's entries.
        var entry = block.Skip(1).Select(l => l.StartsWith("    ", StringComparison.Ordinal) ? pad + pad + l[4..] : pad + l[2..]).ToList();

        int name = -1;
        for (int i = at + 1; i < end; i++)
            if (Depth(lines[i]) == indent && Regex.IsMatch(lines[i].Trim(), $@"^['""]?{Regex.Escape(Key)}['""]?\s*:")) { name = i; break; }
        if (name < 0)
        {
            lines.InsertRange(at + 1, entry);
            return new(HermesChange.Added, string.Join(nl, lines), null, newEntry);
        }

        // The existing entry: its name line ("gufo-manager:" with nothing after it) and the deeper lines under it.
        if (!Regex.IsMatch(lines[name].Trim(), $@"^['""]?{Regex.Escape(Key)}['""]?\s*:\s*(#.*)?$")) return new(HermesChange.CantMerge, null, null, newEntry);
        int stop = name + 1;
        while (stop < end && (lines[stop].Trim().Length == 0 || lines[stop].TrimStart().StartsWith('#') || Depth(lines[stop]) > indent)) stop++;
        while (stop > name + 1 && lines[stop - 1].Trim().Length == 0) stop--;
        var old = lines.Skip(name + 1).Take(stop - name - 1).ToList();
        var oldEntry = HideTokens(string.Join("\n", lines.Skip(name).Take(stop - name).Select(l => l.Length >= indent ? l[indent..] : l.TrimStart())));
        int setting = old.Where(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#')).Select(Depth).DefaultIfEmpty(indent * 2).Min();

        // Split the entry's settings into Gufo Manager's (each with its deeper lines) and the rest.
        var owned = new List<string>(); var kept = new List<string>(); int firstOwned = -1; bool inOwned = false;
        foreach (var l in old)
        {
            var t = l.Trim();
            if (t.Length > 0 && !t.StartsWith('#') && Depth(l) == setting)
            {
                var key = Regex.Match(t, @"^['""]?([A-Za-z_]+)['""]?\s*:").Groups[1].Value;
                inOwned = OwnedKeys.Contains(key);
                if (inOwned && firstOwned < 0) firstOwned = kept.Count;
            }
            else if (t.Length > 0 && !t.StartsWith('#') && Depth(l) < setting) return new(HermesChange.CantMerge, null, oldEntry, newEntry);
            (inOwned ? owned : kept).Add(l);
        }
        // Headers other than Authorization are someone else's: don't touch the entry.
        bool inHeaders = false;
        foreach (var l in owned)
        {
            var t = l.Trim();
            if (Depth(l) == setting) { inHeaders = t.StartsWith("headers", StringComparison.Ordinal); if (inHeaders && !Regex.IsMatch(t, @"^headers\s*:\s*(#.*)?$")) return new(HermesChange.CantMerge, null, oldEntry, newEntry); continue; }
            if (inHeaders && t.Length > 0 && !t.StartsWith('#') && !Regex.IsMatch(t, @"^['""]?Authorization['""]?\s*:")) return new(HermesChange.CantMerge, null, oldEntry, newEntry);
        }

        // Same settings (quotes aside) means up to date.
        static string Norm(IEnumerable<string> ls) => string.Join("\n", ls.Select(l => l.Trim()).Where(t => t.Length > 0 && !t.StartsWith('#'))
            .Select(t => Regex.Replace(t, @"^(['""]?)([^'"":]+)\1\s*:\s*", "$2: ")).Select(t => Regex.Replace(t, @"['""]", "")));
        var mine = entry.Skip(1).ToList();
        if (Norm(owned) == Norm(mine)) return new(HermesChange.AlreadyThere, null, oldEntry, newEntry);

        // Gufo Manager's settings go where its first one was, at the entry's own setting depth; the rest stay.
        var reindented = mine.Select(l => new string(' ', setting + (Depth(l) - indent * 2)) + l.TrimStart()).ToList();
        var replaced = new List<string>(kept);
        replaced.InsertRange(firstOwned < 0 ? 0 : firstOwned, reindented);
        lines.RemoveRange(name + 1, stop - name - 1);
        lines.InsertRange(name + 1, replaced);
        var after = HideTokens(string.Join("\n", lines.Skip(name).Take(replaced.Count + 1).Select(l => l.Length >= indent ? l[indent..] : l.TrimStart())));
        return new(HermesChange.Updated, string.Join(nl, lines), oldEntry, after);
    }

    /// <summary>
    /// LM Studio's mcp.json (Program > Install > Edit mcp.json, in ~/.lmstudio): its tools for models LM Studio runs
    /// itself. LM Studio can't use Gufo's models, only Gufo Manager's tools.
    /// </summary>
    public static string LmStudio(McpConnection c) =>
        new JsonObject { ["mcpServers"] = new JsonObject { [Key] = LmStudioEntry(c) } }.ToJsonString(McpJson.Indented);

    /// <summary>Gufo Manager's entry in LM Studio's mcp.json.</summary>
    public static JsonObject LmStudioEntry(McpConnection c) => c.Http
        ? WithHeader(new JsonObject { ["url"] = c.Url }, c)
        : new JsonObject { ["command"] = c.ExePath, ["args"] = new JsonArray(McpConnection.StdioFlag) };

    public static string Continue(McpConnection c)
    {
        var lines = new List<string>
        {
            "# Gufo Manager's MCP server for Continue. Save as .continue/mcpServers/gufo-manager.yaml in your workspace,",
            "# or copy the mcpServers entry into your config.yaml.",
            "name: Gufo Manager",
            "version: 0.0.1",
            "schema: v1",
            "mcpServers:",
            "  - name: Gufo Manager",
        };
        if (c.Http)
        {
            lines.Add("    type: streamable-http"); lines.Add($"    url: {Sq(c.Url)}");
            if (c.SendsToken) { lines.Add("    requestOptions:"); lines.Add("      headers:"); lines.Add($"        Authorization: {Sq(c.Bearer)}"); }
        }
        else { lines.Add("    type: stdio"); lines.Add($"    command: {Sq(c.ExePath)}"); lines.Add("    args:"); lines.Add($"      - {Sq(McpConnection.StdioFlag)}"); }
        return string.Join("\n", lines);
    }

    /// <summary>Copies a config file beside itself before it's changed ("config.yaml.gufo-backup-20261206-184200"); returns the copy's path, or null when there was no file.</summary>
    public static string? Backup(string path, DateTime now)
    {
        if (!File.Exists(path)) return null;
        var copy = $"{path}.gufo-backup-{now:yyyyMMdd-HHmmss}";
        File.Copy(path, copy, overwrite: true);
        return copy;
    }

    /// <summary>Writes through a temporary file, so the harness never reads half of it.</summary>
    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }
}
