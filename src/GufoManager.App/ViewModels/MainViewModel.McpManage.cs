using System.Text.Json.Nodes;
using GufoManager.App.Services;
using GufoManager.Core.Mcp;
using GufoManager.Core.Servers;

namespace GufoManager.App.ViewModels;

/// <summary>
/// Redesign: agents (MCP) and other devices (the REST API) creating, editing and deleting groups and setups. Behind
/// their own setting (Settings, and Connect > Other devices for other devices), with the same name rules as the app,
/// a setup's safe settings only (<see cref="SetupEdits"/>), never a running setup, and each change in Activity with Undo.
/// </summary>
public sealed partial class MainViewModel
{
    private static readonly HashSet<string> ManageTools = new() { "create_group", "edit_group", "delete_group", "add_setup", "edit_setup", "delete_setup", "set_default_setup" };

    private McpToolResult McpManage(string name, JsonObject args, bool remote)
    {
        if (!_host.Settings.McpManage) return McpToolResult.Error(McpServer.ManageOff);
        var how = remote ? " (from another device)" : " (by an agent, through MCP)";
        return name switch
        {
            "create_group" => McpCreateGroup(args, how),
            "edit_group" => McpEditGroup(args, how),
            "delete_group" => McpDeleteGroup(args, how),
            "add_setup" => McpAddSetup(args, how),
            "edit_setup" => McpEditSetup(args, how),
            "delete_setup" => McpDeleteSetup(args, how),
            "set_default_setup" => McpDefaultSetup(args, how),
            _ => McpToolResult.Error($"Unknown tool: {name}"),
        };
    }

    private ModelGroup? GroupNamed(string which) =>
        _host.Settings.Groups.FirstOrDefault(p => p.Id == which) ?? _host.Settings.Groups.FirstOrDefault(p => p.Name.Equals(which, StringComparison.OrdinalIgnoreCase));

    private ServerProfile? SetupNamed(string name) => SetupIdFor(name) is { } id ? _host.Settings.FindServer(id) : null;

    private bool IsRunning(ServerProfile p) => ServersNow(details: false).Any(x => x.Id == p.Id && x.Running);

    private static string? Unknown(JsonObject args, params string[] allowed) =>
        args.Select(kv => kv.Key).FirstOrDefault(k => !allowed.Contains(k)) is { } k ? $"\"{SafeText.Line(k)}\" isn't one of this tool's settings ({string.Join(", ", allowed)})." : null;

    /// <summary>Setup ids for names (setup or model names), or an error naming the first one not found.</summary>
    private (List<string>? Ids, string? Error) SetupIds(IEnumerable<string> names)
    {
        var ids = new List<string>();
        foreach (var n in names)
        {
            if (SetupNamed(n) is not { } p) return (null, NotFound(n));
            if (!ids.Contains(p.Id)) ids.Add(p.Id);
        }
        return (ids, null);
    }

    private McpToolResult McpCreateGroup(JsonObject args, string how)
    {
        if (Unknown(args, "name", "setups") is { } u) return McpToolResult.Error(u);
        var name = SetupEdits.Text(args, "name", out var e1);
        var names = SetupEdits.Names(args, "setups", out var e2) ?? new List<string>();
        if ((e1 ?? e2) is { } bad) return McpToolResult.Error(bad);
        if (SetupEdits.GroupNameProblem(_host.Settings, name) is { } problem) return McpToolResult.Error(problem);
        if (_host.Settings.Groups.Count >= SetupEdits.MaxGroups)
            return McpToolResult.Error($"There are already {SetupEdits.MaxGroups} groups, the most agents and other devices can make. Delete one first.");
        var (ids, err) = SetupIds(names);
        if (err is not null) return McpToolResult.Error(err);
        var p = AddGroup(name!, ids!, how);
        return new McpToolResult($"Created the group \"{p.Name}\": {Describe(p)}. Nothing was started; switch_group runs it.");
    }

    private McpToolResult McpEditGroup(JsonObject args, string how)
    {
        if (Unknown(args, "group", "name", "setups") is { } u) return McpToolResult.Error(u);
        var which = SetupEdits.Text(args, "group", out var e0);
        if (e0 is not null || string.IsNullOrEmpty(which)) return McpToolResult.Error(e0 ?? "Give the group's name or id (from list_groups).");
        if (GroupNamed(which) is not { } p) return McpToolResult.Error($"No group called \"{SafeText.Line(which)}\".");
        var name = SetupEdits.Text(args, "name", out var e1);
        var names = SetupEdits.Names(args, "setups", out var e2);
        if ((e1 ?? e2) is { } bad) return McpToolResult.Error(bad);
        if (name is not null && SetupEdits.GroupNameProblem(_host.Settings, name, p) is { } problem) return McpToolResult.Error(problem);
        var ids = p.Models.ToList();
        if (names is not null)
        {
            var (picked, err) = SetupIds(names);
            if (err is not null) return McpToolResult.Error(err);
            ids = picked!;
        }
        if (name is null && names is null) return McpToolResult.Error("Nothing to change: give a new name or setups.");
        EditGroupCore(p, name ?? p.Name, ids, how);
        return new McpToolResult($"Saved the group \"{p.Name}\": {Describe(p)}. What runs now didn't change.");
    }

    private McpToolResult McpDeleteGroup(JsonObject args, string how)
    {
        if (Unknown(args, "group") is { } u) return McpToolResult.Error(u);
        var which = SetupEdits.Text(args, "group", out var e0);
        if (e0 is not null || string.IsNullOrEmpty(which)) return McpToolResult.Error(e0 ?? "Give the group's name or id (from list_groups).");
        if (GroupNamed(which) is not { } p) return McpToolResult.Error($"No group called \"{SafeText.Line(which)}\".");
        DeleteGroupCore(p, how);
        return new McpToolResult($"Deleted the group \"{p.Name}\". Its setups and models stay; the user can undo it in Gufo Manager.");
    }

    private McpToolResult McpAddSetup(JsonObject args, string how)
    {
        if (Unknown(args, "from", "name") is { } u) return McpToolResult.Error(u);
        var from = SetupEdits.Text(args, "from", out var e0);
        var name = SetupEdits.Text(args, "name", out var e1);
        if ((e0 ?? e1) is { } bad) return McpToolResult.Error(bad);
        if (string.IsNullOrEmpty(from)) return McpToolResult.Error("Give the setup or model to copy (\"from\", from list_models).");
        if (SetupNamed(from) is not { } basis) return McpToolResult.Error(NotFound(from));
        if (ModelOf(basis) is not { } m) return McpToolResult.Error($"{basis.DisplayName}'s model isn't installed, so it can't have another setup.");
        if (_host.Settings.Servers.Count >= SetupEdits.MaxSetups)
            return McpToolResult.Error($"There are already {SetupEdits.MaxSetups} setups, the most agents and other devices can make. Delete one first.");
        var probe = basis.Clone(); probe.IsDefaultSetup = false;
        if (Setups.NicknameProblem(_host.Settings, name ?? "", probe, Setups.OtherModelNames(Runnable(), m)) is { } problem) return McpToolResult.Error(problem);
        var copy = Setups.AddCopy(_host.Settings, basis, m, "2", OtherServers.Ports, ServerManager.PortInUse, Runnable());
        copy.Nickname = name!; copy.NicknameChosen = true;
        var page = ExtraServer(copy);
        SetupsChanged();
        _host.RaiseNicknamesChanged();
        // Manage review L3: a copy keeps the source's engine and extra options; say so, as they're what an agent can't change.
        var kept = string.Join(" and ", new[] { copy.IsOtherEngine ? $"the engine {copy.Engine}" : "", copy.ExtraArgs.Trim().Length > 0 ? "its extra options" : "" }.Where(x => x.Length > 0));
        var keptNote = kept.Length > 0 ? $" It keeps {kept} from \"{basis.DisplayName}\"." : "";
        _host.Activity.Record($"New model settings {copy.Nickname} of {m.Display}{how}.{keptNote}");
        UndoBar.Instance.Offer($"Made the model settings \"{copy.Nickname}\".", () =>
        {
            if (page.IsRunning) { Shell.Info("Stop it first, then undo."); return false; }
            _host.Settings.Servers.Remove(copy);
            ModelGroups.Forget(_host.Settings.Groups, copy.Id);
            if (SelectedServer == page) SelectedServer = TextServer;
            _extraServers.Remove(copy);
            SetupsChanged();
            _host.Activity.Record($"Undid the new model settings {copy.Nickname}");
            return true;
        });
        return new McpToolResult($"Made the setup \"{copy.Nickname}\" of {m.Display}, a copy of \"{basis.DisplayName}\".{keptNote} It isn't running; start_model starts it.");
    }

    private static readonly string[] SetupOthers = { "setup", "name" };

    private McpToolResult McpEditSetup(JsonObject args, string how)
    {
        var which = SetupEdits.Text(args, "setup", out var e0);
        var name = SetupEdits.Text(args, "name", out var e1);
        if ((e0 ?? e1) is { } bad) return McpToolResult.Error(bad);
        if (string.IsNullOrEmpty(which)) return McpToolResult.Error("Give the setup's name (from list_models).");
        if (SetupNamed(which) is not { } p) return McpToolResult.Error(NotFound(which));
        if (IsRunning(p)) return McpToolResult.Error($"{p.DisplayName} is running. Stop it first (stop_model), then change it.");
        // Everything is checked on a copy first, so a bad value changes nothing.
        if (SetupEdits.ApplySafe(p.Clone(), args, SetupOthers) is { } problem) return McpToolResult.Error(problem);
        if (name is not null && Setups.NicknameProblem(_host.Settings, name, p, Setups.OtherModelNames(Runnable(), ModelOf(p))) is { } nameProblem)
            return McpToolResult.Error(nameProblem);
        if (name is null && !args.Any(kv => SetupEdits.SafeKeys.Contains(kv.Key))) return McpToolResult.Error("Nothing to change. " + SetupEdits.NotChangeable);
        var before = SetupEdits.Snapshot(p);
        var oldName = p.DisplayName;
        // Only what this call changed: reloaded on an open page, and put back by Undo (manage review L4).
        var keys = args.Select(kv => kv.Key).Where(k => SetupEdits.SafeKeys.Contains(k) && args[k] is not null).ToList();
        if (name is not null) keys.Add("name");
        SetupEdits.ApplySafe(p, args, SetupOthers);
        if (name is not null) { p.Nickname = name; p.NicknameChosen = true; }
        var page = p == TextServer.Profile ? TextServer : _extraServers.GetValueOrDefault(p);
        page?.ReloadFields(keys);
        SetupsChanged();
        if (name is not null) _host.RaiseNicknamesChanged();
        var changed = string.Join(", ", args.Where(kv => kv.Key != "setup").Select(kv => $"{kv.Key} {kv.Value?.ToJsonString()}"));
        _host.Activity.Record($"Changed the model settings {oldName}{how}: {changed}");
        UndoBar.Instance.Offer($"Changed \"{p.DisplayName}\".", () =>
        {
            if (IsRunning(p)) { Shell.Info("Stop it first, then undo."); return false; }
            SetupEdits.Restore(p, before, keys);
            page?.ReloadFields(keys);
            SetupsChanged();
            _host.RaiseNicknamesChanged();
            _host.Activity.Record($"Undid the change to the model settings {p.DisplayName}");
            return true;
        });
        return new McpToolResult($"Changed \"{p.DisplayName}\": {changed}. It applies from its next start.");
    }

    private McpToolResult McpDeleteSetup(JsonObject args, string how)
    {
        if (Unknown(args, "setup") is { } u) return McpToolResult.Error(u);
        var which = SetupEdits.Text(args, "setup", out var e0);
        if (e0 is not null || string.IsNullOrEmpty(which)) return McpToolResult.Error(e0 ?? "Give the setup's name (from list_models).");
        if (SetupNamed(which) is not { } p) return McpToolResult.Error(NotFound(which));
        if (IsRunning(p)) return McpToolResult.Error($"{p.DisplayName} is running. Stop it first (stop_model), then delete it.");
        if (p == TextServer.Profile || !NotOnlySetup(p))
            return McpToolResult.Error($"{p.DisplayName} stays: every installed model keeps one setup, and the text server's place isn't deleted. Change it instead (edit_setup).");
        var shown = p.DisplayName;
        DeleteSetupCore(p, how, navigate: false);
        return new McpToolResult($"Deleted the setup \"{shown}\". Groups that used it lost it; the user can undo it in Gufo Manager.");
    }

    private McpToolResult McpDefaultSetup(JsonObject args, string how)
    {
        if (Unknown(args, "setup") is { } u) return McpToolResult.Error(u);
        var which = SetupEdits.Text(args, "setup", out var e0);
        if (e0 is not null || string.IsNullOrEmpty(which)) return McpToolResult.Error(e0 ?? "Give the setup's name (from list_models).");
        if (SetupNamed(which) is not { } p) return McpToolResult.Error(NotFound(which));
        var model = ModelOf(p)?.Display ?? p.Model;
        if (p.IsDefaultSetup) return new McpToolResult($"\"{p.DisplayName}\" is already the default setup for {model}.");
        MakeDefaultCore(p, model, how);
        return new McpToolResult($"Apps asking for {model} now get \"{p.DisplayName}\".");
    }
}
