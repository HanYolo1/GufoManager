using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GufoManager.Core.Settings;

namespace GufoManager.Core.Mcp;

/// <summary>How a harness reaches Gufo Manager's MCP server: the local HTTP endpoint, or the program over stdio.</summary>
public sealed record McpConnection(bool Http, string Url, string ExePath)
{
    public const string StdioFlag = "--mcp";
}

/// <summary>
/// MCP settings for each harness, checked against their docs on 6 Dec 2026. Claude Code: `claude mcp add`
/// (--transport http|stdio, --scope user). VS Code with Copilot: ~/.copilot/mcp-config.json (or $COPILOT_HOME),
/// "mcpServers" with type "http" (url) or "stdio" (command, args). Hermes: ~/.hermes/config.yaml, "mcp_servers"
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

    public static string HermesConfigPath => Path.Combine(Home, ".hermes", "config.yaml");

    private static string Arg(string s) => s.Contains(' ') || s.Contains('"') ? "\"" + s.Replace("\"", "\\\"") + "\"" : s;

    /// <summary>YAML single-quoted string: backslashes stay as they are, a quote is doubled.</summary>
    private static string Sq(string s) => "'" + s.Replace("'", "''") + "'";

    public static string ClaudeCode(McpConnection c) => c.Http
        ? $"claude mcp add --transport http --scope user {Key} {c.Url}"
        : $"claude mcp add --transport stdio --scope user {Key} -- {Arg(c.ExePath)} {McpConnection.StdioFlag}";

    public static JsonObject CopilotEntry(McpConnection c) => c.Http
        ? new JsonObject { ["type"] = "http", ["url"] = c.Url, ["tools"] = new JsonArray("*") }
        : new JsonObject { ["type"] = "stdio", ["command"] = c.ExePath, ["args"] = new JsonArray(McpConnection.StdioFlag), ["tools"] = new JsonArray("*") };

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
        ? new[] { "mcp_servers:", $"  {Key}:", $"    url: {Sq(c.Url)}" }
        : new[] { "mcp_servers:", $"  {Key}:", $"    command: {Sq(c.ExePath)}", $"    args: [{Sq(McpConnection.StdioFlag)}]" });

    public static string Hermes(McpConnection c) => "# Gufo Manager's MCP server, for ~/.hermes/config.yaml\n" + HermesBlock(c);

    private static readonly Regex HasMcpServers = new(@"^mcp_servers\s*:", RegexOptions.Multiline);

    /// <summary>
    /// The Hermes config with an mcp_servers block added at the end; null when it already has one (then the user adds
    /// Gufo Manager's entry to it by hand: merging into someone's YAML could break it).
    /// </summary>
    public static string? AppendHermes(string existing, McpConnection c)
    {
        if (HasMcpServers.IsMatch(existing)) return null;
        var nl = existing.Contains("\r\n") ? "\r\n" : "\n";
        var start = existing.Length == 0 || existing.EndsWith('\n') ? "" : nl;
        return existing + start + nl + "# Added by Gufo Manager: its MCP server." + nl + HermesBlock(c).Replace("\n", nl) + nl;
    }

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
        if (c.Http) { lines.Add("    type: streamable-http"); lines.Add($"    url: {Sq(c.Url)}"); }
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
