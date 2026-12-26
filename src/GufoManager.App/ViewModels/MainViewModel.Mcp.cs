using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Mcp;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// 0.13.0: Gufo Manager's MCP server. Agents read what runs (list_models, memory_use, list_groups); with the
/// user's OK on the Connect page they can also start and stop servers and switch groups, within the same limits as
/// a group switch: never a server started elsewhere, never one that's busy, never past the GPU memory warning.
/// </summary>
public sealed partial class MainViewModel
{
    public const string McpInstructions =
        "Gufo Manager runs local Gufo AI servers on this PC, each with an OpenAI-style API on 127.0.0.1. Call list_models " +
        "to find a running server's baseUrl and model, then send requests to that server yourself: Gufo Manager never " +
        "routes requests or picks a model.";

    private McpHttpHost? _mcpHost;
    private McpServer? _mcp;
    [ObservableProperty] private string _mcpStatus = "";
    [ObservableProperty] private bool _mcpOn;

    /// <summary>Connect apps: settings use the local HTTP endpoint (true) or start Gufo Manager as a program (stdio).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(McpUseStdio))] private bool _mcpUseHttp = true;
    public bool McpUseStdio { get => !McpUseHttp; set => McpUseHttp = !value; }

    public string McpUrl => McpHttpHost.Url(_host.Settings.McpPort);

    /// <summary>(Re)starts the endpoint as Settings say; on the UI thread.</summary>
    public void StartMcp()
    {
        StopMcp();
        var s = _host.Settings;
        _mcp ??= new McpServer(new LiveMcpTools(this, Dispatcher.CurrentDispatcher), AppVersion.Replace("Gufo Manager ", ""), McpInstructions);
        Gateway.ToolsProblem = "";
        if (!s.McpEnabled)
        {
            McpOn = false;
            McpStatus = "Off. Apps that start Gufo Manager with --mcp still work.";
            return;
        }
        var server = _mcp;
        var ui = Dispatcher.CurrentDispatcher;
        // Redesign: every create, edit or delete from this PC is in Activity, refused ones too (done ones say what changed).
        var host = new McpHttpHost(s.McpPort, (text, authorized, ct) => server.HandleTextAsync(text, new McpCaller
        {
            Authorized = authorized,
            CanManage = AgentAccess.Programs(_host.Settings) == ToolAccess.Edit,
            OnControl = (tool, arg, r, outcome) =>
            {
                if (outcome == McpOutcome.Done || McpServer.Tools.FirstOrDefault(t => t.Name == tool) is not { Manage: true }) return;
                _ = ui.BeginInvoke(() => _host.Activity.Record($"MCP: {tool} {arg}".TrimEnd() + $" ({(outcome == McpOutcome.Cancelled ? "cancelled" : "refused")}: " +
                    SafeText.Line(r.Text, 120) + ")", true));
            },
        }, ct), () => _host.Settings.McpTokenToCheck);
        try
        {
            host.Start();
            _mcpHost = host;
            McpOn = true;
            McpStatus = $"On at {McpUrl} (this PC only). What agents may do is under Connections.";
        }
        catch (SocketException e)
        {
            host.Dispose();
            McpOn = false;
            McpStatus = Gateway.ToolsProblem = $"Couldn't use port {s.McpPort} for the agent tools: {ServerManager.PortProblem(s.McpPort, e)}. Pick another port under Connections, Programs without a connection.";
        }
        OnPropertyChanged(nameof(McpUrl));
    }

    public void StopMcp()
    {
        _mcpHost?.Dispose();
        _mcpHost = null;
    }

    /// <summary>Tool calls from the endpoint's threads, run on the UI thread where the servers' state lives.</summary>
    private sealed class LiveMcpTools(MainViewModel vm, Dispatcher ui) : IMcpTools
    {
        public Task<McpToolResult> CallAsync(string name, JsonObject arguments, CancellationToken ct) => CallAsync(name, arguments, false, ct);

        public Task<McpToolResult> CallAsync(string name, JsonObject arguments, bool remote, CancellationToken ct) =>
            CallAsync(name, arguments, new McpCaller { Remote = remote }, ct);

        public Task<McpToolResult> CallAsync(string name, JsonObject arguments, McpCaller caller, CancellationToken ct) =>
            ui.InvokeAsync(() => caller.Connection is { } c ? vm.McpForConnectionAsync(name, arguments, c, caller.From) : 
                // An agent working for a device may know this PC's own endpoint: that gives it no more than its device has.
                !caller.Remote && McpServer.Tools.Any(t => t.Name == name && t.Control) && vm._host.Tasks.Going.Any(t => t.ConnectionId is not null)
                    ? Task.FromResult(McpToolResult.Error("Not while a task from another device goes on. Apps with their own connection can, and so can you in Gufo Manager."))
                    : vm.McpCallAsync(name, arguments, caller.Remote ? vm.Gateway.AccessNow.Tools : AgentAccess.Programs(vm._host.Settings), caller.Remote)).Task.Unwrap();
    }

    private static McpToolResult Json(JsonNode node) => new(node.ToJsonString(McpJson.Indented));

    /// <param name="may">What the caller may do: programs on this PC, devices with the shared key and connections each have their own.</param>
    private async Task<McpToolResult> McpCallAsync(string name, JsonObject args, ToolAccess may, bool remote = false, ConnectionScope? scope = null)
    {
        switch (name)
        {
            case "list_models":
                // 0.62.1 review: another device sees model file names, not their paths under this PC's folders.
                var directory = BuildServerDirectory(managerRunning: true, scope);
                return new McpToolResult(remote ? McpRedact.Json(JsonNode.Parse(directory))!.ToJsonString(McpJson.Indented) : directory);
            case "memory_use": return await McpMemoryAsync();
            case "list_groups": return McpGroups(may >= ToolAccess.Start, remote, scope);
            case "recent_errors": return await McpRecentErrorsAsync(McpServer.Arg(args, "name") is { } en ? SetupIdFor(en) ?? en : null, remote, scope);
            case "benchmark_results": return await McpBenchmarksAsync(McpServer.Arg(args, "model"));
            case "model_updates": return McpModelUpdates();
            case "settings_advice": return await McpAdviceAsync(McpServer.Arg(args, "name") is { } an ? SetupIdFor(an) ?? an : null, scope);
        }
        if (may < ToolAccess.Start) return McpToolResult.Error(McpServer.ControlOff);
        if (_switching) return McpToolResult.Error("A group switch is running in Gufo Manager. Try again once it's done.");
        if (ManageTools.Contains(name)) return may < ToolAccess.Edit ? McpToolResult.Error(McpServer.ManageOff) : McpManage(name, args, remote);
        return name switch
        {
            "start_model" => McpServer.Arg(args, "name") is { } n ? (SetupIdFor(n) is { } id ? await McpStartAsync(id) : McpToolResult.Error(NotFound(n)))
                : McpToolResult.Error("Give a setup's nickname or a model's name (from list_models)."),
            "stop_model" => McpServer.Arg(args, "name") is { } n ? await McpStopNamedAsync(n) : McpToolResult.Error("Give a setup's nickname or a model's name (from list_models)."),
            "switch_group" => McpServer.Arg(args, "group") is { } p ? await McpSwitchAsync(p) : McpToolResult.Error("Give the group's name or id (from list_groups)."),
            _ => McpToolResult.Error($"Unknown tool: {name}"),
        };
    }

    // ---- 0.33.0: read tools for what went wrong, how fast, what's pending, what to change -------------------------

    /// <summary>The servers an id picks (all when null), or an error naming the ids there are.</summary>
    private (List<ServerProfile> Picked, McpToolResult? Error) McpPick(string? id, Func<ServerProfile, bool>? only = null, ConnectionScope? scope = null)
    {
        var all = _host.Settings.Servers.Where(p => (only?.Invoke(p) ?? true) && (scope is null || scope.Models.Contains(p.Id))).ToList();
        if (id is null) return (all, null);
        var one = all.Where(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).ToList();
        return one.Count > 0 ? (one, null)
            : (one, McpToolResult.Error($"No such server: {SafeText.Line(id)}. The ids are: {string.Join(", ", all.Select(p => p.Id))}."));
    }

    private static List<string> LogLines(string file, int bytes) =>
        FileTail.Read(file, bytes).Split('\n').Select(l => l.TrimEnd('\r')).ToList();

    /// <param name="remote">0.62.0 review: for another device: no log path, and paths and command lines in the log
    /// lines replaced, so only the error text leaves this PC.</param>
    private async Task<McpToolResult> McpRecentErrorsAsync(string? id, bool remote = false, ConnectionScope? scope = null)
    {
        var (picked, err) = McpPick(id, null, scope);
        if (err is not null) return err;
        var procs = await Task.Run(Core.Gufo.GufoProcesses.List);
        var list = new JsonArray();
        foreach (var p in picked)
        {
            var file = _host.Settings.LogFileFor(p);
            var lines = await Task.Run(() => LogLines(file, 64 * 1024));
            bool running = ServerManager.FindProcess(p, procs) is not null;
            var o = new JsonObject { ["id"] = p.Id, ["name"] = p.Name, ["running"] = running };
            if (!remote) o["log"] = file;
            Func<string, string> clean = remote ? McpRedact.Text : s => s;
            if (!running && lines.Any(l => l.Length > 0))
            {
                var why = p.IsOtherEngine ? StopReasons.ExplainEngine(lines, Core.Servers.Engines.Find(p.Engine)?.Name ?? "The engine") : StopReasons.Explain(lines);
                o["stoppedBecause"] = clean(why.Cause);
                if (why.Fix.Length > 0) o["whatToTry"] = clean(why.Fix);
                if (why.Evidence.Length > 0) o["fromLogLine"] = clean(why.Evidence);
            }
            o["recentErrorsAndWarnings"] = new JsonArray(StopReasons.RecentErrors(lines).Select(l => (JsonNode?)JsonValue.Create(clean(l))).ToArray());
            list.Add(o);
        }
        return Json(new JsonObject
        {
            ["note"] = "stoppedBecause is read from the end of the last run's log; a server stopped from Gufo Manager also shows the last run's ending.",
            ["servers"] = list,
        });
    }

    private async Task<McpToolResult> McpBenchmarksAsync(string? model)
    {
        var runs = await Task.Run(TextServer.AllBenchmarkRuns);
        var shown = runs.Where(r => model is null || r.Model.Contains(model, StringComparison.OrdinalIgnoreCase) || r.ModelWithQuant.Contains(model, StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(r => r.Time).Take(20).ToList();
        if (shown.Count == 0)
            return new McpToolResult(model is null ? "No benchmarks yet: run a speed measurement or a quality check on the Run page's Benchmarks tab."
                                                    : $"No benchmarks of a model matching \"{SafeText.Line(model)}\".");
        var list = new JsonArray();
        foreach (var r in shown)
        {
            var o = new JsonObject
            {
                ["kind"] = r.KindText.ToLowerInvariant(),
                ["time"] = r.Time.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                ["model"] = r.Model,
                ["quantization"] = r.Quantization,
                ["gufoVersion"] = r.GufoVersion,
                ["settings"] = r.Settings,
            };
            if (r.TokensPerSecond is { } t) o["tokensPerSecond"] = Math.Round(t, 1);
            if (r.PromptPerSecond is { } pp) o["promptTokensPerSecond"] = Math.Round(pp, 1);
            if (r.MedianTtftMs is { } ttft) o["medianTimeToFirstTokenMs"] = Math.Round(ttft);
            if (r.DraftAcceptance is { } d) o["draftAcceptance"] = Math.Round(d, 3);
            if (r.Passed is { } pass && r.Asked is { } asked) { o["questionsPassed"] = pass; o["questionsAsked"] = asked; }
            if (r.Imported) o["imported"] = true;
            list.Add(o);
        }
        return Json(new JsonObject { ["note"] = "Measured on this PC by Gufo Manager, newest first (at most 20).", ["runs"] = list });
    }

    private McpToolResult McpModelUpdates()
    {
        var rows = Models.Rows.Where(r => r.HasUpdate).ToList();
        if (rows.Count == 0) return new McpToolResult("No pending model updates: every installed model has the files the installed Gufo pins.");
        var list = new JsonArray();
        foreach (var r in rows)
        {
            var o = new JsonObject { ["id"] = r.Id, ["name"] = r.Name, ["whatChanges"] = r.UpdateText };
            if (r.Update is { DownloadBytes: > 0 } u) o["downloadBytes"] = u.DownloadBytes;
            if (r.UsedBy.Length > 0) o["usedBy"] = r.UsedBy;
            list.Add(o);
        }
        return Json(new JsonObject
        {
            ["note"] = "Gufo Manager updates a model only when the user asks (Models page, Update...). A running server using it is stopped first, with the user's OK.",
            ["updates"] = list,
        });
    }

    private async Task<McpToolResult> McpAdviceAsync(string? id, ConnectionScope? scope = null)
    {
        var (picked, err) = McpPick(id, p => p.Kind == ServerKind.Llm, scope);
        if (err is not null) return err;
        if (picked.Count == 0) return new McpToolResult("There's no text server to advise on.");
        var list = new JsonArray();
        foreach (var p in picked)
        {
            var file = _host.Settings.LogFileFor(p);
            var (measure, load) = await Task.Run(() =>
            {
                var lines = LogLines(file, 8 * 1024 * 1024).Select(GufoLog.Parse).ToList();
                return (SettingsAdvice.Measure(lines), GufoLog.LastLoad(lines));
            });
            int context = load?.Context ?? p.Context, sessions = load?.Sessions ?? p.Sessions;
            list.Add(new JsonObject
            {
                ["id"] = p.Id,
                ["name"] = p.Name,
                ["context"] = context,
                ["sessions"] = sessions,
                ["requestsMeasured"] = measure.Requests,
                ["largestRequestTokens"] = measure.LargestTokens,
                ["mostRequestsAtOnce"] = measure.MostAtOnce,
                ["since"] = measure.Since,
                ["suggestions"] = new JsonArray(SettingsAdvice.Advise(measure, context, sessions).Select(a => (JsonNode?)JsonValue.Create(a)).ToArray()),
            });
        }
        return Json(new JsonObject
        {
            ["note"] = "Measured on this machine from Gufo's log. Nothing is changed; Gufo's own recommendations still apply.",
            ["servers"] = list,
        });
    }

    private async Task<McpToolResult> McpMemoryAsync()
    {
        await FreshMemoryAsync();
        if (_memory is not { } m)
            return new McpToolResult("GPU memory isn't known yet: Gufo Manager learns the GPU's size once the text server has loaded a model.");
        var servers = new JsonArray();
        foreach (var u in m.Servers) servers.Add(new JsonObject { ["name"] = u.Name, ["bytes"] = u.Bytes });
        return Json(new JsonObject
        {
            ["summary"] = m.Summary,
            ["totalBytes"] = m.Total,
            ["usedBytes"] = Math.Max(m.Used, m.ServersBytes),
            ["freeBytes"] = m.Free,
            ["percentUsed"] = Math.Round(m.Percent, 1),
            ["warnPercent"] = m.WarnPercent,
            ["overWarning"] = m.OverWarning,
            ["servers"] = servers,
            ["otherProgramsBytes"] = m.Other,
        });
    }

    /// <param name="remote">For another device: names and text with paths taken out, as for list_models.</param>
    private McpToolResult McpGroups(bool mayStart, bool remote = false, ConnectionScope? scope = null)
    {
        var now = ServersNow(details: false);
        var groups = scope?.Groups ?? _host.Settings.Groups;
        IEnumerable<string> Names(IEnumerable<ServerNow> all) => all.Select(x => scope is null || scope.Models.Contains(x.Id) ? x.Name : "another model");
        var active = groups.OrderByDescending(g => g.Id == _host.Settings.LastGroupId).FirstOrDefault(p => ModelGroups.State(p, now) == GroupState.Running);
        var list = new JsonArray();
        foreach (var p in groups)
        {
            var servers = new JsonArray();
            foreach (var id in p.Models)
                if (now.FirstOrDefault(x => x.Id == id) is { } x)
                {
                    var setup = _host.Settings.FindServer(id);
                    servers.Add(new JsonObject
                    {
                        ["id"] = x.Id, ["name"] = x.Name, ["nickname"] = setup?.Nickname, ["running"] = x.Running,
                        ["memoryGb"] = x.Estimate is { } e ? Math.Round(e.Bytes / 1e9, 1) : null,
                        ["loadSeconds"] = x.LoadSeconds > 0 ? x.LoadSeconds : null,
                    });
                }
            var plan = ModelGroups.Switch(p, now);
            list.Add(new JsonObject
            {
                ["id"] = p.Id, ["name"] = p.Name, ["servers"] = servers, ["active"] = p == active,
                ["startsWithGufoManager"] = p.Id == _host.Settings.StartupGroupId,
                // Redesign: what a switch now would do, as the switch preview says it
                ["switchWouldStop"] = new JsonArray(Names(plan.Stop).Select(s => (JsonNode)s).ToArray()),
                ["switchWouldStart"] = new JsonArray(Names(plan.Start).Select(s => (JsonNode)s).ToArray()),
                ["switchTime"] = GroupSwitch.TimeText(plan) is { Length: > 0 } t ? t : null,
            });
        }
        var result = new JsonObject
        {
            ["activeGroup"] = active?.Name,
            ["groups"] = list,
            ["controlToolsOn"] = mayStart,
        };
        return Json(remote ? McpRedact.Json(result)! : result);
    }

    /// <summary>Why a start would go past the GPU memory warning, or null when it wouldn't (or nothing is known).</summary>
    private async Task<string?> McpMemoryRefusalAsync(ServerProfile p, string what)
    {
        if (_host.Settings.GpuTotalBytes <= 0) return null;
        await FreshMemoryAsync();
        if (_memory is not { } known) return null;
        var plan = WithPending(known);
        var estimate = EstimateFor(p);
        return plan.StartWarning(what, estimate)?.Replace("Start anyway?",
            "Gufo Manager doesn't do that through MCP; the user can start it in Gufo Manager if they want to.");
    }

    private void McpNotify(string what) => _host.RaiseNotify("Gufo Manager", $"An agent (through MCP) {what}.", page: Pages.Server);

    private static string NotFound(string name) =>
        $"No setup or installed model is called \"{SafeText.Line(name)}\". list_models gives the names; servers started outside Gufo Manager " +
        "have none, and Gufo Manager can't start or stop them.";

    /// <summary>
    /// Redesign: a setup's id from a name an agent used: its name (nickname) or a model's name (its default setup). Not
    /// its internal id: that stays the first name after a rename, and would reach a setup by a name it no longer has.
    /// </summary>
    private string? SetupIdFor(string name) => Setups.Resolve(_host.Settings, name, Runnable())?.Id;

    /// <summary>stop_model: the named setup, or, for a model's name, its setup that runs (the default first).</summary>
    private async Task<McpToolResult> McpStopNamedAsync(string name) =>
        StopIdFor(name) is { } id ? await McpStopAsync(id) : McpToolResult.Error(NotFound(name));

    private string? StopIdFor(string name, IReadOnlySet<string>? among = null)
    {
        var s = _host.Settings;
        var now = ServersNow(details: false);
        var runningOfModel = Runnable().FirstOrDefault(m => m.Key.Equals(name, StringComparison.OrdinalIgnoreCase) || m.Model.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } model
            ? Setups.For(s, model).FirstOrDefault(p => (among is null || among.Contains(p.Id)) && now.Any(x => x.Id == p.Id && x.Running)) : null;
        return runningOfModel?.Id ?? SetupIdFor(name);
    }

    private const string NoAccess = "This connection no longer has access to that.";

    /// <param name="still">For a connection: whether it may still do this, asked once it's this start's turn.</param>
    private async Task<McpToolResult> McpStartAsync(string id, Func<bool>? still = null)
    {
        using var turn = await TurnWithinAsync(TimeSpan.FromMinutes(2), default);   // one start is decided at a time
        if (turn is null) return McpToolResult.Error(OthersStarting);
        if (still?.Invoke() == false) return McpToolResult.Error(NoAccess);
        var t = TextServer;
        // 0.65.4: refused here, so the agent is told why and no message box opens on this PC.
        if (_host.Servers.StartsHeld && (id == t.Profile.Id ? t.Profile : OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == id)?.Profile) is { IsOtherEngine: false })
            return McpToolResult.Error(ServerManager.StartsHeldText);
        if (id == t.Profile.Id)
        {
            var what = $"the text server ({t.ModelName})";
            if (t.State == ServerState.External)
                return McpToolResult.Error($"A server started outside Gufo Manager is on the text server's port {t.Profile.Port}; Gufo Manager leaves it alone.");
            if (t.IsManagedRunning) return new McpToolResult($"The text server ({t.ModelName}) is already {(t.State == ServerState.Starting ? "starting" : "running")}.");
            if (t.Busy) return McpToolResult.Error("The text server is in the middle of starting or stopping. Try again shortly.");
            if (t.ValidationText.Length > 0) return McpToolResult.Error($"The text server's settings need fixing in Gufo Manager first: {t.ValidationText}");
            if (t.FailedLastCheck) return McpToolResult.Error($"{t.ModelName}'s files failed their last check, so Gufo Manager won't start it through MCP. The user can repair it on the Models page.");
            if (await McpMemoryRefusalAsync(t.Profile, what) is { } refusal) return McpToolResult.Error(refusal);
            if (await t.StartForSwitchAsync(ask: false) is { } why) return McpToolResult.Error($"{Cap(what)} didn't start: {why}");
            NoteStart(t.Profile, auto: true);
            McpNotify($"started {what}");
            return new McpToolResult($"Starting {what} on port {t.Profile.Port}. It's ready when list_models shows it running.");
        }
        if (OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == id) is not { Profile: { } p } row) return McpToolResult.Error(NotFound(id));
        var name = $"the {p.Kind.DisplayName()} server ({p.Model}, port {row.Port})";
        if (row.IsRunning) return new McpToolResult($"{Cap(name)} is already running.");
        if (await McpMemoryRefusalAsync(p, name) is { } r2) return McpToolResult.Error(r2);
        if (await OtherServers.StartForSwitchAsync(row) is { } err) return McpToolResult.Error($"{Cap(name)} didn't start: {err}");
        NoteStart(p, auto: true);
        McpNotify($"started {name}");
        await PollAsync();
        return new McpToolResult($"Starting {name}. It's ready when list_models shows it running.");
    }

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private async Task<McpToolResult> McpStopAsync(string id, bool notify = true)
    {
        if (id == TextServer.Profile.Id && TextServer.State == ServerState.External)
            return McpToolResult.Error("The server on the text server's port was started outside Gufo Manager; Gufo Manager leaves it alone.");
        var s = ServersNow().FirstOrDefault(x => x.Id == id);
        if (s is null) return McpToolResult.Error(NotFound(id));
        if (!s.Running) return new McpToolResult($"{s.Name} isn't running.");
        if (s.Busy is not null) return McpToolResult.Error($"{s.Name} is busy ({s.Busy}), so Gufo Manager didn't stop it.");
        if (id == TextServer.Profile.Id)
        {
            if (TextServer.Busy) return McpToolResult.Error("The text server is in the middle of starting or stopping. Try again shortly.");
            await TextServer.StopForSwitchAsync();
        }
        else if (OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == id) is { } row) await OtherServers.StopForSwitchAsync(row);
        if (notify) McpNotify($"stopped {s.Name}");
        await PollAsync();
        return new McpToolResult($"Stopped {s.Name}.");
    }

    private async Task<McpToolResult> McpSwitchAsync(string which, IReadOnlySet<string>? mayStop = null, Func<bool>? still = null)
    {
        var groups = _host.Settings.Groups;
        var group = groups.FirstOrDefault(p => p.Id == which) ?? groups.FirstOrDefault(p => p.Name.Equals(which, StringComparison.OrdinalIgnoreCase));
        if (group is null)
            return McpToolResult.Error(groups.Count == 0 ? "The user has no groups." :
                $"No group called \"{SafeText.Line(which)}\". list_groups gives the names.");
        if (_host.Servers.StartsHeld) return McpToolResult.Error(ServerManager.StartsHeldText);
        using var turn = await TurnWithinAsync(TimeSpan.FromMinutes(2), default);
        if (turn is null) return McpToolResult.Error(OthersStarting);
        if (still?.Invoke() == false) return McpToolResult.Error(NoAccess);
        await FreshMemoryAsync();
        var plan = ModelGroups.Switch(group, ServersNow());
        // Checked again on the plan that runs: what runs may have changed while this waited for its turn.
        if (mayStop is not null && plan.Stop.Any(x => !mayStop.Contains(x.Id))) return McpToolResult.Error("That would stop models this connection can't use, so Gufo Manager didn't switch.");
        if (plan.NothingToDo) return new McpToolResult($"What runs now is already \"{group.Name}\".");
        if (NotDownloaded(plan) is { Count: > 0 } missing)
            return McpToolResult.Error($"\"{group.Name}\" has models that aren't downloaded ({string.Join(", ", missing)}), so Gufo Manager didn't switch. The user can get them on the Models page.");
        if (plan.CutsSomethingOff)
            return McpToolResult.Error($"Switching to \"{group.Name}\" would stop busy servers ({string.Join("; ", plan.Stop.Where(x => x.Busy is not null).Select(x => $"{x.Name}: {x.Busy}"))}), so Gufo Manager didn't switch.");
        if (!_host.Settings.MayStopHandStarted && plan.Stop.Where(x => !_autoStarted.Contains(x.Id)).Select(x => x.Name).ToList() is { Count: > 0 } mine)
            return McpToolResult.Error($"Switching to \"{group.Name}\" would stop models the user started ({string.Join(", ", mine)}), so Gufo Manager didn't switch. The user can switch on the Run page, or allow it there (Options for groups).");
        if (_memory is { } known && WithPending(known) is { Total: > 0 } m && GroupSwitch.UsedAfter(plan, Math.Max(m.Used, m.ServersBytes)) * 100.0 / m.Total >= m.WarnPercent)
            return McpToolResult.Error($"Switching to \"{group.Name}\" would take GPU memory past the user's {m.WarnPercent}% warning, so Gufo Manager didn't switch. The user can switch in Gufo Manager if they want to.");
        var errors = await RunPlanAsync(group, plan, auto: true);
        McpNotify($"switched to the \"{group.Name}\" group");
        await PollAsync();
        var parts = new List<string>();
        if (plan.Stop.Count > 0) parts.Add("stopped " + string.Join(", ", plan.Stop.Select(x => x.Name)));
        if (plan.Start.Count > 0) parts.Add("started " + string.Join(", ", plan.Start.Select(x => x.Name)));
        var text = errors.Cancelled ? $"The user cancelled switching to \"{group.Name}\" in Gufo Manager {errors.CancelledNote}; what already stopped or started stays so."
            : $"Switched to \"{group.Name}\": {string.Join("; ", parts)}.";
        return errors.Count == 0 ? new McpToolResult(text + " Servers that are starting are ready when list_models shows them running.")
                                 : McpToolResult.Error(text + " These didn't start: " + string.Join("; ", errors));
    }

    // ---- Connect apps: MCP settings for each harness
    private McpConnection McpConnectionNow => new(McpUseHttp, McpUrl, AppHost.ExePath, _host.Settings.McpTokenInUse);

    /// <summary>False (with a note) when the settings would point at an endpoint that's turned off.</summary>
    private bool McpHttpUsable()
    {
        if (!McpUseHttp || _host.Settings.McpEnabled) return true;
        TextServer.CopiedText = "Agent tools are turned off under Connections: turn them on, or choose \"Start Gufo Manager as a program\".";
        return false;
    }

    private void CopyWithKey(string app, string text)
    {
        Shell.CopySecret(text);
        TextServer.CopiedText = $"Copied Gufo Manager's setting for {app}.";
    }

    private void CopyMcp(string app, string text)
    {
        if (!McpHttpUsable()) return;
        Shell.CopySecret(text);   // it may hold a key
        TextServer.CopiedText = $"Copied MCP settings for {app}, connecting " + (McpUseHttp ? $"at {McpUrl}." : "by starting Gufo Manager as a program.");
    }

    [RelayCommand] private void CopyMcpClaudeCode() => CopyMcp("Claude Code (a command to run in a terminal)", McpClientConfig.ClaudeCode(McpConnectionNow));
    [RelayCommand] private void CopyMcpVsCode() => CopyMcp("VS Code (Copilot)", McpClientConfig.Copilot(McpConnectionNow));
    [RelayCommand] private void CopyMcpHermes() => CopyMcp("Hermes", McpClientConfig.Hermes(McpConnectionNow));
    [RelayCommand] private void CopyMcpLmStudio() => CopyMcp("LM Studio (mcp.json)", McpClientConfig.LmStudio(McpConnectionNow));
    [RelayCommand] private void CopyMcpContinue() => CopyMcp("Continue", McpClientConfig.Continue(McpConnectionNow));

    [RelayCommand] private void WriteMcpVsCode() { if (McpHttpUsable()) WriteMcpVsCode(McpConnectionNow); }

    private void WriteMcpVsCode(McpConnection c)
    {
        var path = McpClientConfig.CopilotConfigPath;
        try
        {
            var existing = File.Exists(path) ? File.ReadAllText(path) : null;
            ApplyMcpFile(c, "GitHub Copilot", path, existing, McpAppFiles.PlanCopilot(existing, c), McpClientConfig.Copilot(c),
                "the gufo-manager entry in its MCP servers (VS Code, the Copilot app and Copilot CLI share them)", "Copilot picks it up when its MCP servers restart.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error($"Couldn't change {path}: {ErrorHints.Explain(e)}"); }
    }

    [RelayCommand] private void WriteMcpHermes() { if (McpHttpUsable()) WriteMcpHermes(McpConnectionNow); }

    private void WriteMcpHermes(McpConnection c)
    {
        var path = McpClientConfig.HermesConfigPath;
        try
        {
            if (!File.Exists(path))
            {
                Shell.Info("Hermes's settings weren't found. Gufo Manager looked in:\n\n" + string.Join("\n", McpClientConfig.HermesConfigCandidates) +
                           "\n\nHermes may run in WSL, or use another folder (HERMES_HOME). Use \"Copy for Hermes\" and add the setting to its config.yaml by hand.");
                return;
            }
            var existing = File.ReadAllText(path);
            ApplyMcpFile(c, "Hermes", path, existing, McpClientConfig.PlanHermes(existing, c), McpClientConfig.Hermes(c),
                "the gufo-manager entry in its mcp_servers section", "Hermes picks it up when it restarts.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error($"Couldn't change {path}: {ErrorHints.Explain(e)}"); }
    }

    [RelayCommand] private void WriteMcpLmStudio() { if (McpHttpUsable()) WriteMcpLmStudio(McpConnectionNow); }

    private void WriteMcpLmStudio(McpConnection c)
    {
        var path = McpAppFiles.LmStudioConfigPath;
        try
        {
            if (!Directory.Exists(Path.GetDirectoryName(path)))
            {
                if (Shell.Confirm($"LM Studio's folder wasn't found ({Path.GetDirectoryName(path)}).\n\nCopy the setting for LM Studio instead, to paste in Program, Install, Edit mcp.json?", "LM Studio and Gufo Manager's tools"))
                    CopyWithKey("LM Studio", McpClientConfig.LmStudio(c));
                return;
            }
            string? existing = File.Exists(path) ? File.ReadAllText(path) : null;
            ApplyMcpFile(c, "LM Studio", path, existing, McpAppFiles.PlanLmStudio(existing, c), McpClientConfig.LmStudio(c),
                "the gufo-manager entry in mcp.json", "LM Studio picks it up when you reload its tools or restart it. Its own models get Gufo Manager's tools; it can't use Gufo's models.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error($"Couldn't change {path}: {ErrorHints.Explain(e)}"); }
    }

    [RelayCommand] private void WriteMcpContinue() { if (McpHttpUsable()) WriteMcpContinue(McpConnectionNow); }

    private void WriteMcpContinue(McpConnection c)
    {
        var path = McpAppFiles.ContinueConfigPath;
        try
        {
            if (!File.Exists(path))
            {
                var why = File.Exists(Path.Combine(McpAppFiles.ContinueHome, "config.json"))
                    ? $"Continue uses the older config.json in {McpAppFiles.ContinueHome}; Gufo Manager only changes config.yaml."
                    : $"Continue's config.yaml wasn't found ({path}). Continue makes it the first time it starts.";
                if (Shell.Confirm(why + "\n\nCopy the setting for Continue instead?", "Continue and Gufo Manager's tools")) CopyWithKey("Continue", McpClientConfig.Continue(c));
                return;
            }
            var existing = File.ReadAllText(path);
            ApplyMcpFile(c, "Continue", path, existing, McpAppFiles.PlanContinue(existing, c), McpClientConfig.Continue(c),
                "the \"Gufo Manager\" item in its mcpServers list", "Continue picks it up when it reloads its settings.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error($"Couldn't change {path}: {ErrorHints.Explain(e)}"); }
    }

    /// <summary>
    /// Shows what adding or updating an app's MCP entry does, then writes it with a copy of the file beside it, an
    /// Activity line and Undo. An entry that matches only says so; a file it can't change safely is left alone,
    /// and the setting is copied only if you say so.
    /// </summary>
    private void ApplyMcpFile(McpConnection c, string app, string path, string? existing, McpClientConfig.McpFilePlan plan, string copyText, string where, string pickUp, bool model = false)
    {
        var title = model ? $"{app} and your models" : $"{app} and Gufo Manager's tools";
        if (plan.Change == McpClientConfig.HermesChange.AlreadyThere)
        {
            if (model) { Shell.Info($"{app} already has this. Nothing to change.", title); return; }
            Shell.Info($"{app} is already connected to Gufo Manager's tools, at {c.Url}" + (c.SendsToken ? ", with the MCP token." : ".") +
                       $"\n\nNothing to change. New tools need no change in the file: {app} gets the list when it connects, so restart {app} to see them.", title);
            return;
        }
        if (plan.Change == McpClientConfig.HermesChange.CantMerge || plan.Text is null)
        {
            if (model)
            {
                Shell.Info($"Gufo Manager can't change {path} safely (it isn't laid out the way Gufo Manager expects), so it leaves the file alone. Add the address and key in {app} by hand.", title);
                return;
            }
            if (!Shell.Confirm($"Gufo Manager can't change {path} safely (it isn't laid out the way Gufo Manager expects, or its entry has settings Gufo Manager doesn't know), so it leaves the file alone.\n\n" +
                    "Copy Gufo Manager's setting, to add or fix it by hand?", title)) return;
            Shell.CopySecret(copyText);
            TextServer.CopiedText = $"Copied Gufo Manager's setting for {app}" + (c.SendsToken ? " (with the MCP token)." : ".");
            return;
        }
        bool update = plan.Change == McpClientConfig.HermesChange.Updated;
        var intro = update
            ? $"{app}'s Gufo Manager entry is out of date: its address, token or command isn't what Gufo Manager uses now. Only those settings change; the entry's other settings stay."
            : (model ? $"{app} gets one of your models: {where}" : $"{app} gets Gufo Manager's tools (its MCP server): {where}") + (existing is null ? ", in a new file." : ".");
        if (!Shell.ConfirmConnect(update ? $"Update {app}" : $"Add to {app}", intro, path,
                update ? "The entry after the change:" : "The entry Gufo Manager adds:", plan.NewEntry ?? "",
                update ? "The entry now:" : null, update ? plan.OldEntry : null,
                "Nothing else in the file changes, and a copy is saved beside it first. Keys show only their last 4 characters here; the file holds them whole, as plain text. " + pickUp,
                update ? "Update" : "Add")) return;
        if ((File.Exists(path) ? File.ReadAllText(path) : null) != existing)
        {
            Shell.Info($"{path} changed while this was open, so Gufo Manager left it as it is. Try again.", title);
            return;
        }
        var backup = McpClientConfig.Backup(path, DateTime.Now);
        McpClientConfig.Write(path, plan.Text);
        var done = update ? $"Updated {app}'s Gufo Manager entry." : model ? $"Added your model to {app}." : $"Added Gufo Manager's tools to {app}.";
        TextServer.CopiedText = $"{(update ? "Updated" : "Added to")} {path}" + (backup is null ? " (created)." : $" (the old file is kept as {Path.GetFileName(backup)}).");
        _host.Activity.Record(done + " " + path);
        var written = plan.Text;
        Services.UndoBar.Instance.Offer(done, () =>
        {
            try
            {
                if (File.Exists(path) && File.ReadAllText(path) != written)
                {
                    Shell.Info($"{app}'s settings changed since, so Gufo Manager left them as they are." + (backup is null ? "" : $" The old file is {backup}."), title);
                    return false;
                }
                if (existing is null) File.Delete(path);
                else McpClientConfig.Write(path, existing);
                if (backup is not null) File.Delete(backup);
                TextServer.CopiedText = $"Put {app}'s settings back as they were.";
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error($"Couldn't put {path} back: {ErrorHints.Explain(e)}"); return false; }
        });
    }
}
