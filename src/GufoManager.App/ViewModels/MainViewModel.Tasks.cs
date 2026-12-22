using System.IO;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gateway;
using GufoManager.Core.Mcp;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// Tasks: an agent the user approved works on a goal in a folder they approved. Started here, or by a device whose
/// connection allows it while that's on. Every start and end is in Activity, and Work has Stop.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>How long a task waits for each of its group's models to start.</summary>
    private static readonly TimeSpan TaskModelWait = TimeSpan.FromMinutes(5);

    private TaskSettings TaskSettings => _host.Connections.Data.Tasks;

    /// <summary>Folders tasks never work in, with where this copy of Gufo Manager and its settings are.</summary>
    private IReadOnlyList<string> ClosedToTasks() => TaskRules.Closed(McpClientConfig.Home,
        Core.Settings.OwnData.Folders(_host.Store, _host.Settings).Select(f => f.Path)
            .Append(Path.GetDirectoryName(_host.Connections.Path) ?? "").Append(AppContext.BaseDirectory).Append(_host.Settings.GufoDir));

    private void WireTasks()
    {
        _host.Tasks.Changed += t => _gatewayUi.BeginInvoke(() =>
        {
            _host.Work.Note(t, DateTime.Now);
            Work.Refresh(Showing(Pages.Work), DateTime.Now);
            _host.Activity.Record(t.State switch
            {
                WorkState.Working => $"Task started by {t.By}: {t.Name} ({t.Agent} in {t.Folder}{(t.ChangesIn is null ? "" : ", may change files")})",
                WorkState.Done => $"Task done: {t.Name}",
                WorkState.Stopped => $"Task stopped: {t.Name}" + (t.Problem.Length > 0 ? $" ({t.Problem})" : ""),
                _ => $"Task failed: {t.Name}" + (t.Problem.Length > 0 ? $" ({SafeText.Line(t.Problem, 200)})" : ""),
            }, t.State == WorkState.Failed);
            if (t.State is WorkState.Done or WorkState.Failed) _host.NotifyIfAway(t.State == WorkState.Done ? "Task done" : "Task failed", t.Name);
        });
    }

    /// <summary>A device's task ends once its connection may no longer start one (from the two-second check).</summary>
    private void CheckTasks()
    {
        foreach (var t in _host.Tasks.Going.Where(t => t.ConnectionId is not null))
            if (!TaskRules.MayGoOn(TaskSettings, _host.Connections.Data.Connections.FirstOrDefault(c => c.Id == t.ConnectionId), t))
                TaskRunner.Stop(t, "its device may no longer run tasks");
    }

    /// <summary>Starts a task with an approved agent and folder (by the names devices see). Returns why not, or null.</summary>
    private string? BeginTask(string agent, string folder, string goal, string? name, ModelGroup? group, Connection? by, string? from, out AgentTask? task)
    {
        task = null;
        if (TaskSettings.Agents.FirstOrDefault(a => a.Name.Equals(agent, StringComparison.OrdinalIgnoreCase)) is not { } a || TaskRules.ArgsFor(a.Name, by is not null) is null)
            return $"No agent called \"{SafeText.Line(agent)}\" is approved for tasks.";
        if (!File.Exists(a.Path)) return $"{a.Name} isn't where it was any more. The user can approve it again in Task settings.";
        var place = TaskRules.FolderNames(TaskSettings.Folders).FirstOrDefault(f => f.Name.Equals(folder, StringComparison.OrdinalIgnoreCase));
        if (place.Path is null) return $"No folder called \"{SafeText.Line(folder)}\" is approved for tasks.";
        if (!Directory.Exists(place.Path)) return $"The folder {place.Name} isn't there any more.";
        if (TaskRules.FolderProblem(place.Path, McpClientConfig.Home, ClosedToTasks()) is not null)
            return $"The folder {place.Name} can't be used any more. The user can choose it again in Task settings.";
        bool changes = by is not null && TaskSettings.MayChange(place.Path);
        var args = TaskRules.ArgsFor(a.Name, by is not null, changes)!;
        if (goal.Trim().Length == 0) return "Say what to do.";
        if (goal.Length > TaskRules.MaxGoal) return $"The goal is too long: at most {TaskRules.MaxGoal:N0} characters.";
        var who = by?.Name ?? "you";
        var t = new AgentTask(Guid.NewGuid().ToString("N"), SafeText.Line(string.IsNullOrWhiteSpace(name) ? $"Task for {a.Name}" : name.Trim(), WorkBook.MaxName), a.Name, place.Name, goal, by?.Id, who, from, by?.KeyHash ?? "") { ChangesIn = changes ? place.Path : null };
        var ids = group?.Models.ToList();
        if (_host.Tasks.Start(t, a.Path, a.Sha256, args, place.Path, ids is null ? null
                : ct => _gatewayUi.InvokeAsync(() => StartForTaskAsync(ids, $"the task {t.Name}", by, ct)).Task.Unwrap()) is { } no) return no;
        task = t;
        return null;
    }

    private async Task<string?> StartForTaskAsync(IReadOnlyList<string> models, string app, Connection? by, CancellationToken ct)
    {
        foreach (var id in models)
            if (_host.Settings.FindServer(id) is { } p && await StartByRulesAsync(p, p.DisplayName, app, TaskModelWait, by, ct) is { } no) return no;
        // Loading takes a while; the agent would only get errors meanwhile.
        for (var until = DateTime.Now + TaskModelWait; models.Any(id => IsUp(id) && !IsReady(id)) && DateTime.Now < until;) await Task.Delay(1000, ct);
        return models.FirstOrDefault(id => !IsUp(id)) is { } gone && _host.Settings.FindServer(gone) is { } g ? $"{g.DisplayName} didn't start." : null;
    }

    private McpToolResult TaskTool(string name, JsonObject args, Connection c, string? from)
    {
        if (TaskRules.Refusal(TaskSettings, c, from) is { } no) return McpToolResult.Error(no);
        var scope = ScopeOf(c);
        var mine = _host.Tasks.All.Where(t => t.ConnectionId == c.Id).ToList();
        switch (name)
        {
            case "task_choices":
                static JsonArray Names(IEnumerable<string> names) => new(names.Select(n => (JsonNode)n!).ToArray());
                return Json(new JsonObject
                {
                    ["agents"] = Names(TaskSettings.Agents.Where(a => TaskRules.ArgsFor(a.Name, true) is not null && File.Exists(a.Path)).Select(a => a.Name)),
                    ["folders"] = Names(TaskRules.FolderNames(TaskSettings.Folders).Select(f => f.Name)),
                    ["foldersWhereFilesMayChange"] = Names(TaskRules.FolderNames(TaskSettings.Folders).Where(f => TaskSettings.MayChange(f.Path)).Select(f => f.Name)),
                    ["groups"] = Names(c.MayStart ? scope.Groups.Select(g => g.Name) : Array.Empty<string>()),
                });
            case "list_tasks":
                return Json(new JsonObject { ["tasks"] = new JsonArray(mine.Select(t => (JsonNode)t.ToJson()).ToArray()) });
            case "stop_task":
                if (mine.FirstOrDefault(t => t.Id == McpServer.Arg(args, "id")) is not { } stop) return McpToolResult.Error("You have no task with this id.");
                TaskRunner.Stop(stop, $"by {c.Name}");
                return new McpToolResult(stop.Going ? "Stopping it." : "It isn't running.");
            default:
                ModelGroup? group = null;
                if (McpServer.Arg(args, "group") is { } which)
                {
                    if (!c.MayStart) return McpToolResult.Error("This connection may only use models that run, so leave the group out.");
                    group = scope.Groups.FirstOrDefault(g => g.Id == which || g.Name.Equals(which, StringComparison.OrdinalIgnoreCase));
                    if (group is null) return NotYours(which);
                }
                if (BeginTask(McpServer.Arg(args, "agent") ?? "", McpServer.Arg(args, "folder") ?? "", McpServer.Arg(args, "goal") ?? "", McpServer.Arg(args, "name"), group, c, from, out var task) is { } why)
                    return McpToolResult.Error(why);
                return Json(new JsonObject { ["id"] = task!.Id, ["name"] = task.Name, ["message"] = "Started. list_tasks has its state, and its answer once it's done." });
        }
    }

    [RelayCommand]
    private async Task StartTaskAsync()
    {
        if (TaskSettings.Agents.Count == 0 || TaskSettings.Folders.Count == 0)
        {
            if (!Shell.Confirm("First choose which agents may run tasks, and in which folders. Open Task settings?", "Start a task")) return;
            await EditTaskSettingsAsync();
            if (TaskSettings.Agents.Count == 0 || TaskSettings.Folders.Count == 0) return;
        }
        var w = new StartTaskWindow(TaskSettings.Agents.Select(a => a.Name).ToList(), TaskRules.FolderNames(TaskSettings.Folders).Select(f => f.Name).ToList(), _host.Settings.Groups,
            (agent, folder, goal, name, group) => BeginTask(agent, folder, goal, name, group, null, null, out _)) { Owner = Shell.InFront };
        w.ShowDialog();
    }

    /// <summary>Which agents and folders tasks may use, and whether devices may start them.</summary>
    [RelayCommand]
    private async Task EditTaskSettingsAsync()
    {
        if (_host.Connections.Problem is { } problem) { Shell.Error(problem); return; }
        var found = TaskRules.Find(Environment.GetEnvironmentVariable("PATH"), McpClientConfig.Home, File.Exists);
        // What each program is now: approving it means this one.
        var paths = found.Concat(TaskSettings.Agents).Select(a => a.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var hashes = await Task.Run(() => paths.ToDictionary(p => p, p => TaskRules.HashOf(p) ?? "", StringComparer.OrdinalIgnoreCase));
        foreach (var a in found) a.Sha256 = hashes[a.Path];
        var w = new TaskSettingsWindow(TaskSettings.Copy(), found, hashes, ClosedToTasks()) { Owner = Shell.InFront };
        if (w.ShowDialog() != true) return;
        var before = Say(TaskSettings);
        _host.Connections.Data.Tasks = w.Result;
        try { _host.Connections.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error("Couldn't save this, so it lasts only until Gufo Manager closes: " + ErrorHints.Explain(e)); }
        if (Say(TaskSettings) != before) _host.Activity.Record("Task settings changed: " + Say(TaskSettings));
        CheckTasks();

        static string Say(TaskSettings s) => $"agents: {(s.Agents.Count == 0 ? "none" : string.Join(", ", s.Agents.Select(a => a.Name)))}; folders: {(s.Folders.Count == 0 ? "none" : string.Join(", ", s.Folders.Select(f => s.MayChange(f) ? f + " (devices' tasks may change files)" : f)))}; "
            + (!s.FromDevices ? "not from devices" : s.OwnNetwork ? "from devices you allow, also without a VPN" : "from devices you allow, over a VPN");
    }

    [RelayCommand]
    private void StopTask(WorkRow? row)
    {
        if (row is not null && _host.Tasks.Going.FirstOrDefault(t => t.Id == row.Of.Id) is { } t) TaskRunner.Stop(t, "by you");
    }

    /// <summary>One Stop for every task that goes on, wherever it was started.</summary>
    [RelayCommand]
    private void StopAllTasks() => _host.Tasks.StopAll("by you");

    // ---- groups, for a connection that may edit them

    /// <summary>How many groups each connection made since Gufo Manager opened, so one can't use up every place.</summary>
    private readonly Dictionary<string, int> _groupsMade = new();

    /// <summary>
    /// A connection makes, changes or deletes a group. It can put in only models it may use itself, and can't give another
    /// connection more than that one has.
    /// </summary>
    private McpToolResult GroupTool(string name, JsonObject args, Connection c)
    {
        var scope = ScopeOf(c);
        var ids = new List<string>();
        foreach (var model in SetupEdits.Names(args, "setups", out _) ?? new List<string>())
        {
            if (SetupIdFor(model) is not { } id || !scope.Models.Contains(id)) return NotYours(model);
            ids.Add(id);
        }
        var how = $" (by {c.Name})";
        if (name == "create_group")
        {
            if (_groupsMade.GetValueOrDefault(c.Id) >= SetupEdits.MaxGroupsEach)
                return McpToolResult.Error($"This connection made {SetupEdits.MaxGroupsEach} groups since Gufo Manager opened, the most it can. Change one of them, or ask the user.");
            var had = _host.Settings.Groups.Select(g => g.Id).ToHashSet();
            var made = McpCreateGroup(args, how);
            if (!made.IsError) _groupsMade[c.Id] = _groupsMade.GetValueOrDefault(c.Id) + 1;
            // It may use what it made: every model in it was its own already.
            if (!made.IsError && !c.AllModels && _host.Settings.Groups.FirstOrDefault(g => !had.Contains(g.Id)) is { } g) Gateway.AddGroupTo(c, g.Id);
            return made;
        }
        if (McpServer.Arg(args, "group") is not { } which) return McpToolResult.Error("Give the group's name or id (from list_groups).");
        if ((scope.Groups.FirstOrDefault(g => g.Id == which) ?? scope.Groups.FirstOrDefault(g => g.Name.Equals(which, StringComparison.OrdinalIgnoreCase))) is not { } group) return NotYours(which);
        args["group"] = group.Id;
        if ((name == "delete_group" || McpServer.Arg(args, "name") is not null) && _host.Connections.Data.Connections.Any(o => o.Id != c.Id && !o.AllModels && o.Groups.Contains(group.Id)))
            return McpToolResult.Error("Another connection uses this group, so only the user can rename or delete it.");
        if (name == "delete_group") return McpDeleteGroup(args, how);
        var added = ids.Except(group.Models).ToList();
        if (_host.Connections.Data.Connections.Any(o => o.Id != c.Id && !o.AllModels && o.Groups.Contains(group.Id) && !added.All(ScopeOf(o).Models.Contains)))
            return McpToolResult.Error("Another connection uses this group, and would get models it doesn't have now. Make a new group, or ask the user to add them.");
        return McpEditGroup(args, how);
    }
}
