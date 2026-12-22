using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using GufoManager.Core.Gateway;
using GufoManager.Core.Mcp;

namespace GufoManager.Core.Servers;

/// <summary>An agent the user approved for tasks: its program, as it was found then.</summary>
public sealed class TaskAgent
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
}

/// <summary>
/// What tasks may use, set on this PC only. Kept with the connections (not in settings.json), so no settings file,
/// backup or import can turn it on.
/// </summary>
public sealed class TaskSettings
{
    /// <summary>Devices whose connection allows it may start tasks. Off by default.</summary>
    public bool FromDevices { get; set; }
    /// <summary>Also from the plain local network; otherwise only over a VPN.</summary>
    public bool OwnNetwork { get; set; }
    public List<TaskAgent> Agents { get; set; } = new();
    public List<string> Folders { get; set; } = new();

    public TaskSettings Copy() => new()
    {
        FromDevices = FromDevices, OwnNetwork = OwnNetwork, Folders = Folders.ToList(),
        Agents = Agents.Select(a => new TaskAgent { Name = a.Name, Path = a.Path }).ToList(),
    };
}

/// <summary>The rules for tasks: which agents, which folders, and who may start one.</summary>
public static class TaskRules
{
    public const int MaxGoal = 8000, AtOnce = 3;
    public static readonly TimeSpan Limit = TimeSpan.FromHours(1);
    public static readonly IReadOnlySet<string> Tools = new HashSet<string>(StringComparer.Ordinal) { "task_choices", "list_tasks", "start_task", "stop_task" };

    /// <summary>The address range VPNs such as NetBird and Tailscale give their devices.</summary>
    private static readonly IpRange Vpn = new(IPAddress.Parse("100.64.0.0"), 10);

    /// <summary>
    /// The agents Gufo Manager can run by itself: each takes the goal on its standard input, so nothing a device sends is
    /// ever on a command line. Each keeps its own permissions.
    /// </summary>
    private static readonly (string Name, string File, string[] Args)[] Known =
    {
        ("Claude Code", "claude.exe", new[] { "-p", "Do the task given on standard input." }),
        ("Codex", "codex.exe", new[] { "exec", "--skip-git-repo-check", "-" }),
    };

    public static IReadOnlyList<string>? ArgsFor(string agent) => Known.FirstOrDefault(k => k.Name == agent).Args;

    /// <summary>The agents on this PC: on the PATH, or where their installers put them.</summary>
    public static IReadOnlyList<TaskAgent> Find(string? path, string home, Func<string, bool> exists)
    {
        var folders = (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => d.Trim('"')).Where(Path.IsPathFullyQualified).Append(Path.Combine(home, ".local", "bin")).ToList();
        return Known.Select(k => new TaskAgent { Name = k.Name, Path = folders.Select(d => Path.Combine(d, k.File)).FirstOrDefault(exists) ?? "" }).Where(a => a.Path.Length > 0).ToList();
    }

    /// <summary>Why a folder can't be one agents work in; null when it can.</summary>
    public static string? FolderProblem(string folder, string home, string windows)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (string.Equals(Path.GetPathRoot(full), full, StringComparison.OrdinalIgnoreCase)) return "A whole drive is too much. Choose a folder in it.";
        if (string.Equals(full, Path.TrimEndingDirectorySeparator(home), StringComparison.OrdinalIgnoreCase)) return "Your whole user folder is too much. Choose a folder in it.";
        return Models.OwnModels.Inside(full, windows) ? "Windows' own folder can't be one." : null;
    }

    /// <summary>What a device calls a folder: its name, and its place in the list when two share it. Never the path.</summary>
    public static IReadOnlyList<(string Name, string Path)> FolderNames(IReadOnlyList<string> folders)
    {
        var names = folders.Select(f => Path.GetFileName(Path.TrimEndingDirectorySeparator(f))).ToList();
        return folders.Select((f, i) => (names.Count(n => n.Equals(names[i], StringComparison.OrdinalIgnoreCase)) > 1 ? $"{names[i]} ({i + 1})" : names[i], f)).ToList();
    }

    /// <summary>Why this connection can't use tasks now; null when it can.</summary>
    /// <param name="from">Where the request came from; null for this PC.</param>
    public static string? Refusal(TaskSettings s, Connection c, string? from)
    {
        if (!s.FromDevices) return "Turned off: devices can't start tasks until the user turns it on in Gufo Manager (Work, Task settings).";
        if (!c.Tasks || c.Kind != ConnectionKind.Device || !c.Approved || c.Paused) return "This connection may not start tasks.";
        if (!IPAddress.TryParse(from, out var a)) return "Only from another device.";
        return s.OwnNetwork || Vpn.Contains(a) ? null
            : "Tasks can be started over a VPN only (NetBird, Tailscale). The user can allow this network in Gufo Manager (Work, Task settings).";
    }
}

/// <summary>A task going on, or done since Gufo Manager started. What was asked and answered is only here, in memory.</summary>
public sealed class AgentTask(string id, string name, string agent, string folder, string goal, string? connectionId, string by)
{
    private const int KeepAnswer = 16_000;
    private readonly StringBuilder _answer = new();
    internal CancellationTokenSource End { get; } = new();

    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Agent { get; } = agent;
    public string Folder { get; } = folder;
    public string Goal { get; } = goal;
    /// <summary>The connection that started it; null for the user.</summary>
    public string? ConnectionId { get; } = connectionId;
    public string By { get; } = by;
    public DateTime Started { get; } = DateTime.Now;
    public WorkState State { get; internal set; }
    /// <summary>Why it failed or was stopped.</summary>
    public string Problem { get; internal set; } = "";
    public bool Going => State == WorkState.Working;

    /// <summary>What the agent wrote: the end of it, when it's long.</summary>
    public string Answer { get { lock (_answer) return _answer.ToString().Trim(); } }
    internal void Wrote(string text)
    {
        lock (_answer)
        {
            _answer.Append(text);
            if (_answer.Length > KeepAnswer) _answer.Remove(0, _answer.Length - KeepAnswer);
        }
    }

    public JsonObject ToJson() => new()
    {
        ["id"] = Id, ["name"] = Name, ["agent"] = Agent, ["folder"] = Folder, ["state"] = State.ToString().ToLowerInvariant(),
        ["startedAt"] = Started.ToString("s"), ["problem"] = Problem.Length > 0 ? Problem : null, ["answer"] = Going ? null : Answer,
    };
}

/// <summary>Runs tasks: an approved agent, in an approved folder, with the goal on its standard input. One time limit, and Stop.</summary>
public sealed class TaskRunner
{
    private const int KeepDone = 20;
    private readonly object _lock = new();
    private readonly List<AgentTask> _all = new();

    /// <summary>A task started or ended (on any thread).</summary>
    public event Action<AgentTask>? Changed;
    public TimeSpan Limit { get; init; } = TaskRules.Limit;

    public IReadOnlyList<AgentTask> All { get { lock (_lock) return _all.ToList(); } }
    public IReadOnlyList<AgentTask> Going => All.Where(t => t.Going).ToList();

    /// <summary>Starts a task, or says why not. One at a time for devices, and a few in all.</summary>
    /// <param name="prepare">Run first, such as starting its models; returns why it can't go on, or null.</param>
    public string? Start(AgentTask t, string program, IReadOnlyList<string> args, string folder, Func<CancellationToken, Task<string?>>? prepare = null)
    {
        lock (_lock)
        {
            if (t.ConnectionId is not null && _all.Any(x => x.Going && x.ConnectionId is not null)) return "A task from a device is going on already. Stop it, or wait until it's done.";
            if (_all.Count(x => x.Going) >= TaskRules.AtOnce) return $"{TaskRules.AtOnce} tasks are going on already. Stop one, or wait.";
            _all.Insert(0, t);
            foreach (var old in _all.Where(x => !x.Going).Skip(KeepDone).ToList()) _all.Remove(old);
        }
        Changed?.Invoke(t);
        _ = Task.Run(() => RunAsync(t, program, args, folder, prepare));
        return null;
    }

    public static void Stop(AgentTask t, string why)
    {
        if (!t.Going) return;
        if (t.Problem.Length == 0) t.Problem = why;
        t.End.Cancel();
    }

    public void StopAll(string why) { foreach (var t in Going) Stop(t, why); }

    private async Task RunAsync(AgentTask t, string program, IReadOnlyList<string> args, string folder, Func<CancellationToken, Task<string?>>? prepare)
    {
        var state = WorkState.Failed;
        var problem = "";
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(t.End.Token);
        limit.CancelAfter(Limit);
        Process? p = null;
        try
        {
            if (prepare is not null && await prepare(limit.Token) is { } no) { problem = no; return; }
            limit.Token.ThrowIfCancellationRequested();
            var utf8 = new UTF8Encoding(false);
            var info = new ProcessStartInfo(program)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8,
            };
            foreach (var a in args) info.ArgumentList.Add(a);
            p = Process.Start(info) ?? throw new InvalidOperationException("it didn't start");
            var errors = new StringBuilder();
            var reading = Task.WhenAll(ReadAsync(p.StandardOutput, s => t.Wrote(s)), ReadAsync(p.StandardError, s => { if (errors.Length < 2000) errors.Append(s); }));
            try { await p.StandardInput.WriteAsync(t.Goal.AsMemory(), limit.Token); p.StandardInput.Close(); }
            catch (IOException) { }   // it ended without reading its goal: its exit code says why
            await p.WaitForExitAsync(limit.Token);
            // A program it left running may hold the output open.
            try { await reading.WaitAsync(TimeSpan.FromSeconds(5), limit.Token); } catch (TimeoutException) { }
            if (p.ExitCode == 0) state = WorkState.Done;
            else problem = $"{t.Agent} ended with an error ({p.ExitCode})" + (errors.Length > 0 ? ": " + SafeText.Line(errors.ToString().Trim(), 300) : ".");
        }
        catch (OperationCanceledException)
        {
            state = t.End.IsCancellationRequested ? WorkState.Stopped : WorkState.Failed;
            if (state == WorkState.Failed) problem = $"Stopped after {Limit.TotalMinutes:0} minutes, the most a task may take.";
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException) { problem = $"{t.Agent} didn't run: {e.Message}"; }
        finally
        {
            if (p is not null)
            {
                try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException) { }
                p.Dispose();
            }
            if (t.Problem.Length == 0) t.Problem = problem;
            t.State = state;
            Changed?.Invoke(t);
        }
    }

    private static async Task ReadAsync(StreamReader from, Action<string> wrote)
    {
        var buffer = new char[4096];
        try { for (int n; (n = await from.ReadAsync(buffer)) > 0;) wrote(new string(buffer, 0, n)); }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
    }
}
