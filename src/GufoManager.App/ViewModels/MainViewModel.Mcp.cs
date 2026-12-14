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
/// 0.13.0: Gufo Manager's MCP server. Agents read what runs (list_servers, memory_use, list_profiles); with the
/// user's OK in Settings they can also start and stop servers and switch task profiles, within the same limits as
/// a profile switch: never a server started elsewhere, never one that's busy, never past the GPU memory warning.
/// </summary>
public sealed partial class MainViewModel
{
    public const string McpInstructions =
        "Gufo Manager runs local Gufo AI servers on this PC, each with an OpenAI-style API on 127.0.0.1. Call list_servers " +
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
        var control = !s.McpControl ? "Starting, stopping and profile switches are off (turn them on in Settings)."
            : s.McpTokenInUse is not null ? "Starting, stopping and profile switches are on, for apps with the token."
            : "Starting, stopping and profile switches are on.";
        if (!s.McpEnabled)
        {
            McpOn = false;
            McpStatus = "Off. Apps that start Gufo Manager with --mcp still work.";
            return;
        }
        var server = _mcp;
        var host = new McpHttpHost(s.McpPort, (text, authorized, ct) => server.HandleTextAsync(text, authorized, ct), () => _host.Settings.McpTokenInUse);
        try
        {
            host.Start();
            _mcpHost = host;
            McpOn = true;
            McpStatus = $"On at {McpUrl} (this PC only). {control}";
        }
        catch (SocketException)
        {
            host.Dispose();
            McpOn = false;
            McpStatus = $"Couldn't use port {s.McpPort}: another program has it. Pick another port in Settings.";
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
        public Task<McpToolResult> CallAsync(string name, JsonObject arguments, CancellationToken ct) =>
            ui.InvokeAsync(() => vm.McpCallAsync(name, arguments)).Task.Unwrap();
    }

    private static McpToolResult Json(JsonNode node) => new(node.ToJsonString(McpJson.Indented));

    private async Task<McpToolResult> McpCallAsync(string name, JsonObject args)
    {
        switch (name)
        {
            case "list_servers": return new McpToolResult(BuildServerDirectory(managerRunning: true));
            case "memory_use": return McpMemory();
            case "list_profiles": return McpProfiles();
            case "recent_errors": return await McpRecentErrorsAsync(McpServer.Arg(args, "id"));
            case "benchmark_results": return await McpBenchmarksAsync(McpServer.Arg(args, "model"));
            case "model_updates": return McpModelUpdates();
            case "settings_advice": return await McpAdviceAsync(McpServer.Arg(args, "id"));
        }
        if (!_host.Settings.McpControl) return McpToolResult.Error(McpServer.ControlOff);
        if (_switching) return McpToolResult.Error("A profile switch is running in Gufo Manager. Try again once it's done.");
        return name switch
        {
            "start_server" => McpServer.Arg(args, "id") is { } id ? await McpStartAsync(id) : McpToolResult.Error("Give the server's id (from list_servers)."),
            "stop_server" => McpServer.Arg(args, "id") is { } id ? await McpStopAsync(id) : McpToolResult.Error("Give the server's id (from list_servers)."),
            "switch_profile" => McpServer.Arg(args, "profile") is { } p ? await McpSwitchAsync(p) : McpToolResult.Error("Give the profile's name or id (from list_profiles)."),
            _ => McpToolResult.Error($"Unknown tool: {name}"),
        };
    }

    // ---- 0.33.0: read tools for what went wrong, how fast, what's pending, what to change -------------------------

    /// <summary>The servers an id picks (all when null), or an error naming the ids there are.</summary>
    private (List<ServerProfile> Picked, McpToolResult? Error) McpPick(string? id, Func<ServerProfile, bool>? only = null)
    {
        var all = _host.Settings.Servers.Where(p => only?.Invoke(p) ?? true).ToList();
        if (id is null) return (all, null);
        var one = all.Where(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).ToList();
        return one.Count > 0 ? (one, null)
            : (one, McpToolResult.Error($"No such server: {id}. The ids are: {string.Join(", ", all.Select(p => p.Id))}."));
    }

    private static List<string> LogLines(string file, int bytes) =>
        FileTail.Read(file, bytes).Split('\n').Select(l => l.TrimEnd('\r')).ToList();

    private async Task<McpToolResult> McpRecentErrorsAsync(string? id)
    {
        var (picked, err) = McpPick(id);
        if (err is not null) return err;
        var procs = await Task.Run(Core.Gufo.GufoProcesses.List);
        var list = new JsonArray();
        foreach (var p in picked)
        {
            var file = _host.Settings.LogFileFor(p);
            var lines = await Task.Run(() => LogLines(file, 64 * 1024));
            bool running = ServerManager.FindProcess(p, procs) is not null;
            var o = new JsonObject { ["id"] = p.Id, ["name"] = p.Name, ["running"] = running, ["log"] = file };
            if (!running && lines.Any(l => l.Length > 0))
            {
                var why = p.IsOtherEngine ? StopReasons.ExplainEngine(lines, Core.Servers.Engines.Find(p.Engine)?.Name ?? "The engine") : StopReasons.Explain(lines);
                o["stoppedBecause"] = why.Cause;
                if (why.Fix.Length > 0) o["whatToTry"] = why.Fix;
                if (why.Evidence.Length > 0) o["fromLogLine"] = why.Evidence;
            }
            o["recentErrorsAndWarnings"] = new JsonArray(StopReasons.RecentErrors(lines).Select(l => (JsonNode?)JsonValue.Create(l)).ToArray());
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
            return new McpToolResult(model is null ? "No benchmarks yet: run a speed measurement or a quality check on the Server page's Benchmarks tab."
                                                    : $"No benchmarks of a model matching \"{model}\".");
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

    private async Task<McpToolResult> McpAdviceAsync(string? id)
    {
        var (picked, err) = McpPick(id, p => p.Kind == ServerKind.Llm);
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

    private void FreshMemory()
    {
        if (_memory is null || DateTime.Now - _memoryAt > TimeSpan.FromSeconds(15))
            ApplyMemory(GpuMemory.AdapterUsed(), GpuMemory.ByProcess());
    }

    private McpToolResult McpMemory()
    {
        FreshMemory();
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

    private McpToolResult McpProfiles()
    {
        var now = ServersNow(details: false);
        var profiles = _host.Settings.Profiles;
        var active = profiles.FirstOrDefault(p => p.Servers.Count > 0 && ProfileSwitch.Matches(p, now));
        var list = new JsonArray();
        foreach (var p in profiles)
        {
            var servers = new JsonArray();
            foreach (var id in p.Servers)
                if (now.FirstOrDefault(x => x.Id == id) is { } x) servers.Add(new JsonObject { ["id"] = x.Id, ["name"] = x.Name });
            list.Add(new JsonObject { ["id"] = p.Id, ["name"] = p.Name, ["servers"] = servers, ["active"] = p == active });
        }
        return Json(new JsonObject
        {
            ["activeProfile"] = active?.Name,
            ["profiles"] = list,
            ["controlToolsOn"] = _host.Settings.McpControl,
        });
    }

    /// <summary>Why a start would go past the GPU memory warning, or null when it wouldn't (or nothing is known).</summary>
    private string? McpMemoryRefusal(ServerProfile p, string what)
    {
        if (_host.Settings.GpuTotalBytes <= 0) return null;
        FreshMemory();
        if (_memory is not { } plan) return null;
        var estimate = MemoryPlan.Estimate(p.Model, _host.Settings.MeasuredGpuBytes, Models.FileBytes(p.Model));
        return plan.StartWarning(what, estimate)?.Replace("Start anyway?",
            "Gufo Manager doesn't do that through MCP; the user can start it in Gufo Manager if they want to.");
    }

    private void McpNotify(string what) => _host.RaiseNotify("Gufo Manager", $"An agent (through MCP) {what}.", page: Pages.Server);

    private static string NotFound(string id) =>
        $"No Gufo Manager server has the id \"{id}\". list_servers gives the ids; servers started outside Gufo Manager have none, " +
        "and Gufo Manager can't start or stop them.";

    private async Task<McpToolResult> McpStartAsync(string id)
    {
        var t = TextServer;
        if (id == t.Profile.Id)
        {
            var what = $"the text server ({t.ModelName})";
            if (t.State == ServerState.External)
                return McpToolResult.Error($"A server started outside Gufo Manager is on the text server's port {t.Profile.Port}; Gufo Manager leaves it alone.");
            if (t.IsManagedRunning) return new McpToolResult($"The text server ({t.ModelName}) is already {(t.State == ServerState.Starting ? "starting" : "running")}.");
            if (t.Busy) return McpToolResult.Error("The text server is in the middle of starting or stopping. Try again shortly.");
            if (t.ValidationText.Length > 0) return McpToolResult.Error($"The text server's settings need fixing in Gufo Manager first: {t.ValidationText}");
            if (t.FailedLastCheck) return McpToolResult.Error($"{t.ModelName}'s files failed their last check, so Gufo Manager won't start it through MCP. The user can repair it on the Models page.");
            if (McpMemoryRefusal(t.Profile, what) is { } refusal) return McpToolResult.Error(refusal);
            await t.StartForSwitchAsync();
            McpNotify($"started {what}");
            return new McpToolResult($"Starting {what} on port {t.Profile.Port}. It's ready when list_servers shows it running.");
        }
        if (OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == id) is not { Profile: { } p } row) return McpToolResult.Error(NotFound(id));
        var name = $"the {p.Kind.DisplayName()} server ({p.Model}, port {row.Port})";
        if (row.IsRunning) return new McpToolResult($"{Cap(name)} is already running.");
        if (McpMemoryRefusal(p, name) is { } r2) return McpToolResult.Error(r2);
        if (await Task.Run(() => OtherServers.StartForSwitch(row)) is { } err) return McpToolResult.Error($"{Cap(name)} didn't start: {err}");
        McpNotify($"started {name}");
        await PollAsync();
        return new McpToolResult($"Starting {name}. It's ready when list_servers shows it running.");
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

    private async Task<McpToolResult> McpSwitchAsync(string which)
    {
        var profiles = _host.Settings.Profiles;
        var profile = profiles.FirstOrDefault(p => p.Id == which) ?? profiles.FirstOrDefault(p => p.Name.Equals(which, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
            return McpToolResult.Error(profiles.Count == 0 ? "The user has no task profiles." :
                $"No task profile called \"{which}\". The profiles: {string.Join(", ", profiles.Select(p => p.Name))}.");
        FreshMemory();
        var plan = ProfileSwitch.Plan(profile, ServersNow());
        if (plan.NothingToDo) return new McpToolResult($"What runs now is already \"{profile.Name}\".");
        if (plan.CutsSomethingOff)
            return McpToolResult.Error($"Switching to \"{profile.Name}\" would stop busy servers ({string.Join("; ", plan.Stop.Where(x => x.Busy is not null).Select(x => $"{x.Name}: {x.Busy}"))}), so Gufo Manager didn't switch.");
        if (_memory is { Total: > 0 } m && ProfileSwitch.UsedAfter(plan, Math.Max(m.Used, m.ServersBytes)) * 100.0 / m.Total >= m.WarnPercent)
            return McpToolResult.Error($"Switching to \"{profile.Name}\" would take GPU memory past the user's {m.WarnPercent}% warning, so Gufo Manager didn't switch. The user can switch in Gufo Manager if they want to.");
        var errors = await RunSwitchAsync(profile, plan);
        McpNotify($"switched to the \"{profile.Name}\" profile");
        await PollAsync();
        var parts = new List<string>();
        if (plan.Stop.Count > 0) parts.Add("stopped " + string.Join(", ", plan.Stop.Select(x => x.Name)));
        if (plan.Start.Count > 0) parts.Add("started " + string.Join(", ", plan.Start.Select(x => x.Name)));
        var text = $"Switched to \"{profile.Name}\": {string.Join("; ", parts)}.";
        return errors.Count == 0 ? new McpToolResult(text + " Servers that are starting are ready when list_servers shows them running.")
                                 : McpToolResult.Error(text + " These didn't start: " + string.Join("; ", errors));
    }

    // ---- Connect apps: MCP settings for each harness
    private McpConnection McpConnectionNow => new(McpUseHttp, McpUrl, AppHost.ExePath, _host.Settings.McpTokenInUse);

    /// <summary>False (with a note) when the settings would point at an endpoint that's turned off.</summary>
    private bool McpHttpUsable()
    {
        if (!McpUseHttp || _host.Settings.McpEnabled) return true;
        TextServer.CopiedText = "The MCP endpoint is turned off in Settings: turn it on, or choose \"Start Gufo Manager as a program\".";
        return false;
    }

    private void CopyMcp(string app, string text)
    {
        if (!McpHttpUsable()) return;
        Shell.Copy(text);
        TextServer.CopiedText = $"Copied MCP settings for {app}, connecting " + (McpUseHttp ? $"at {McpUrl}." : "by starting Gufo Manager as a program.");
    }

    [RelayCommand] private void CopyMcpClaudeCode() => CopyMcp("Claude Code (a command to run in a terminal)", McpClientConfig.ClaudeCode(McpConnectionNow));
    [RelayCommand] private void CopyMcpVsCode() => CopyMcp("VS Code (Copilot)", McpClientConfig.Copilot(McpConnectionNow));
    [RelayCommand] private void CopyMcpHermes() => CopyMcp("Hermes", McpClientConfig.Hermes(McpConnectionNow));
    [RelayCommand] private void CopyMcpLmStudio() => CopyMcp("LM Studio (mcp.json)", McpClientConfig.LmStudio(McpConnectionNow));
    [RelayCommand] private void CopyMcpContinue() => CopyMcp("Continue", McpClientConfig.Continue(McpConnectionNow));

    [RelayCommand]
    private void WriteMcpVsCode()
    {
        if (!McpHttpUsable()) return;
        var path = McpClientConfig.CopilotConfigPath;
        try
        {
            var existing = File.Exists(path) ? File.ReadAllText(path) : null;
            string merged;
            try { merged = McpClientConfig.MergeCopilot(existing, McpConnectionNow); }
            catch (InvalidDataException e) { Shell.Error($"Gufo Manager left {path} alone: {e.Message}.\n\nUse \"Copy for Copilot\" and add the entry by hand."); return; }
            if (!Shell.Confirm($"Add Gufo Manager's MCP server to GitHub Copilot's settings (VS Code, the Copilot app and Copilot CLI)?\n\n{path}\n\n" +
                    (existing is null ? "The file doesn't exist yet, so Gufo Manager creates it." : "Other servers and settings in it are kept, and a copy of the file is saved beside it first.") +
                    "\n\nCopilot picks it up when its MCP servers restart.", "Add to Copilot")) return;
            var backup = McpClientConfig.Backup(path, DateTime.Now);
            McpClientConfig.Write(path, merged);
            TextServer.CopiedText = $"Added to {path}" + (backup is null ? "." : $" (the old file is kept as {Path.GetFileName(backup)}).");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error($"Couldn't change {path}: {ErrorHints.Explain(e)}"); }
    }

    [RelayCommand]
    private void WriteMcpHermes()
    {
        if (!McpHttpUsable()) return;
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
            var (change, updated) = McpClientConfig.AddToHermes(existing, McpConnectionNow);
            if (change == McpClientConfig.HermesChange.AlreadyThere)
            {
                Shell.Copy(McpClientConfig.Hermes(McpConnectionNow));
                Shell.Info($"Hermes already has a gufo-manager entry in {path}, so Gufo Manager left it as it is.\n\n" +
                           $"Gufo Manager's MCP server is at {McpConnectionNow.Url} now; the setting is on the clipboard if you need to compare.");
                return;
            }
            if (change == McpClientConfig.HermesChange.CantMerge || updated is null)
            {
                Shell.Copy(McpClientConfig.Hermes(McpConnectionNow));
                Shell.Info($"{path} has an mcp_servers section Gufo Manager can't add to safely (written on one line, or indented with tabs), so it didn't change the file.\n\n" +
                           "Gufo Manager's entry is on the clipboard; add the gufo-manager part under mcp_servers by hand.");
                return;
            }
            bool hadSection = existing.Split('\n').Any(l => l.StartsWith("mcp_servers", StringComparison.Ordinal));
            if (!Shell.Confirm($"Add Gufo Manager's MCP server to Hermes's settings?\n\n{path}\n\n" +
                    (hadSection ? "A gufo-manager entry is added to its mcp_servers section" : "An mcp_servers section is added at the end") +
                    "; nothing else changes, and a copy of the file is saved beside it first. Hermes picks it up when it restarts.", "Add to Hermes")) return;
            var backup = McpClientConfig.Backup(path, DateTime.Now);
            McpClientConfig.Write(path, updated);
            TextServer.CopiedText = $"Added to {path}" + (backup is null ? "." : $" (the old file is kept as {Path.GetFileName(backup)}).");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error($"Couldn't change {path}: {ErrorHints.Explain(e)}"); }
    }
}
