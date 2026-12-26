using System.Text.Json.Nodes;
using GufoManager.Core.Gateway;
using GufoManager.Core.Mcp;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>What a connection may see and start: its groups, and their models' ids.</summary>
public sealed record ConnectionScope(List<ModelGroup> Groups, HashSet<string> Models, bool MayStart);

/// <summary>
/// The agent tools for a connection: the same tools, kept to its groups. Its own permission decides about starting and
/// stopping (not what programs without a connection may do), and it never stops what the user started or another group uses.
/// </summary>
public sealed partial class MainViewModel
{
    private ConnectionScope ScopeOf(Connection c)
    {
        var groups = c.AllModels ? _host.Settings.Groups.ToList() : _host.Settings.Groups.Where(g => c.Groups.Contains(g.Id)).ToList();
        var models = c.AllModels ? _host.Settings.Servers.Select(p => p.Id) : groups.SelectMany(g => g.Models);
        return new(groups, models.ToHashSet(StringComparer.Ordinal), c.MayStart);
    }

    /// <summary>The same as it is now: null once it's removed, paused or has a new key.</summary>
    private ConnectionScope? ScopeNow(Connection c) =>
        _host.Connections.Data.Connections.FirstOrDefault(x => x.Id == c.Id) is { Approved: true, Paused: false } now && now.KeyHash == c.KeyHash ? ScopeOf(now) : null;

    private static McpToolResult NotYours(string name) => McpToolResult.Error($"No model or group here is called \"{SafeText.Line(name)}\". list_models and list_groups give the names.");

    private async Task<McpToolResult> McpForConnectionAsync(string name, JsonObject args, Connection c, string? from)
    {
        // Read again now: it may have been removed or changed while this call waited for its turn.
        if (_host.Connections.Data.Connections.FirstOrDefault(x => x.Id == c.Id) is not { Approved: true, Paused: false } now || now.KeyHash != c.KeyHash)
            return McpToolResult.Error("This connection no longer has access.");
        if (name == McpServer.ReportTool) return ReportWork(args, now);
        if (TaskRules.Tools.Contains(name)) return TaskTool(name, args, now, from);
        var scope = ScopeOf(now);
        if (name is "create_group" or "edit_group" or "delete_group")
        {
            if (!now.MayEdit) return McpToolResult.Error("This connection may not change groups.");
            return Trimmed(GroupTool(name, args, now), now);
        }
        if (name is not ("start_model" or "stop_model" or "switch_group"))
            return McpServer.Tools.First(t => t.Name == name).Control ? McpToolResult.Error("Not for this connection.")
                : await McpCallAsync(name, args, now.MayStart ? ToolAccess.Start : ToolAccess.Read, remote: true, now.AllModels ? null : scope);
        if (!now.MayStart) return McpToolResult.Error("This connection may only use models that run.");
        if (_switching) return McpToolResult.Error("A group switch is running in Gufo Manager. Try again once it's done.");
        var which = McpServer.Arg(args, name == "switch_group" ? "group" : "name");
        if (which is null) return McpToolResult.Error("Give a name (from list_models or list_groups).");

        McpToolResult result;
        if (name == "switch_group")
        {
            var group = scope.Groups.FirstOrDefault(g => g.Id == which) ?? scope.Groups.FirstOrDefault(g => g.Name.Equals(which, StringComparison.OrdinalIgnoreCase));
            if (group is null) return NotYours(which);
            if (!now.AllModels && ModelGroups.Switch(group, ServersNow()).Stop.Any(s => !scope.Models.Contains(s.Id)))
                return McpToolResult.Error($"Switching to \"{group.Name}\" would stop models this connection can't use, so Gufo Manager didn't switch. Start one of its models instead, or ask the user to switch.");
            result = await McpSwitchAsync(group.Id, scope.Models, () => ScopeNow(c) is { MayStart: true } s && s.Groups.Contains(group));
        }
        else
        {
            var id = name == "stop_model" ? StopIdFor(which, scope.Models) : SetupIdFor(which);
            if (id is null || !scope.Models.Contains(id)) return NotYours(which);
            if (name == "start_model") result = await McpStartAsync(id, () => ScopeNow(c) is { MayStart: true } s && s.Models.Contains(id));
            else
            {
                if (IsUp(id) && !_host.Settings.MayStopHandStarted && !_autoStarted.Contains(id))
                    return McpToolResult.Error("The user started this model, so Gufo Manager didn't stop it.");
                if (GroupsInUse(ServersNow(details: false)).Any(g => !scope.Groups.Contains(g) && g.Models.Contains(id)))
                    return McpToolResult.Error("Something else uses this model, so Gufo Manager didn't stop it.");
                result = await McpStopAsync(id);
            }
        }
        // An answer that would name a model or group it can't use says less; Activity has the whole of it.
        return Trimmed(result, now);
    }

    private McpToolResult Trimmed(McpToolResult result, Connection c) => c.AllModels || !NamesOthers(result.Text, ScopeOf(c)) ? result
        : result with { Text = result.IsError ? "Gufo Manager didn't do that. On the PC, Monitor > Activity says why." : "Done. list_models and list_groups show what there is." };

    private McpToolResult ReportWork(JsonObject args, Connection c)
    {
        if (McpServer.Arg(args, "task")?.Trim() is not { Length: > 0 } task) return McpToolResult.Error("Give the task a short name.");
        WorkState? state = McpServer.Arg(args, "status") switch { null or "" or "working" => WorkState.Working, "done" => WorkState.Done, "failed" => WorkState.Failed, _ => null };
        if (state is not { } s) return McpToolResult.Error("status is working, done or failed.");
        _host.Work.Report(c.Id, c.Name, task, McpServer.Arg(args, "step"), s, DateTime.Now);
        return new McpToolResult("Noted.");
    }

    private bool NamesOthers(string text, ConnectionScope scope) =>
        _host.Settings.Servers.Where(p => !scope.Models.Contains(p.Id)).SelectMany(p => new[] { p.Name, p.Nickname, p.Model })
            .Concat(_host.Settings.Groups.Where(g => !scope.Groups.Contains(g)).Select(g => g.Name))
            .Any(n => n is { Length: > 0 } && text.Contains(n, StringComparison.OrdinalIgnoreCase));
}
