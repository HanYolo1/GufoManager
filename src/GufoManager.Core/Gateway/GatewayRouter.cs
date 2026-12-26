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

/// <summary>What the Gateway may use now: the servers, and the groups in use (whose models may start on demand).</summary>
/// <param name="InUse">The groups in use (<see cref="ModelGroups.InUse"/>), in the user's order.</param>
/// <param name="AllGroups">Every group.</param>
public sealed record GatewaySnapshot(IReadOnlyList<GatewayServer> Servers, IReadOnlyList<ModelGroup> InUse, IReadOnlyList<ModelGroup> AllGroups)
{
    /// <summary>0.62.0: apps may start any of Gufo Manager's servers, not only those of the groups in use.</summary>
    public bool StartAny { get; init; }

    /// <summary>Whether a request may start this stopped server (start on demand on): one of Gufo Manager's, in a
    /// group in use unless <see cref="StartAny"/>.</summary>
    public bool MayStart(GatewayServer s) => s.Id is not null && (StartAny || InUse.Any(g => g.Models.Contains(s.Id)));

    /// <summary>Whether a request may start a stopped model at all.</summary>
    public bool StartAllowed { get; init; } = true;

    /// <summary>
    /// What one connection sees: its groups' models and nothing else, so lists and errors can't tell that others exist.
    /// Null (a program on this PC, or "Existing devices") sees everything, as before.
    /// </summary>
    public GatewaySnapshot For(Connection? c)
    {
        if (c is null) return this;
        var groups = c.AllModels ? AllGroups : AllGroups.Where(g => c.Groups.Contains(g.Id)).ToList();
        var ids = groups.SelectMany(g => g.Models).ToHashSet(StringComparer.Ordinal);
        return new GatewaySnapshot(c.AllModels ? Servers : Servers.Where(s => s.Id is { } id && ids.Contains(id)).ToList(),
            InUse.Where(groups.Contains).ToList(), groups) { StartAny = c.MayStart, StartAllowed = c.MayStart };
    }

    /// <summary>"group Coding", "groups Coding and Voice" or "a group in use", for errors.</summary>
    public string InUseText => InUse.Count == 0 ? "a group in use" : (InUse.Count == 1 ? "group " : "groups ") + GroupSwitch.Join(InUse.Select(g => $"\"{g.Name}\"").ToList());

    public static readonly GatewaySnapshot Empty = new(Array.Empty<GatewayServer>(), Array.Empty<ModelGroup>(), Array.Empty<ModelGroup>());
}

/// <summary>Where a request goes: the server and the model name to send it (the served name), or an error.</summary>
/// <param name="Startable">0.46.0: when refused because a server of the group is stopped, that server (it may be started on demand).</param>
public sealed record GatewayRoute(GatewayServer? Server, string? Model, string? Error, int Status = 200, GatewayServer? Startable = null)
{
    public bool Ok => Server is not null;
    public static GatewayRoute Fail(string error, int status = 404, GatewayServer? startable = null) => new(null, null, error, status, startable);
}

/// <summary>
/// 0.45.0: the Gateway's routing. It never picks a model on its own: a request goes to the setup the app names (by
/// its name, or a model's own name for that model's default setup). Nothing else. Redesign: no aliases any more.
/// </summary>
public static class GatewayRouter
{
    public static GatewayRoute Resolve(string? model, GatewaySnapshot now)
    {
        if (string.IsNullOrWhiteSpace(model))
            return GatewayRoute.Fail("Name a model in the request's \"model\" field. " + Available(now), 400);
        model = model.Trim();

        // Redesign: the same rule as MCP (Setups.Pick): a model's name means its default setup, else a setup's nickname.
        var setups = now.Servers.Where(s => s.Id is not null).ToList();
        // A model's default setup that is stopped and may not be started gives way to the rules below (another server of
        // that model that runs, or one of the group's), which also say why nothing could be used.
        if (Setups.Pick(model, setups, s => s.Nickname, s => new[] { s.ConfiguredModel, s.ServedModel }, s => s.IsDefault, anyOfModel: false) is { } setup
            && (setup.Running || now.MayStart(setup) || Same(setup.Nickname, model)))
        {
            if (setup.Running) return new GatewayRoute(setup, SendAs(setup), null);
            if (setup.Missing) return GatewayRoute.Fail(MissingText($"\"{model}\"", setup), 503);
            return GatewayRoute.Fail(now.MayStart(setup)
                    ? $"\"{model}\" ({setup.Name}) isn't running. Start it in Gufo Manager, or switch to a group that runs it."
                    : $"\"{model}\" ({setup.Name}) isn't running, and apps may start only models of {now.InUseText}. Start it in Gufo Manager.",
                503, now.MayStart(setup) ? setup : null);
        }

        // 2. A real model name: the server that runs it (its default setup first).
        var running = now.Servers.Where(s => s.Running).OrderByDescending(s => s.IsDefault).ToList();
        var byName = running.FirstOrDefault(s => Same(s.ServedModel, model)) ?? running.FirstOrDefault(s => Same(s.ConfiguredModel, model));
        if (byName is not null) return new GatewayRoute(byName, SendAs(byName), null);

        // 3. Not here: say why.
        // 0.61.0: several servers may use one model; the group's own comes first, as the model list names it (a
        // phone picked a listed model and got another server of that model, outside the group, which can't start).
        // 0.62.0: or any of Gufo Manager's servers, when the user lets apps start any.
        bool inGroup(GatewayServer s) => now.MayStart(s);
        var matches = now.Servers.Where(s => !s.Running && (Same(s.ServedModel, model) || Same(s.ConfiguredModel, model))).OrderByDescending(s => s.IsDefault).ToList();
        var stopped = matches.FirstOrDefault(s => inGroup(s) && !s.Missing) ?? matches.FirstOrDefault(inGroup) ?? matches.FirstOrDefault();
        if (stopped is { Missing: true })
            return GatewayRoute.Fail(MissingText($"Model \"{model}\"", stopped), 503);
        if (stopped is not null)
            return GatewayRoute.Fail(inGroup(stopped) || now.InUse.Count == 0
                    ? $"Model \"{model}\" ({stopped.Name}) isn't running. Start it in Gufo Manager, or switch to a group that runs it."
                    : $"Model \"{model}\" ({stopped.Name}) isn't running, and apps may start only models of {now.InUseText}. Start it in Gufo Manager, or switch to a group that runs it.",
                503, inGroup(stopped) ? stopped : null);
        return GatewayRoute.Fail($"No Gufo server here answers to \"{model}\". " + Available(now));
    }

    private static string MissingText(string what, GatewayServer s) =>
        $"{what} ({s.Name}) can't start: its model, {s.ConfiguredModel}, isn't installed. Get it on Gufo Manager's Models page, or set {s.Name} to a model you have.";

    private static bool Same(string a, string b) => a.Length > 0 && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The name apps use for it: its nickname, else the model it serves.</summary>
    public static string AppName(GatewayServer s) => s.Nickname.Length > 0 ? s.Nickname : SendAs(s);

    /// <summary>The name the server answers to; Gufo refuses any other.</summary>
    private static string SendAs(GatewayServer s) => s.ServedModel.Length > 0 ? s.ServedModel : s.ConfiguredModel;

    /// <summary>
    /// The names an app can use now (for errors and /v1/models). With <paramref name="startable"/> (0.61.0, "Start it
    /// when an app asks for it" on), also the stopped servers of the group, which a request would start.
    /// </summary>
    public static IReadOnlyList<(string Name, GatewayServer Server)> Names(GatewaySnapshot now, bool startable = false)
    {
        bool usable(GatewayServer s) => s.Running || (startable && !s.Missing && now.MayStart(s));
        var list = new List<(string, GatewayServer)>();
        // Redesign: each setup by its name (the name apps see); servers without one by the model they serve.
        foreach (var s in now.Servers.Where(s => usable(s) && AppName(s).Length > 0).OrderByDescending(s => s.Running))
            if (!list.Any(x => Same(x.Item1, AppName(s)))) list.Add((AppName(s), s));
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
    /// <param name="startable">Also list stopped servers of the group, marked "gufo_running": false (start on demand is on).</param>
    public static string ModelList(GatewaySnapshot now, bool startable = false)
    {
        var data = new JsonArray();
        foreach (var (name, server) in Names(now, startable))
            data.Add(new JsonObject
            {
                ["id"] = name,
                ["object"] = "model",
                ["owned_by"] = "gufo-manager",
                ["gufo_server"] = server.Name,
                ["gufo_kind"] = server.Kind,
                ["gufo_model"] = SendAs(server),
                ["gufo_running"] = server.Running,
            });
        return new JsonObject { ["object"] = "list", ["data"] = data }.ToJsonString(Mcp.McpJson.Compact);
    }

    /// <summary>An OpenAI-style error body.</summary>
    public static string ErrorBody(string message, string type = "invalid_request_error", string? code = "model_not_found") =>
        new JsonObject { ["error"] = new JsonObject { ["message"] = message, ["type"] = type, ["code"] = code } }.ToJsonString(Mcp.McpJson.Compact);
}
