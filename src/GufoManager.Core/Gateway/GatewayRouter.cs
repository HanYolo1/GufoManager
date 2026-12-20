using System.Text.Json.Nodes;
using GufoManager.Core.Servers;

namespace GufoManager.Core.Gateway;

/// <summary>A Gufo server as the Gateway sees it.</summary>
/// <param name="Id">Gufo Manager's id; null for a server started elsewhere.</param>
/// <param name="BaseUrl">"http://127.0.0.1:8080/v1".</param>
/// <param name="ServedModel">The name the server answers to (what it reports), "" when not known yet.</param>
/// <param name="ConfiguredModel">The model it was set up with ("qwen4-35b-a3b-q4"), "" for none.</param>
/// <param name="Missing">0.61.0: stopped, and its model isn't installed (or its GGUF file is gone), so starting it can't work.</param>
/// <param name="Nickname">Redesign: the setup's own name for apps ("qwen4-35b", "qwen4-35b-long"); "" for none.</param>
/// <param name="IsDefault">Redesign: the model's default setup, which the plain model name means.</param>
public sealed record GatewayServer(string? Id, string Name, string Kind, string BaseUrl, string ServedModel, string ConfiguredModel, bool Running, bool Missing = false,
    string Nickname = "", bool IsDefault = false);

/// <summary>What the Gateway may use now: the servers, and the aliases of the active task profile.</summary>
/// <param name="ActiveProfile">The task profile that matches what runs now, or null.</param>
/// <param name="AllProfiles">Every profile, to say where an alias lives when it isn't active.</param>
public sealed record GatewaySnapshot(IReadOnlyList<GatewayServer> Servers, TaskProfile? ActiveProfile, IReadOnlyList<TaskProfile> AllProfiles)
{
    /// <summary>0.62.0: apps may start any of Gufo Manager's servers, not only the active task profile's.</summary>
    public bool StartAny { get; init; }

    /// <summary>Whether a request may start this stopped server (start on demand on): one of Gufo Manager's, in the
    /// active task profile unless <see cref="StartAny"/>.</summary>
    public bool MayStart(GatewayServer s) => s.Id is not null && (StartAny || ActiveProfile?.Servers.Contains(s.Id) == true);

    public static readonly GatewaySnapshot Empty = new(Array.Empty<GatewayServer>(), null, Array.Empty<TaskProfile>());
}

/// <summary>Where a request goes: the server and the model name to send it (the served name), or an error.</summary>
/// <param name="Alias">The alias the app used, when it used one.</param>
/// <param name="Startable">0.46.0: when refused because a server of the task profile is stopped, that server (it may be started on demand).</param>
public sealed record GatewayRoute(GatewayServer? Server, string? Model, string? Alias, string? Error, int Status = 200, GatewayServer? Startable = null)
{
    public bool Ok => Server is not null;
    public static GatewayRoute Fail(string error, int status = 404, GatewayServer? startable = null) => new(null, null, null, error, status, startable);
}

/// <summary>
/// 0.45.0: the Gateway's routing. It never picks a model on its own: a request goes to the server running the
/// model the app names, or to the server an alias of the active task profile points at. Nothing else.
/// </summary>
public static class GatewayRouter
{
    /// <summary>Alias names: letters, digits, "-", "_" and ".", 1 to 40 characters.</summary>
    public static bool ValidAlias(string? name) =>
        name is { Length: > 0 and <= 40 } && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    public static GatewayRoute Resolve(string? model, GatewaySnapshot now)
    {
        if (string.IsNullOrWhiteSpace(model))
            return GatewayRoute.Fail("Name a model in the request's \"model\" field. " + Available(now), 400);
        model = model.Trim();

        // 1. An alias of the active profile.
        if (now.ActiveProfile is { } active && FindAlias(active, model) is { } serverId)
        {
            var target = now.Servers.FirstOrDefault(s => s.Id == serverId);
            if (target is null)
                return GatewayRoute.Fail($"\"{model}\" in task profile \"{active.Name}\" points at a server that no longer exists. Change it on Connect > Other devices.");
            if (!target.Running && target.Missing)
                return GatewayRoute.Fail(MissingText($"\"{model}\"", target), 503) with { Alias = model };
            if (!target.Running)
                return GatewayRoute.Fail($"\"{model}\" ({target.Name}) isn't running. Start it, or switch to a task profile that runs it.", 503,
                    now.MayStart(target) ? target : null) with { Alias = model };
            return new GatewayRoute(target, SendAs(target), model, null);
        }

        // Redesign: the same rule as MCP (Setups.Pick): a model's name means its default setup, else a setup's nickname.
        var setups = now.Servers.Where(s => s.Id is not null).ToList();
        // A model's default setup that is stopped and may not be started gives way to the rules below (another server of
        // that model that runs, or one of the profile's), which also say why nothing could be used.
        if (Setups.Pick(model, setups, s => s.Nickname, s => new[] { s.ConfiguredModel, s.ServedModel }, s => s.IsDefault, anyOfModel: false) is { } setup
            && (setup.Running || now.MayStart(setup) || Same(setup.Nickname, model)))
        {
            if (setup.Running) return new GatewayRoute(setup, SendAs(setup), null, null);
            if (setup.Missing) return GatewayRoute.Fail(MissingText($"\"{model}\"", setup), 503);
            return GatewayRoute.Fail(now.MayStart(setup)
                    ? $"\"{model}\" ({setup.Name}) isn't running. Start it in Gufo Manager, or switch to a profile that runs it."
                    : $"\"{model}\" ({setup.Name}) isn't running, and apps may start only {(now.ActiveProfile is { } ap ? $"the models of profile \"{ap.Name}\"" : "models of the active profile")}. Start it in Gufo Manager.",
                503, now.MayStart(setup) ? setup : null);
        }

        // 2. A real model name: the server that runs it (its default setup first).
        var running = now.Servers.Where(s => s.Running).OrderByDescending(s => s.IsDefault).ToList();
        var byName = running.FirstOrDefault(s => Same(s.ServedModel, model)) ?? running.FirstOrDefault(s => Same(s.ConfiguredModel, model));
        if (byName is not null) return new GatewayRoute(byName, SendAs(byName), null, null);

        // 3. Not here: say why.
        // 0.61.0: several servers may use one model; the task profile's own comes first, as the model list names it (a
        // phone picked a listed model and got another server of that model, outside the profile, which can't start).
        // 0.62.0: or any of Gufo Manager's servers, when the user lets apps start any.
        bool inProfile(GatewayServer s) => now.MayStart(s);
        var matches = now.Servers.Where(s => !s.Running && (Same(s.ServedModel, model) || Same(s.ConfiguredModel, model))).OrderByDescending(s => s.IsDefault).ToList();
        var stopped = matches.FirstOrDefault(s => inProfile(s) && !s.Missing) ?? matches.FirstOrDefault(inProfile) ?? matches.FirstOrDefault();
        if (stopped is { Missing: true })
            return GatewayRoute.Fail(MissingText($"Model \"{model}\"", stopped), 503);
        if (stopped is not null)
            return GatewayRoute.Fail(inProfile(stopped) || now.ActiveProfile is null
                    ? $"Model \"{model}\" ({stopped.Name}) isn't running. Start it in Gufo Manager, or switch to a task profile that runs it."
                    : $"Model \"{model}\" ({stopped.Name}) isn't running, and it isn't in task profile \"{now.ActiveProfile.Name}\", the only one whose servers start when an app asks. Start it in Gufo Manager, or switch to a task profile that runs it.",
                503, inProfile(stopped) ? stopped : null);
        var elsewhere = now.AllProfiles.FirstOrDefault(p => p != now.ActiveProfile && FindAlias(p, model) is not null);
        if (elsewhere is not null)
            return GatewayRoute.Fail($"\"{model}\" is an alias in task profile \"{elsewhere.Name}\", which isn't the active one. Switch to it in Gufo Manager.", 503);
        return GatewayRoute.Fail($"No Gufo server here answers to \"{model}\". " + Available(now));
    }

    private static string MissingText(string what, GatewayServer s) =>
        $"{what} ({s.Name}) can't start: its model, {s.ConfiguredModel}, isn't installed. Get it on Gufo Manager's Models page, or set {s.Name} to a model you have.";

    private static string? FindAlias(TaskProfile p, string name) =>
        p.Aliases.FirstOrDefault(kv => Same(kv.Key, name)).Value;

    private static bool Same(string a, string b) => a.Length > 0 && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The name apps use for it: its nickname, else the model it serves.</summary>
    public static string AppName(GatewayServer s) => s.Nickname.Length > 0 ? s.Nickname : SendAs(s);

    /// <summary>The name the server answers to; Gufo refuses any other.</summary>
    private static string SendAs(GatewayServer s) => s.ServedModel.Length > 0 ? s.ServedModel : s.ConfiguredModel;

    /// <summary>
    /// The names an app can use now (for errors and /v1/models). With <paramref name="startable"/> (0.61.0, "Start it
    /// when an app asks for it" on), also the stopped servers of the task profile, which a request would start.
    /// </summary>
    public static IReadOnlyList<(string Name, GatewayServer Server, bool Alias)> Names(GatewaySnapshot now, bool startable = false)
    {
        var p = now.ActiveProfile;
        bool usable(GatewayServer s) => s.Running || (startable && !s.Missing && now.MayStart(s));
        var list = new List<(string, GatewayServer, bool)>();
        if (p is not null)
            foreach (var (alias, id) in p.Aliases.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
                if (now.Servers.FirstOrDefault(s => s.Id == id && usable(s)) is { } s) list.Add((alias, s, true));
        // Redesign: each setup by its nickname (the name apps see); servers without one by the model they serve.
        foreach (var s in now.Servers.Where(s => usable(s) && AppName(s).Length > 0).OrderByDescending(s => s.Running))
            if (!list.Any(x => Same(x.Item1, AppName(s)))) list.Add((AppName(s), s, false));
        return list;
    }

    private static string Available(GatewaySnapshot now)
    {
        var names = Names(now);
        return names.Count == 0
            ? "No Gufo servers are running: start one in Gufo Manager."
            : "Available now: " + string.Join(", ", names.Select(n => n.Name)) + ".";
    }

    /// <summary>GET /v1/models: the names available now, OpenAI style; each says which server and model answer it.</summary>
    /// <param name="startable">Also list stopped servers of the task profile, marked "gufo_running": false (start on demand is on).</param>
    public static string ModelList(GatewaySnapshot now, bool startable = false)
    {
        var data = new JsonArray();
        foreach (var (name, server, alias) in Names(now, startable))
            data.Add(new JsonObject
            {
                ["id"] = name,
                ["object"] = "model",
                ["owned_by"] = "gufo-manager",
                ["gufo_server"] = server.Name,
                ["gufo_kind"] = server.Kind,
                ["gufo_model"] = SendAs(server),
                ["gufo_alias"] = alias,
                ["gufo_running"] = server.Running,
            });
        return new JsonObject { ["object"] = "list", ["data"] = data }.ToJsonString(Mcp.McpJson.Compact);
    }

    /// <summary>An OpenAI-style error body.</summary>
    public static string ErrorBody(string message, string type = "invalid_request_error", string? code = "model_not_found") =>
        new JsonObject { ["error"] = new JsonObject { ["message"] = message, ["type"] = type, ["code"] = code } }.ToJsonString(Mcp.McpJson.Compact);
}
