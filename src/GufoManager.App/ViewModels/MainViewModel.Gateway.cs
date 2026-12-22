using System.Windows.Threading;
using GufoManager.Core.Gateway;
using GufoManager.Core.Mcp;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// 0.46.0: the Gateway's start on demand and idle stop. Only models of the groups in use are started (or any, when the
/// user allows that), by their group's rules (MainViewModel.Starts), and only servers the Gateway started are stopped again when unused. Every start and stop is in Activity.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Servers the Gateway started, and when it last passed them a request.</summary>
    private readonly Dictionary<string, DateTime> _gatewayStarted = new();
    /// <summary>Starts in progress, so requests for one model by the same connection (or by programs without one) share one start.</summary>
    private readonly Dictionary<(string Model, string Connection), SharedStart> _gatewayStarting = new();

    /// <summary>One start and the requests waiting for it; it ends when none does any more.</summary>
    private sealed class SharedStart(Func<CancellationToken, Task<string?>> run)
    {
        private readonly CancellationTokenSource _end = new();
        private Task<string?>? _task;
        private int _waiting;
        public bool Going => _task is { IsCompleted: false } && !_end.IsCancellationRequested;

        public async Task<string?> WaitAsync(CancellationToken ct)
        {
            _waiting++;
            try { return await (_task ??= run(_end.Token)).WaitAsync(ct); }
            finally { if (--_waiting == 0 && !_task!.IsCompleted) _end.Cancel(); }
        }
    }

    private bool StartingForApp(string id) => _gatewayStarting.Any(s => s.Key.Model == id && s.Value.Going);
    private readonly DispatcherTimer _gatewayIdleTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly Dispatcher _gatewayUi = Dispatcher.CurrentDispatcher;

    private void WireGateway()
    {
        // 0.62.0: MCP for other devices, read-only. The server is made here, on the UI thread its tools need.
        var mcp = _mcp ??= new McpServer(new LiveMcpTools(this, Dispatcher.CurrentDispatcher), AppVersion.Replace("Gufo Manager ", ""), McpInstructions);
        var ui = Dispatcher.CurrentDispatcher;
        // With control allowed (key asked for and set, MCP control on), the Gateway's key stands in for the MCP token.
        Gateway.McpForOthers = async (text, by, control, via, ct) =>
        {
            if (!_host.Settings.McpEnabled)
                return McpServer.Error(null, -32601, "Gufo Manager's MCP tools are turned off in its Settings.").ToJsonString(McpJson.Compact);
            // 0.62.0 review: each control call is written to Activity with its own result, from the dispatch path itself.
            // Redesign: creating, editing and deleting only while that's in effect (read live, like control).
            bool manage = control && by.Connection is { } its ? its.MayEdit : control && Gateway.AccessNow.ManageInEffect && _host.Settings.McpControl;
            var caller = McpCaller.OtherDevice(control, (tool, arg, r, outcome) => _ = ui.BeginInvoke(() =>
                _host.Activity.Record($"Gateway: {by.Label} used {via} {tool} {arg}".TrimEnd() + outcome switch
                {
                    McpOutcome.Done => "",
                    McpOutcome.Cancelled => " (cancelled by the device after it started; it may have completed)",
                    McpOutcome.Failed => $" (failed: {Short(r.Text)})",
                    _ => $" (refused: {Short(r.Text)})",
                }, outcome != McpOutcome.Done)), manage, by.Connection, by.From);
            return await mcp.HandleTextAsync(text, caller, ct);

            static string Short(string s) => SafeText.Line(s, 120);
        };
        Gateway.Served += r =>
        {
            Monitor.FromGateway(r, r.ConnectionName ?? (r.From is { } device ? "device " + device : Gateway.AppName(r.ClientPort)));
            if (r.ServerId is { } used) _lastRequest[used] = DateTime.Now;
            if (r.ServerId is { } id && _gatewayStarted.ContainsKey(id)) _gatewayStarted[id] = DateTime.Now;
        };
        Gateway.SetUpApp = SetUpAppAsync;
        WireTasks();
        _gatewayIdleTimer.Tick += async (_, _) => await GatewayIdleStopAsync();
        _gatewayIdleTimer.Start();
    }

    /// <summary>Called by the Gateway on a worker thread; null when the server answers, else why not.</summary>
    private Task<string?> GatewayStartAsync(GatewayServer server, GatewayCaller by, CancellationToken ct) =>
        _gatewayUi.InvokeAsync(() => StartShared(server, by, ct)).Task.Unwrap();

    private Task<string?> StartShared(GatewayServer server, GatewayCaller by, CancellationToken ct)
    {
        var key = (server.Id!, by.Connection?.Id ?? "");
        if (!_gatewayStarting.TryGetValue(key, out var start) || !start.Going)
            _gatewayStarting[key] = start = new SharedStart(end => GatewayStartOnUiAsync(server, by, end));
        return start.WaitAsync(ct);
    }

    private async Task<string?> GatewayStartOnUiAsync(GatewayServer server, GatewayCaller by, CancellationToken ct)
    {
        var app = by.Label ?? Gateway.AppName(by.Port);
        var id = server.Id!;
        var wait = TimeSpan.FromSeconds(Math.Max(10, _host.Settings.GatewayWaitSeconds));
        var waited = System.Diagnostics.Stopwatch.StartNew();   // not the wall clock: a clock change mustn't end the wait early
        var t = TextServer;
        bool isText = id == t.Profile.Id;
        var row = isText ? null : OtherServers.Rows.FirstOrDefault(r => r.Profile?.Id == id);
        var profile = isText ? t.Profile : row?.Profile;
        if (profile is null) return $"{server.Name} no longer exists in Gufo Manager.";
        // 0.61.0: Gufo would exit at once; say why now instead of waiting out the time.
        if (Models.Missing(profile.Model))
            return $"{server.Name} can't start: its model, {profile.Model}, isn't installed. Get it on the Models page, or set {server.Name} to a model you have.";
        if (isText)
        {
            if (t.State == ServerState.External) return $"A server started outside Gufo Manager is on {server.Name}'s port; Gufo Manager leaves it alone.";
            if (t.ValidationText.Length > 0) return $"{server.Name}'s settings need fixing in Gufo Manager first: {t.ValidationText}";
            if (t.FailedLastCheck) return $"{t.ModelName}'s files failed their last check, so the Gateway won't start it. Repair it on the Models page.";
        }

        // 0.65.4: during a Gufo update, wait for it too: the update may bring this server back itself.
        bool heldSaid = false;
        while (!profile.IsOtherEngine && _host.Servers.StartsHeld)
        {
            if (!heldSaid) { _host.Activity.Record($"Gateway: {app} asked for {server.Name}; waiting for the Gufo update to finish"); heldSaid = true; }
            if (waited.Elapsed >= wait) return $"{server.Name} can't start yet: {ServerManager.StartsHeldText}";
            await Task.Delay(1000, ct);
            if (!_host.Servers.StartsHeld) await PollAsync();
        }
        // Its turn in the queue, by its group's rules (they may ask on the Run page, or stop another of the group's models).
        if (!IsUp(id))
        {
            if (await StartByRulesAsync(profile, server.Name, app, wait, by.Connection, ct) is { } why) { _host.Activity.Record($"Gateway: {app} asked for {server.Name}; {why}"); return why; }
            _host.Activity.Record($"Gateway: started {server.Name} for {app}");
            _gatewayStarted[id] = DateTime.Now;
        }
        waited.Restart();   // loading gets the whole wait, however long the question or the queue took

        // Ready when it answers to its model name.
        while (waited.Elapsed < wait)
        {
            await PollAsync();
            // 0.61.0: another server is ready once it answers with its model list (not when its process starts: it's still loading).
            if (isText ? t.State == ServerState.Running && t.ServedModel.Length > 0 : row!.IsRunning && (row.ServedModel.Length > 0 || await OtherServers.ProbeServedAsync(row))) return null;
            if (isText && t.State == ServerState.Stopped) return $"{server.Name} stopped while starting. Its log on the Run page says why.";
            // 0.61.0: another server whose process ended (Gufo refused the model, the port was taken...): say so now, with Gufo's reason.
            if (!isText && !row!.IsRunning && waited.Elapsed > TimeSpan.FromSeconds(3))
            {
                var reason = LastLogError(profile);
                _host.Activity.Record($"Gateway: {server.Name} stopped while starting for {app}{(reason is null ? "" : ": " + reason)}", problem: true);
                return $"{server.Name} stopped while starting{(reason is null ? "" : ": " + reason)}. Its log on the Run page says more.";
            }
            await Task.Delay(1000, ct);
        }
        return $"{server.Name} wasn't ready after {wait.TotalSeconds:0} s. It may still be loading: try again shortly.";
    }

    /// <summary>The last "Error..." line of a server's log, or null.</summary>
    private string? LastLogError(ServerProfile p)
    {
        try
        {
            var path = _host.Settings.LogFileFor(p);
            if (!File.Exists(path)) return null;
            return FileTail.Read(path, 8 * 1024).Split('\n').Select(l => l.Trim())
                .LastOrDefault(l => l.StartsWith("Error", StringComparison.OrdinalIgnoreCase)) is { Length: > 0 } line
                ? (line.Length > 200 ? line[..200] + "…" : line) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Stops servers the Gateway started once they've been unused for the minutes the user set.</summary>
    private async Task GatewayIdleStopAsync()
    {
        if (_gatewayStarted.Count == 0 || _switching) return;
        int minutes = _host.Settings.GatewayIdleMinutes;
        var now = DateTime.Now;
        var servers = ServersNow();
        foreach (var (id, last) in _gatewayStarted.ToList())
        {
            var s = servers.FirstOrDefault(x => x.Id == id);
            if (s is null || !s.Running) { _gatewayStarted.Remove(id); continue; }
            if (minutes <= 0 || now - last < TimeSpan.FromMinutes(minutes) || s.Busy is not null) continue;
            if (StartingForApp(id)) continue;
            if (!Gateway.TryHold(id)) continue;   // it's answering
            McpToolResult result;
            try { result = await McpStopAsync(id, notify: false); }
            finally { Gateway.Unhold(id); }
            _gatewayStarted.Remove(id); _autoStarted.Remove(id);
            if (!result.IsError) _host.Activity.Record($"Gateway: stopped {s.Name}, unused for {minutes} min after the Gateway started it");
        }
    }
}
