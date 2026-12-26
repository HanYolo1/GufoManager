using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GufoManager.Core.Servers;

namespace GufoManager.Core.Mcp;

/// <summary>
/// The tools when Gufo Manager isn't running (or its MCP endpoint is off): the last servers.json it wrote, read-only.
/// Memory use and the control tools need the app, so they say so.
/// </summary>
public sealed class DirectoryFileTools(string serversJsonPath) : IMcpTools
{
    public const string NotRunning = "Gufo Manager isn't running (or its agent tools are turned off on its Connect page)";

    public Task<McpToolResult> CallAsync(string name, JsonObject arguments, CancellationToken ct) => Task.FromResult(Call(name));

    private McpToolResult Call(string name)
    {
        if (McpServer.Tools.FirstOrDefault(t => t.Name == name) is { Control: true })
            return McpToolResult.Error($"{NotRunning}, so it can't start, stop or switch servers. Open Gufo Manager first.");
        if (name == "memory_use")
            return McpToolResult.Error($"{NotRunning}, so GPU memory use isn't known. Open Gufo Manager first.");
        if (name is "recent_errors" or "benchmark_results" or "model_updates" or "settings_advice")
            return McpToolResult.Error($"{NotRunning}, so {name} has nothing to read. Open Gufo Manager first.");
        JsonObject doc;
        string text;
        try
        {
            text = File.ReadAllText(serversJsonPath);
            doc = JsonNode.Parse(text) as JsonObject ?? throw new JsonException("not an object");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return McpToolResult.Error($"{NotRunning}, and its server list ({serversJsonPath}) couldn't be read: {e.Message}");
        }
        var note = $"{NotRunning}. This is the list it last wrote ({(string?)doc["updated"] ?? "time unknown"}); " +
                   "servers shown as running may have stopped since.";
        if (name == "list_groups")
            return new McpToolResult(note + "\n\n" + new JsonObject
            {
                ["activeGroup"] = doc["activeGroup"]?.DeepClone(),
                ["groups"] = doc["groups"]?.DeepClone() ?? new JsonArray(),
            }.ToJsonString(McpJson.Indented));
        return new McpToolResult(note + "\n\n" + text);
    }
}

public static class McpJson
{
    public static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>One line, quotes and apostrophes as they are (still valid JSON).</summary>
    public static readonly JsonSerializerOptions Compact = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}

/// <summary>
/// The tools for a connection's key when the Gateway doesn't answer it: nothing, because servers.json lists every model
/// and this connection may be limited to some.
/// </summary>
public sealed class NoGatewayTools : IMcpTools
{
    public Task<McpToolResult> CallAsync(string name, JsonObject arguments, CancellationToken ct) => Task.FromResult(McpToolResult.Error(
        "Gufo Manager didn't accept this. It may be closed, its Gateway may be off, or this connection was paused or removed (Gufo Manager's Connect page)."));
}

/// <summary>
/// "GufoManager.exe --mcp": an MCP server on stdin/stdout for harnesses that start their tools as programs. Each
/// message goes to the running Gufo Manager's endpoint; when that can't be reached, it's answered from servers.json
/// (read-only). Nothing but MCP messages is written to stdout.
/// </summary>
public sealed class McpBridge(Uri? endpoint, McpServer fallback, HttpClient http, string? token = null)
{
    /// <summary>0.44.0: the MCP token from settings.json when the user asks for one (null otherwise), so apps that start
    /// Gufo Manager with --mcp need no token of their own.</summary>
    public static string? TokenFrom(string settingsPath)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(settingsPath)) is not JsonObject s) return null;
            JsonNode? Get(string key) => s.FirstOrDefault(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
            if (Get("McpTokenRequired") is not JsonValue r || r.GetValueKind() != JsonValueKind.True) return null;
            return Get("McpToken") is JsonValue t && t.GetValueKind() == JsonValueKind.String && (string?)t is { Length: > 0 } v ? v : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>A connection's key, set in the agent's own entry for "GufoManager.exe --mcp". Then the Gateway answers, held to that connection's groups.</summary>
    public const string KeyVariable = "GUFO_MANAGER_KEY";

    /// <summary>The Gateway's MCP address from settings.json (null while the Gateway is off).</summary>
    public static Uri? GatewayFrom(string settingsPath)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(settingsPath)) is not JsonObject s) return null;
            JsonNode? Get(string key) => s.FirstOrDefault(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
            if (Get(nameof(Settings.AppSettings.GatewayEnabled)) is not JsonValue on || on.GetValueKind() != JsonValueKind.True) return null;
            var port = Get(nameof(Settings.AppSettings.GatewayPort)) is JsonValue p && p.TryGetValue<int>(out var n) && McpSettings.ValidPort(n) ? n : new Settings.AppSettings().GatewayPort;
            return new($"http://127.0.0.1:{port}/mcp");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Reads the endpoint from settings.json without changing anything (null when turned off).</summary>
    public static Uri? EndpointFrom(string settingsPath)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(settingsPath)) is not JsonObject s) return Uri(McpSettings.DefaultPort);
            JsonNode? Get(string key) => s.FirstOrDefault(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
            if (Get(nameof(McpSettings.McpEnabled)) is JsonValue e && e.GetValueKind() == JsonValueKind.False) return null;
            var port = Get(nameof(McpSettings.McpPort)) is JsonValue p && p.TryGetValue<int>(out var n) && McpSettings.ValidPort(n) ? n : McpSettings.DefaultPort;
            return Uri(port);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return Uri(McpSettings.DefaultPort); }
        static Uri Uri(int port) => new(McpHttpHost.Url(port));
    }

    public async Task RunAsync(TextReader input, TextWriter output, CancellationToken ct = default)
    {
        while (await input.ReadLineAsync(ct) is { } line)
        {
            if (line.Trim().Length == 0) continue;
            var answer = await ForwardAsync(line, ct) ?? await fallback.HandleTextAsync(line, ct);
            if (answer is ForwardedNothing) continue;
            if (answer is null) continue;
            await output.WriteLineAsync(OneLine(answer));
            await output.FlushAsync(ct);
        }
    }

    /// <summary>Marks "the app took it and had nothing to answer" (a notification), apart from null ("use the fallback").</summary>
    private const string ForwardedNothing = "\u0000";

    /// <summary>After the app couldn't be reached, the next 10 s of messages go straight to the fallback (a refused connection takes a moment on Windows).</summary>
    private DateTime _skipUntil;

    private async Task<string?> ForwardAsync(string line, CancellationToken ct)
    {
        if (endpoint is null || DateTime.UtcNow < _skipUntil) return null;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(line, Encoding.UTF8, "application/json") };
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var res = await http.SendAsync(req, ct);
            if (res.StatusCode == System.Net.HttpStatusCode.Accepted) return ForwardedNothing;
            if (!res.IsSuccessStatusCode) return null;   // something else on that port
            var body = await res.Content.ReadAsStringAsync(ct);
            return body.Trim().Length == 0 ? ForwardedNothing : body;
        }
        catch (HttpRequestException) { _skipUntil = DateTime.UtcNow.AddSeconds(10); return null; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }

    /// <summary>stdio messages must not contain newlines.</summary>
    public static string OneLine(string json)
    {
        try { return JsonNode.Parse(json)?.ToJsonString(McpJson.Compact) ?? json.ReplaceLineEndings(" "); }
        catch (JsonException) { return json.ReplaceLineEndings(" "); }
    }
}

/// <summary>The MCP settings' names and defaults (they live in <see cref="Settings.AppSettings"/>).</summary>
public static class McpSettings
{
    public const int DefaultPort = 41180;
    public const string McpEnabled = nameof(McpEnabled);
    public const string McpPort = nameof(McpPort);
    public static bool ValidPort(int port) => port is >= 1024 and <= 65535;
}
