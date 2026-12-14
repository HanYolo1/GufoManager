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

    /// <summary>
    /// The Copilot config with Gufo Manager's entry added or replaced; every other server and setting is kept.
    /// Throws <see cref="InvalidDataException"/> when the existing file isn't a JSON object (it's then left alone).
    /// </summary>
    public static string MergeCopilot(string? existing, McpConnection c)
    {
        JsonObject root;
        if (string.IsNullOrWhiteSpace(existing)) root = new JsonObject();
        else
        {
            try { root = JsonNode.Parse(existing, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                         ?? throw new InvalidDataException("it isn't a JSON object"); }
            catch (JsonException e) { throw new InvalidDataException("it isn't valid JSON: " + e.Message); }
        }
        if (root["mcpServers"] is null) root["mcpServers"] = new JsonObject();
        if (root["mcpServers"] is not JsonObject servers) throw new InvalidDataException("its \"mcpServers\" isn't an object");
        servers[Key] = CopilotEntry(c);
        return root.ToJsonString(McpJson.Indented);
    }

    public static string HermesBlock(McpConnection c) => string.Join("\n", c.Http
        ? new[] { "mcp_servers:", $"  {Key}:", $"    url: {Sq(c.Url)}" }.Concat(c.SendsToken ? new[] { "    headers:", $"      Authorization: {Sq(c.Bearer)}" } : Array.Empty<string>()).ToArray()
        : new[] { "mcp_servers:", $"  {Key}:", $"    command: {Sq(c.ExePath)}", $"    args: [{Sq(McpConnection.StdioFlag)}]" });

    public static string Hermes(McpConnection c) =>
        "# Gufo Manager's MCP server, for Hermes's config.yaml (on Windows in %LOCALAPPDATA%\\hermes)\n" + HermesBlock(c);

    public enum HermesChange { Added, AlreadyThere, CantMerge }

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
        var nl = existing.Contains("\r\n") ? "\r\n" : "\n";
        var block = HermesBlock(c).Split('\n');
        if (!AnyMcpServersKey.IsMatch(existing))
        {
            var start = existing.Length == 0 || existing.EndsWith('\n') ? "" : nl;
            return (HermesChange.Added, existing + start + nl + "# Added by Gufo Manager: its MCP server." + nl + string.Join(nl, block) + nl);
        }

        var lines = existing.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        int at = lines.FindIndex(l => McpServersLine.IsMatch(l));
        if (at < 0 || lines.Count(l => AnyMcpServersKey.IsMatch(l)) > 1) return (HermesChange.CantMerge, null);

        // The section: the lines after "mcp_servers:" up to the next line that starts at the left edge.
        int end = at + 1;
        while (end < lines.Count && (lines[end].Length == 0 || lines[end][0] is ' ' or '\t' or '#')) end++;
        var body = lines.Skip(at + 1).Take(end - at - 1).Where(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#')).ToList();
        if (body.Any(l => l.StartsWith('\t') || l.TrimStart(' ').StartsWith('\t'))) return (HermesChange.CantMerge, null);

        int indent = body.Count == 0 ? 2 : body.Min(l => l.Length - l.TrimStart(' ').Length);
        if (indent == 0) return (HermesChange.CantMerge, null);
        var pad = new string(' ', indent);
        if (body.Any(l => l.Length - l.TrimStart(' ').Length == indent && Regex.IsMatch(l.Trim(), $@"^['""]?{Regex.Escape(Key)}['""]?\s*:")))
            return (HermesChange.AlreadyThere, null);

        // HermesBlock's entry lines are indented by 2 (name) and 4 (settings); indent them like this file's entries.
        var entry = block.Skip(1).Select(l => l.StartsWith("    ", StringComparison.Ordinal) ? pad + pad + l[4..] : pad + l[2..]);
        lines.InsertRange(at + 1, entry);
        return (HermesChange.Added, string.Join(nl, lines));
    }

    /// <summary>
    /// LM Studio's mcp.json (Program > Install > Edit mcp.json, in ~/.lmstudio): its tools for models LM Studio runs
    /// itself. LM Studio can't use Gufo's models, only Gufo Manager's tools.
    /// </summary>
    public static string LmStudio(McpConnection c) =>
        new JsonObject
        {
            ["mcpServers"] = new JsonObject
            {
                [Key] = c.Http
                    ? WithHeader(new JsonObject { ["url"] = c.Url }, c)
                    : new JsonObject { ["command"] = c.ExePath, ["args"] = new JsonArray(McpConnection.StdioFlag) },
            },
        }.ToJsonString(McpJson.Indented);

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
