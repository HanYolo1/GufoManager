using System.Text.Json;
using System.Text.Json.Nodes;

namespace GufoManager.Core.Mcp;

/// <summary>A tool an agent can call. <paramref name="Control"/> tools change what runs and are off until turned on in Settings.</summary>
/// <param name="Manage">Redesign: creates, edits or deletes profiles and setups; a control tool behind its own switch too.</param>
public sealed record McpTool(string Name, string Title, string Description, JsonObject InputSchema, bool Control, bool Manage = false);

/// <summary>A tool's answer: text for the agent (JSON or a sentence), and whether it's a refusal or failure.</summary>
public sealed record McpToolResult(string Text, bool IsError = false)
{
    public static McpToolResult Error(string text) => new(text, true);
}

/// <summary>What the MCP server can do: the live app, or the read-only fallback from servers.json.</summary>
public interface IMcpTools
{
    Task<McpToolResult> CallAsync(string name, JsonObject arguments, CancellationToken ct);

    /// <summary>0.62.0: the same for a caller on another device (<paramref name="remote"/>), whose answers leave out
    /// what only this PC should see, such as file paths.</summary>
    Task<McpToolResult> CallAsync(string name, JsonObject arguments, bool remote, CancellationToken ct) => CallAsync(name, arguments, ct);
}

/// <summary>0.62.1: how a control call ended, for Activity. Cancelled: the caller hung up after it started, so it may have finished.</summary>
public enum McpOutcome { Done, Refused, Failed, Cancelled }

/// <summary>
/// 0.62.0: who sent an MCP request and what it may do. <see cref="OnControl"/> runs for every control tool the
/// request calls, refused or not, with its own result, in the dispatch path, so none runs without being reported.
/// </summary>
public sealed class McpCaller
{
    public bool Authorized { get; init; } = true;
    public bool ReadOnly { get; init; }
    public bool Remote { get; init; }
    public int MaxBatch { get; init; } = int.MaxValue;
    public int MaxControlCalls { get; init; } = int.MaxValue;
    /// <summary>Redesign: whether the create, edit and delete tools are listed and may run (the app checks its own setting
    /// as well). Off unless the caller is set up with it (manage review L1).</summary>
    public bool CanManage { get; init; }
    /// <summary>At most this many creates, edits and deletes in one request, from anywhere.</summary>
    public int MaxManageCalls { get; init; } = 3;
    internal int ManageCalls;
    /// <summary>tool, its id or profile argument (at most 100 characters), result, and how it ended.</summary>
    public Action<string, string, McpToolResult, McpOutcome>? OnControl { get; init; }
    internal int ControlCalls;

    /// <summary>Limits for another device: 20 messages a batch, 3 control calls a request.</summary>
    public static McpCaller OtherDevice(bool control, Action<string, string, McpToolResult, McpOutcome>? onControl, bool manage = false) => new()
    {
        Authorized = control, ReadOnly = !control, Remote = true, MaxBatch = 20, MaxControlCalls = 3, OnControl = onControl, CanManage = control && manage,
    };
}

/// <summary>
/// Gufo Manager's MCP server: tools only, answers in plain JSON (no event streams), no sessions. It speaks the
/// initialize-based protocol (2024-11-05 to 2025-11-25) and answers requests from newer, stateless clients
/// (2026-07-28: no initialize, the version in each request's _meta) too, so either kind of client works. Nothing
/// here depends on earlier requests, which is what lets the stdio bridge send one request to the app and the next
/// to its fallback.
/// </summary>
public sealed class McpServer
{
    public const string Name = "gufo-manager";
    public const string LatestLegacyVersion = "2025-11-25";
    public static readonly string[] LegacyVersions = { "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };

    private readonly IMcpTools _tools;
    private readonly string _version;
    private readonly string? _instructions;

    public McpServer(IMcpTools tools, string version, string? instructions = null)
    {
        _tools = tools;
        _version = version;
        _instructions = instructions;
    }

    // ---- The tools (the same list from the app and from the fallback, so a client's cached list stays right)
    private static JsonObject NoArgs() => new() { ["type"] = "object", ["properties"] = new JsonObject(), ["additionalProperties"] = false };
    private static JsonObject OneArg(string name, string description) => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject { [name] = new JsonObject { ["type"] = "string", ["description"] = description } },
        ["required"] = new JsonArray(name),
        ["additionalProperties"] = false,
    };

    private static JsonObject Prop(string type, string description) => new() { ["type"] = type, ["description"] = description };

    /// <summary>An object schema with these properties, the first <paramref name="required"/> of them required.</summary>
    private static JsonObject Props(int required, params (string Name, JsonObject Schema)[] props)
    {
        var p = new JsonObject();
        foreach (var (n, s) in props) p[n] = s;
        return new JsonObject
        {
            ["type"] = "object", ["properties"] = p,
            ["required"] = new JsonArray(props.Take(required).Select(x => (JsonNode)x.Name).ToArray()),
            ["additionalProperties"] = false,
        };
    }

    private static JsonObject NameList(string description) => new() { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = description };
    private static JsonObject ContextMap() => new()
    {
        ["type"] = "object", ["additionalProperties"] = new JsonObject { ["type"] = "integer" },
        ["description"] = "Context tokens per setup name while this profile runs it (0: the setup's own).",
    };

    public const string ManageOff = "Turned off: creating, editing and deleting profiles and setups through MCP or the REST API is off until the user " +
        "turns it on in Gufo Manager's Settings (and, for other devices, on Connect > Other devices).";

    private static JsonObject OptionalArg(string name, string description) => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject { [name] = new JsonObject { ["type"] = "string", ["description"] = description } },
        ["additionalProperties"] = false,
    };

    public const string ControlOff = "Turned off: start, stop and profile switching through MCP are off until the user turns them on in Gufo Manager's Settings.";

    public static readonly IReadOnlyList<McpTool> Tools = new[]
    {
        new McpTool("list_models", "List models and their setups",
            "Every installed model Gufo Manager can run, as setups (one per model, or more when the user made more): the " +
            "setup's nickname (the name to use), whether it is the model's default setup, kind (llm, embedding, rerank, asr, " +
            "tts, image), port, OpenAI-style base URL, model, whether it runs, and servers started outside Gufo Manager. Also " +
            "the profiles and which one matches what runs now. Use a running setup's baseUrl and model to send it requests.",
            NoArgs(), false),
        new McpTool("memory_use", "GPU memory use",
            "GPU memory now: total, used, free, what each Gufo server uses, and the user's warning level (Gufo Manager " +
            "won't start a server through MCP if that would go past it).",
            NoArgs(), false),
        new McpTool("list_profiles", "List task profiles",
            "The user's task profiles (named sets of setups, such as Coding or Voice): the setups in each with their nickname, " +
            "whether they run, memory and load time; which profile matches what runs now and which starts with Gufo Manager; " +
            "and what switch_profile would stop and start now, and about how long it takes.",
            NoArgs(), false),
        new McpTool("recent_errors", "Why a server stopped, and recent errors",
            "For each of Gufo Manager's servers (or one, by id): whether it runs; if it stopped by itself, why, in plain " +
            "words, with what to try and the log line it was read from; and the last errors and warnings in its current " +
            "run's log. Read from Gufo's logs on this PC.",
            OptionalArg("name", "A setup's nickname, from list_models. Leave out for every setup."), false),
        new McpTool("benchmark_results", "Latest benchmark results",
            "The latest speed measurements and quality checks run in Gufo Manager on this PC, newest first: model and " +
            "quantization, Gufo version, settings, tokens per second, time to first token, and the quality score (questions " +
            "passed of asked). Measured on this machine, not Gufo's published numbers.",
            OptionalArg("model", "Only runs of this model (id or part of its name). Leave out for all."), false),
        new McpTool("model_updates", "Pending model updates",
            "Installed models for which the installed Gufo pins newer files: what changes, how much to download, and which " +
            "servers use the model. Gufo Manager updates a model only when the user asks.",
            NoArgs(), false),
        new McpTool("settings_advice", "Settings advice from usage",
            "Suggestions for a text server's context and sessions, measured from its own log on this PC (the largest request, " +
            "requests at once). Only suggestions: nothing is changed, and Gufo's own recommendations for the model still apply.",
            OptionalArg("name", "A text setup's nickname, from list_models. Leave out for every text setup."), false),
        new McpTool("start_model", "Start a model",
            "Starts an installed model: a setup by its nickname, or a model by its name (its default setup). Refuses starts " +
            "that would take GPU memory past the user's warning. Returns once it is starting; it is ready when list_models " +
            "shows it running. " + ControlOff,
            OneArg("name", "A setup's nickname or a model's name, from list_models."), true),
        new McpTool("stop_model", "Stop a model",
            "Stops a running setup, by its nickname (or a model by its name). Refuses servers started outside Gufo Manager and " +
            "setups that are busy (a request in progress, or a program connected). " + ControlOff,
            OneArg("name", "A setup's nickname or a model's name, from list_models."), true),
        new McpTool("switch_profile", "Switch task profile",
            "Switches to a task profile (by name or id, from list_profiles): stops the servers not in it and starts the ones " +
            "that are. Refuses when a server it would stop is busy, or when the switch would take GPU memory past the user's " +
            "warning. " + ControlOff,
            OneArg("profile", "The profile's name or id, from list_profiles."), true),
        // Redesign: creating, editing and deleting profiles and setups (Manage tools: their own switch, 3 a request, Undo in the app)
        new McpTool("create_profile", "Create a task profile",
            "Creates a task profile (never starts anything): a name, the setups it runs (setup or model names, from list_models) and " +
            "optionally a context per setup. Names: letters, digits, spaces, . - _, at most 40. " + ManageOff,
            Props(1, ("name", Prop("string", "The new profile's name.")), ("setups", NameList("Setup or model names, from list_models.")), ("context", ContextMap())), true, true),
        new McpTool("edit_profile", "Edit a task profile",
            "Renames a task profile, replaces its setups, or its context per setup. Anything left out stays. " + ManageOff,
            Props(1, ("profile", Prop("string", "The profile's name or id, from list_profiles.")), ("name", Prop("string", "A new name.")),
                ("setups", NameList("The setups it runs now (replaces the list).")), ("context", ContextMap())), true, true),
        new McpTool("delete_profile", "Delete a task profile",
            "Deletes a task profile and its rules. Its setups and models stay. The user can undo it in Gufo Manager. " + ManageOff,
            OneArg("profile", "The profile's name or id, from list_profiles."), true, true),
        new McpTool("add_setup", "Add another setup of a model",
            "Adds another setup of an installed model, a copy of the setup named (or of the model's default setup), with its own name " +
            "and an automatic port. It isn't started. " + ManageOff,
            Props(2, ("from", Prop("string", "A setup's name or a model's name, from list_models.")), ("name", Prop("string", "The new setup's name."))), true, true),
        new McpTool("edit_setup", "Edit a setup",
            "Changes a stopped setup's name, context, sessions, MTP, NPU, restart on crash or idle stop. Its engine, extra options, " +
            "paths, folders and port stay as the user set them in Gufo Manager. " + ManageOff,
            Props(1, ("setup", Prop("string", "The setup's name, from list_models.")), ("name", Prop("string", "A new name.")),
                ("context", Prop("integer", "Context tokens (0: the model's own).")), ("sessions", Prop("integer", "Parallel sessions, 0 to 16 (0: Gufo's default).")),
                ("mtp", Prop("boolean", "Use the draft (MTP) model.")), ("npu", Prop("boolean", "Use the NPU where it can.")),
                ("restartOnCrash", Prop("boolean", "Start it again if it stops by itself.")), ("stopWhenIdleMinutes", Prop("integer", "Stop it after this many idle minutes (0: never)."))), true, true),
        new McpTool("delete_setup", "Delete a setup",
            "Deletes a stopped setup that isn't its model's only one. Profiles that use it lose it. The user can undo it in Gufo Manager. " + ManageOff,
            OneArg("setup", "The setup's name, from list_models."), true, true),
        new McpTool("set_default_setup", "Make a setup its model's default",
            "Makes this setup the one an app gets when it names the model itself. " + ManageOff,
            OneArg("setup", "The setup's name, from list_models."), true, true),
    };

    /// <summary>Handles one JSON-RPC message (or a batch); null when there's nothing to send back (a notification or a response).</summary>
    /// <param name="authorized">0.44.0: false when the user asks for the MCP token and the request didn't bring it:
    /// the control tools then refuse, the read-only ones still answer.</param>
    public Task<JsonNode?> HandleAsync(JsonNode? message, CancellationToken ct = default) => HandleAsync(message, true, ct);

    public Task<JsonNode?> HandleAsync(JsonNode? message, bool authorized, CancellationToken ct = default) =>
        HandleAsync(message, new McpCaller { Authorized = authorized }, ct);

    /// <summary>0.62.0: the same for a caller described by <paramref name="caller"/> (another device: read-only, or
    /// with control, limited and reported).</summary>
    public async Task<JsonNode?> HandleAsync(JsonNode? message, McpCaller caller, CancellationToken ct = default)
    {
        if (message is JsonArray batch)
        {
            if (batch.Count == 0) return Error(null, -32600, "Empty batch");
            if (batch.Count > caller.MaxBatch) return Error(null, -32600, $"Too many messages in one batch: at most {caller.MaxBatch}");
            var answers = new JsonArray();
            foreach (var m in batch.ToList())
                if (await HandleOneAsync(m?.DeepClone(), caller, ct) is { } a) answers.Add(a);
            return answers.Count == 0 ? null : answers;
        }
        return await HandleOneAsync(message, caller, ct);
    }

    /// <summary>Handles one message as text (a stdio line or an HTTP body); null when there's nothing to send back.</summary>
    public Task<string?> HandleTextAsync(string text, CancellationToken ct = default) => HandleTextAsync(text, true, ct);

    /// <summary>The same, saying whether the request brought the MCP token (0.44.0).</summary>
    public Task<string?> HandleTextAsync(string text, bool authorized, CancellationToken ct = default) =>
        HandleTextAsync(text, new McpCaller { Authorized = authorized }, ct);

    /// <summary>0.62.0: the same for a caller described by <paramref name="caller"/>.</summary>
    public async Task<string?> HandleTextAsync(string text, McpCaller caller, CancellationToken ct = default)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(text); }
        catch (JsonException) { return Error(null, -32700, "Parse error").ToJsonString(McpJson.Compact); }
        return (await HandleAsync(node, caller, ct))?.ToJsonString(McpJson.Compact);
    }

    /// <summary>0.44.0: what a control tool says when the token is asked for and wasn't sent.</summary>
    public const string NeedsToken = "This needs Gufo Manager's MCP token: starting, stopping and profile switches are protected by one. " +
        "Set this app up again from Gufo Manager's Connect page (Agent tools), which adds the token; reading tools work without it.";

    /// <summary>0.62.0: what a control tool says when another device calls it.</summary>
    public const string NotFromOtherDevices = "Not from other devices: starting, stopping and profile switches through MCP are off for other devices. " +
        "The user can turn them on on Gufo Manager's Connect > Other devices. Reading works.";

    private async Task<JsonNode?> HandleOneAsync(JsonNode? message, McpCaller caller, CancellationToken ct)
    {
        if (message is not JsonObject msg || msg["jsonrpc"]?.GetValueKind() != JsonValueKind.String || (string?)msg["jsonrpc"] != "2.0")
            return Error(null, -32600, "Invalid Request");
        var id = msg["id"]?.DeepClone();
        if (msg["method"] is not JsonValue mv || mv.GetValueKind() != JsonValueKind.String)
            return null;   // a response to something we never send, or not a request at all
        var method = (string)mv!;
        bool notification = !msg.ContainsKey("id");
        var p = msg["params"] as JsonObject ?? new JsonObject();
        if (notification) return null;   // notifications/initialized, notifications/cancelled...

        switch (method)
        {
            case "initialize":
                var asked = p["protocolVersion"]?.GetValueKind() == JsonValueKind.String ? (string?)p["protocolVersion"] : null;
                var version = asked is not null && LegacyVersions.Contains(asked) ? asked : LatestLegacyVersion;
                var init = new JsonObject
                {
                    ["protocolVersion"] = version,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = ServerInfo(),
                };
                if (_instructions is not null) init["instructions"] = _instructions;
                return Result(id, init);
            case "ping":
                return Result(id, new JsonObject());
            case "tools/list":
                var list = new JsonArray();
                foreach (var t in Tools.Where(t => (!caller.ReadOnly || !t.Control) && (!t.Manage || caller.CanManage)))
                    list.Add(new JsonObject
                    {
                        ["name"] = t.Name,
                        ["title"] = t.Title,
                        ["description"] = t.Description,
                        ["inputSchema"] = t.InputSchema.DeepClone(),
                        ["annotations"] = new JsonObject
                        {
                            ["readOnlyHint"] = !t.Control,
                            ["destructiveHint"] = t.Control && t.Name is not ("start_model" or "create_profile" or "add_setup"),
                            ["idempotentHint"] = true,
                            ["openWorldHint"] = false,
                        },
                    });
                // resultType, ttlMs and cacheScope are what 2026-07-28 clients expect; older clients ignore them.
                return Result(id, new JsonObject { ["tools"] = list, ["resultType"] = "complete", ["ttlMs"] = 300000, ["cacheScope"] = "private" });
            case "tools/call":
                var name = p["name"]?.GetValueKind() == JsonValueKind.String ? (string?)p["name"] : null;
                if (name is null || Tools.All(t => t.Name != name)) return Error(id, -32602, $"Unknown tool: {name}");
                var args = p["arguments"] as JsonObject ?? new JsonObject();
                var tool = Tools.First(t => t.Name == name);
                bool control = tool.Control;
                McpToolResult r = McpToolResult.Error("Cancelled after it started; it may have completed. Check list_models.");
                var outcome = McpOutcome.Cancelled;
                try
                {
                    if (control && caller.ReadOnly) (r, outcome) = (McpToolResult.Error(NotFromOtherDevices), McpOutcome.Refused);
                    else if (control && !caller.Authorized) (r, outcome) = (McpToolResult.Error(NeedsToken), McpOutcome.Refused);
                    else if (tool.Manage && !caller.CanManage) (r, outcome) = (McpToolResult.Error(ManageOff), McpOutcome.Refused);
                    else if (tool.Manage && ++caller.ManageCalls > caller.MaxManageCalls)
                        (r, outcome) = (McpToolResult.Error($"At most {caller.MaxManageCalls} creates, edits or deletes in one request. Send the rest separately."), McpOutcome.Refused);
                    else if (control && ++caller.ControlCalls > caller.MaxControlCalls)
                        (r, outcome) = (McpToolResult.Error($"At most {caller.MaxControlCalls} starts, stops or switches in one request. Send the rest separately."), McpOutcome.Refused);
                    else
                        try
                        {
                            r = await _tools.CallAsync(name, (JsonObject)args.DeepClone(), caller.Remote, ct);
                            outcome = r.IsError ? McpOutcome.Refused : McpOutcome.Done;
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception e) { (r, outcome) = (McpToolResult.Error($"Gufo Manager couldn't do that: {e.Message}"), McpOutcome.Failed); }
                }
                finally
                {
                    // 0.62.0 review: every control call is reported with its own result, refused, failed or cancelled included.
                    if (control && caller.OnControl is { } report)
                    {
                        var arg = Arg(args, "profile") ?? Arg(args, "setup") ?? Arg(args, "name") ?? "";
                        try { report(name, SafeText.Line(arg), r, outcome); } catch (Exception) { }
                    }
                }
                // 0.62.1 review L1: another device gets control results and failures without this PC's paths (an own model's
                // file, a log line); the reading tools redact their own answers.
                if (caller.Remote && (control || outcome == McpOutcome.Failed)) r = r with { Text = RedactText(r.Text) };
                return Result(id, new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = r.Text }),
                    ["isError"] = r.IsError,
                    ["resultType"] = "complete",
                });
            default:
                return Error(id, -32601, $"Method not found: {method}");
        }
    }

    private static string RedactText(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is JsonObject or JsonArray) return McpRedact.Json(JsonNode.Parse(text))!.ToJsonString(McpJson.Indented);
        }
        catch (JsonException) { }
        return McpRedact.Text(text);
    }

    private JsonObject ServerInfo() => new() { ["name"] = Name, ["title"] = "Gufo Manager", ["version"] = _version };

    private static JsonObject Result(JsonNode? id, JsonObject result) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

    public static JsonObject Error(JsonNode? id, int code, string message) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };

    /// <summary>A string argument, trimmed; null when missing or empty.</summary>
    public static string? Arg(JsonObject args, string name) =>
        args[name] is JsonValue v && v.GetValueKind() == JsonValueKind.String && ((string?)v)?.Trim() is { Length: > 0 } s ? s : null;
}
