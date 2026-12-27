using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using GufoManager.Core.Gateway;
using GufoManager.Core.Mcp;
using GufoManager.Core.Util;

namespace GufoManager.Core.Servers;

/// <summary>An agent the user approved for tasks: its program, as it was found then.</summary>
public sealed class TaskAgent
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    /// <summary>The program's SHA-256 when the user approved it: a changed one isn't run until they approve it again.</summary>
    public string Sha256 { get; set; } = "";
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
    /// <summary>Those of the folders where a device's task may also change files. None by default.</summary>
    public List<string> ChangeFolders { get; set; } = new();

    /// <summary>Whether a device's task may change files in this folder: it's still one of the folders, and ticked.</summary>
    public bool MayChange(string folder) => Folders.Contains(folder, StringComparer.OrdinalIgnoreCase) && ChangeFolders.Contains(folder, StringComparer.OrdinalIgnoreCase);

    public TaskSettings Copy() => new()
    {
        FromDevices = FromDevices, OwnNetwork = OwnNetwork, Folders = Folders.ToList(), ChangeFolders = ChangeFolders.ToList(),
        Agents = Agents.Select(a => new TaskAgent { Name = a.Name, Path = a.Path, Sha256 = a.Sha256 }).ToList(),
    };
}

/// <summary>The rules for tasks: which agents, which folders, and who may start one.</summary>
public static class TaskRules
{
    public const int MaxGoal = 8000, AtOnce = 3, PerHour = 10;
    public static readonly TimeSpan Limit = TimeSpan.FromHours(1);
    public static readonly IReadOnlySet<string> Tools = new HashSet<string>(StringComparer.Ordinal) { "task_choices", "list_tasks", "start_task", "stop_task" };

    /// <summary>The address range VPNs such as NetBird and Tailscale give their devices.</summary>
    private static readonly IpRange Vpn = new(IPAddress.Parse("100.64.0.0"), 10);

    /// <summary>
    /// The agents Gufo Manager can run by itself: each takes the goal on its standard input, so nothing a device sends is
    /// ever on a command line. Started here, each keeps its own permissions. Started by a device, it gets the options
    /// that hold it back: Claude Code without tool servers, without reading or writing outside the folder, without the
    /// folder's own settings (a task that changed them could give the next one more), and without a mode that approves
    /// on its own (what the user's own settings always allow stays allowed). In a folder the user ticked for it,
    /// it may change files: that mode approves edits inside the folder only, and no other commands. Codex isn't for devices: reading only, it can still read every file on this PC and use
    /// the tool servers in its settings, and its documentation has no option against that.
    /// </summary>
    private static readonly (string Name, string File, string[] Args, string[]? FromDevice)[] Known =
    {
        ("Claude Code", "claude.exe", new[] { "-p", Preface },
            new[] { "-p", Preface, "--permission-mode", AsksFirst, "--setting-sources", "user",
                "--settings", """{"permissions":{"blockReadsOutsideWorkingDirectories":true,"blockWritesOutsideWorkingDirectories":true}}""", "--strict-mcp-config", "--mcp-config", """{"mcpServers":{}}""" }),
        ("Codex", "codex.exe", new[] { "exec", "--skip-git-repo-check", "-" },
            null),
    };
    private const string Preface = "Do the task given on standard input.", AsksFirst = "default", ChangesFiles = "acceptEdits";

    /// <summary>An agent's options; null for one Gufo Manager doesn't know, or one that devices can't start.</summary>
    /// <param name="mayChange">For a device: it may change files in the folder it works in.</param>
    public static IReadOnlyList<string>? ArgsFor(string agent, bool fromDevice, bool mayChange = false)
    {
        if (Known.FirstOrDefault(k => k.Name == agent) is not { Name: not null } known) return null;
        if (!fromDevice) return known.Args;
        return mayChange ? known.FromDevice?.Select(a => a == AsksFirst ? ChangesFiles : a).ToList() : known.FromDevice;
    }

    /// <summary>What a program is now, to compare with what was approved; null when it can't be read.</summary>
    public static string? HashOf(string program)
    {
        try { using var f = File.OpenRead(program); return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(f)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The agents on this PC: on the PATH, or where their installers put them.</summary>
    public static IReadOnlyList<TaskAgent> Find(string? path, string home, Func<string, bool> exists)
    {
        var folders = (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(d => d.Trim('"')).Where(Path.IsPathFullyQualified).Append(Path.Combine(home, ".local", "bin")).ToList();
        return Known.Select(k => new TaskAgent { Name = k.Name, Path = folders.Select(d => Path.Combine(d, k.File)).FirstOrDefault(exists) ?? "" }).Where(a => a.Path.Length > 0).ToList();
    }

    /// <summary>
    /// Folders no agent works in, nor in one that holds them: Windows, programs, and apps' settings and keys. A task that
    /// could change Gufo Manager's own could give itself more.
    /// </summary>
    /// <param name="own">Where Gufo Manager and Gufo are, and their settings: beside the program in a test copy, so not always in AppData.</param>
    public static IReadOnlyList<string> Closed(string home, IEnumerable<string> own) => new[]
        {
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
        }.Select(Environment.GetFolderPath).Concat(new[] { "AppData", ".claude", ".codex", ".ssh" }.Select(d => Path.Combine(home, d))).Concat(own).Where(d => !string.IsNullOrWhiteSpace(d)).ToList();

    /// <summary>Why a folder can't be one agents work in; null when it can. Checked when it's chosen and at every start.</summary>
    /// <param name="isLink">Whether this folder is a link to another place.</param>
    public static string? FolderProblem(string folder, string home, IReadOnlyList<string> closed, Func<string, bool>? isLink = null)
    {
        if (!Path.IsPathFullyQualified(folder)) return "Choose a folder on this PC.";
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (full.StartsWith(@"\\", StringComparison.Ordinal)) return "Choose a folder on this PC, not on the network.";
        if (string.Equals(Path.GetPathRoot(full), full, StringComparison.OrdinalIgnoreCase)) return "A whole drive is too much. Choose a folder in it.";
        if (Models.OwnModels.Inside(home, full)) return "Your whole user folder is too much. Choose a folder in it.";
        if (closed.Any(c => Models.OwnModels.Inside(full, c) || Models.OwnModels.Inside(c, full))) return "Windows, programs and apps' own folders can't be one, nor a folder that holds them.";
        // A short name (PROGRA~1) or a link could stand for any of those.
        isLink ??= d => new DirectoryInfo(d).LinkTarget is not null;
        for (var d = full; Path.GetDirectoryName(d) is { } up; d = up)
            if (System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(d), @"~\d") || isLink(d)) return "This folder is a link or a short name. Choose the folder itself.";
        return null;
    }

    /// <summary>The sync service that shares this folder with other places, by the names their folders have; null for none.</summary>
    public static string? SyncedBy(string folder)
    {
        foreach (var part in Path.GetFullPath(folder).Split(Path.DirectorySeparatorChar))
            foreach (var (name, service) in new[] { ("OneDrive", "OneDrive"), ("Dropbox", "Dropbox"), ("Google Drive", "Google Drive"), ("GoogleDrive", "Google Drive"), ("My Drive", "Google Drive"), ("iCloudDrive", "iCloud Drive") })
                if (part.Equals(name, StringComparison.OrdinalIgnoreCase) || part.StartsWith(name + " ", StringComparison.OrdinalIgnoreCase)) return service;
        return null;
    }

    /// <summary>What a device calls a folder: its name, and its place in the list when two share it. Never the path.</summary>
    public static IReadOnlyList<(string Name, string Path)> FolderNames(IReadOnlyList<string> folders)
    {
        var names = folders.Select(f => Path.GetFileName(Path.TrimEndingDirectorySeparator(f))).ToList();
        return folders.Select((f, i) => (names.Count(n => n.Equals(names[i], StringComparison.OrdinalIgnoreCase)) > 1 ? $"{names[i]} ({i + 1})" : names[i], f)).ToList();
    }

    /// <summary>Whether a device's task may go on: its connection could still start it, with the same key, and change files there.</summary>
    public static bool MayGoOn(TaskSettings s, Connection? c, AgentTask t) =>
        c is not null && c.KeyHash == t.Key && Refusal(s, c, t.From) is null && (t.ChangesIn is null || s.MayChange(t.ChangesIn));

    /// <summary>The ticked folder that holds this one, so a task there may change files here too; null for none.</summary>
    public static string? ChangedThrough(string folder, IEnumerable<string> ticked) =>
        ticked.FirstOrDefault(t => !t.Equals(folder, StringComparison.OrdinalIgnoreCase) && Models.OwnModels.Inside(folder, t));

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
public sealed class AgentTask(string id, string name, string agent, string folder, string goal, string? connectionId, string by, string? from = null, string key = "")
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
    /// <summary>The device's address and its key's hash then: the task ends once either wouldn't do.</summary>
    public string? From { get; } = from;
    public string Key { get; } = key;
    /// <summary>The folder where this device's task may change files; null when it may not.</summary>
    public string? ChangesIn { get; init; }
    public DateTime Started { get; } = DateTime.Now;
    public WorkState State { get; internal set; }
    /// <summary>Why it failed or was stopped.</summary>
    public string Problem { get; internal set; } = "";
    /// <summary>What the agent wrote as its error. It may repeat the goal, so it's never logged.</summary>
    public string Error { get; internal set; } = "";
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
        ["startedAt"] = Started.ToString("s"), ["problem"] = Problem.Length > 0 ? Problem : null, ["error"] = Error.Length > 0 ? Error : null, ["answer"] = Going ? null : Answer,
    };
}

/// <summary>Runs tasks: an approved agent, in an approved folder, with the goal on its standard input. One time limit, and Stop.</summary>
public sealed class TaskRunner
{
    private const int KeepDone = 20;
    private readonly object _lock = new();
    private readonly List<AgentTask> _all = new();
    private readonly List<(string Connection, DateTime At)> _starts = new();

    /// <summary>A task started or ended (on any thread).</summary>
    public event Action<AgentTask>? Changed;
    public TimeSpan Limit { get; init; } = TaskRules.Limit;

    public IReadOnlyList<AgentTask> All { get { lock (_lock) return _all.ToList(); } }
    public IReadOnlyList<AgentTask> Going => All.Where(t => t.Going).ToList();

    /// <summary>Starts a task, or says why not. One at a time for devices, and a few in all.</summary>
    /// <param name="prepare">Run first, such as starting its models; returns why it can't go on, or null.</param>
    /// <param name="sha256">The program's hash when it was approved.</param>
    public string? Start(AgentTask t, string program, string sha256, IReadOnlyList<string> args, string folder, Func<CancellationToken, Task<string?>>? prepare = null)
    {
        lock (_lock)
        {
            if (t.ConnectionId is not null && _all.Any(x => x.Going && x.ConnectionId is not null)) return "A task from a device is going on already. Stop it, or wait until it's done.";
            if (_all.Count(x => x.Going) >= TaskRules.AtOnce) return $"{TaskRules.AtOnce} tasks are going on already. Stop one, or wait.";
            if (t.ConnectionId is { } id)
            {
                _starts.RemoveAll(s => s.At < DateTime.Now.AddHours(-1));
                if (_starts.Count(s => s.Connection == id) >= TaskRules.PerHour) return $"At most {TaskRules.PerHour} tasks an hour. Try again later.";
                _starts.Add((id, DateTime.Now));
            }
            _all.Insert(0, t);
            foreach (var old in _all.Where(x => !x.Going).Skip(KeepDone).ToList()) _all.Remove(old);
        }
        Changed?.Invoke(t);
        _ = Task.Run(() => RunAsync(t, program, sha256, args, folder, prepare));
        return null;
    }

    public static void Stop(AgentTask t, string why)
    {
        if (!t.Going) return;
        if (t.Problem.Length == 0) t.Problem = why;
        t.End.Cancel();
    }

    public void StopAll(string why) { foreach (var t in Going) Stop(t, why); }

    private async Task RunAsync(AgentTask t, string program, string sha256, IReadOnlyList<string> args, string folder, Func<CancellationToken, Task<string?>>? prepare)
    {
        var state = WorkState.Failed;
        var problem = "";
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(t.End.Token);
        limit.CancelAfter(Limit);
        Process? p = null;
        ProcessJob? job = null;
        try
        {
            if (prepare is not null && await prepare(limit.Token) is { } no) { problem = no; return; }
            limit.Token.ThrowIfCancellationRequested();
            // Held open until it runs, so it can't change between the check and the start.
            using var held = new FileStream(program, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(held, limit.Token)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
            {
                problem = $"{t.Agent} changed since it was approved (it may have updated itself). Approve it again in Work > Task settings.";
                return;
            }
            var utf8 = new UTF8Encoding(false);
            var info = new ProcessStartInfo(program)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8,
            };
            foreach (var a in args) info.ArgumentList.Add(a);
            // An agent doesn't get Gufo Manager's own variables, such as a key.
            foreach (var v in info.Environment.Keys.Where(k => k.StartsWith("GUFO", StringComparison.OrdinalIgnoreCase)).ToList()) info.Environment.Remove(v);
            job = new ProcessJob();
            p = Process.Start(info) ?? throw new InvalidOperationException("it didn't start");
            job.Add(p);   // before it gets its goal
            var errors = new StringBuilder();
            var reading = Task.WhenAll(ReadAsync(p.StandardOutput, s => t.Wrote(s)), ReadAsync(p.StandardError, s => { if (errors.Length < 2000) errors.Append(s); }));
            try { await p.StandardInput.WriteAsync(("Task:\n" + t.Goal).AsMemory(), limit.Token); p.StandardInput.Close(); }
            catch (IOException) { }   // it ended without reading its goal: its exit code says why
            await p.WaitForExitAsync(limit.Token);
            // A program it left running may hold the output open.
            try { await reading.WaitAsync(TimeSpan.FromSeconds(5), limit.Token); } catch (TimeoutException) { }
            if (p.ExitCode == 0) state = WorkState.Done;
            else
            {
                problem = $"{t.Agent} ended with an error ({p.ExitCode}).";
                t.Error = SafeText.Line(errors.ToString().Trim(), 300);
            }
        }
        catch (OperationCanceledException)
        {
            state = t.End.IsCancellationRequested ? WorkState.Stopped : WorkState.Failed;
            if (state == WorkState.Failed) problem = $"Stopped after {Limit.TotalMinutes:0} minutes, the most a task may take.";
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException) { problem = $"{t.Agent} didn't run: {e.Message}"; }
        finally
        {
            if (p is not null)
            {
                try { if (!p.HasExited) p.Kill(entireProcessTree: true); }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception or AggregateException) { }
                p.Dispose();
            }
            job?.Dispose();   // and whatever it left running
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
