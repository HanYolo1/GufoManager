using System.Text.Json;
using System.Text.Json.Serialization;
using GufoManager.Core.Mcp;
using GufoManager.Core.Util;

namespace GufoManager.Core.Servers;

public enum WorkState { Working, Done, Failed, Stopped }

/// <summary>What one model did in a step: counts only.</summary>
public sealed class WorkModel
{
    public string Model { get; set; } = "";
    public int Requests { get; set; }
    public int Failed { get; set; }
    public long TokensIn { get; set; }
    public long TokensOut { get; set; }
    public double Milliseconds { get; set; }
}

public sealed class WorkStep
{
    /// <summary>What the agent called it; empty for requests before its first step, and for work it didn't report.</summary>
    public string Name { get; set; } = "";
    public DateTime Started { get; set; }
    public List<WorkModel> Models { get; set; } = new();
}

/// <summary>One task of one agent: what it said it does, and the requests it made meanwhile. Never what was asked or answered.</summary>
public sealed class WorkTask
{
    public string Id { get; set; } = "";
    public string ConnectionId { get; set; } = "";
    public string App { get; set; } = "";
    /// <summary>The name the agent gave; empty when it didn't report one (its requests are then grouped by time).</summary>
    public string Name { get; set; } = "";
    public DateTime Started { get; set; }
    public DateTime Last { get; set; }
    public DateTime? Ended { get; set; }
    public WorkState State { get; set; }
    public List<WorkStep> Steps { get; set; } = new();
    /// <summary>For a task started in Gufo Manager: who started it, and the folder's name; empty for one an agent reported.</summary>
    public string By { get; set; } = "";

    [JsonIgnore] public bool Reported => Name.Length > 0;
    [JsonIgnore] public IEnumerable<WorkModel> Models => Steps.SelectMany(s => s.Models);

    /// <summary>Nothing heard for a while: it may be done, or stuck. Work that was never reported simply ended.</summary>
    public bool Quiet(DateTime now) => Ended is null && By.Length == 0 && now - Last > (Reported ? WorkBook.QuietAfter : WorkBook.Gap);
}

/// <summary>
/// What agents did: the tasks they report through the agent tools, and for those that don't, their requests grouped by
/// time. Names (at most <see cref="MaxName"/> characters) and counts only, in work.json, until the user clears them.
/// </summary>
public sealed class WorkBook(string path)
{
    public const int Keep = 200, MaxSteps = 50, MaxName = 80;
    /// <summary>Requests this far apart are separate work, for agents that don't report tasks.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan QuietAfter = TimeSpan.FromMinutes(15);
    /// <summary>A task without a word for this long no longer collects the agent's requests.</summary>
    private static readonly TimeSpan Forget = TimeSpan.FromHours(2);
    /// <summary>Gufo logs whole seconds and is read every two.</summary>
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(3);
    /// <summary>An agent's first request leads to its first report, so it belongs to that task.</summary>
    private static readonly TimeSpan LeadIn = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan SaveEvery = TimeSpan.FromSeconds(15);

    private readonly List<WorkTask> _tasks = new();
    private DateTime _saved;
    private bool _changed;

    /// <summary>Newest first.</summary>
    public IReadOnlyList<WorkTask> Tasks => _tasks;
    /// <summary>Goes up with every change, so a view knows when to redraw.</summary>
    public int Version { get; private set; }

    public void Load()
    {
        try
        {
            if (!File.Exists(path)) return;
            var read = JsonSerializer.Deserialize<List<WorkTask?>>(File.ReadAllText(path)) ?? new();
            _tasks.Clear();
            foreach (var t in read.OfType<WorkTask>().Where(t => t.Id is { Length: > 0 }).OrderByDescending(t => t.Started).Take(Keep))
            {
                t.Name = Clean(t.Name); t.App = Clean(t.App); t.ConnectionId ??= "";
                t.Steps = (t.Steps ?? new()).Where(s => s is not null).Take(MaxSteps).ToList();
                foreach (var s in t.Steps) { s.Name = Clean(s.Name); s.Models = (s.Models ?? new()).Where(m => m?.Model is not null).ToList(); }
                if (t.Steps.Count == 0) t.Steps.Add(new WorkStep { Started = t.Started });
                t.By = Clean(t.By);
                // Gufo Manager ended while it went on, and the task with it.
                if (t.By.Length > 0 && t.Ended is null) { t.Ended = t.Last; t.State = WorkState.Stopped; }
                _tasks.Add(t);
            }
        }
        // History only: one that can't be read starts again.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }

    public void Save(DateTime now, bool always = false)
    {
        if (!_changed || (!always && now - _saved < SaveEvery)) return;
        _saved = now;
        try { AtomicFile.WriteAllText(path, JsonSerializer.Serialize(_tasks)); _changed = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>An agent says what it does: a task it already works on (by name) goes on, another name starts a new one.</summary>
    public WorkTask Report(string connectionId, string app, string task, string? step, WorkState state, DateTime now)
    {
        task = Clean(task); step = Clean(step);
        var t = _tasks.FirstOrDefault(x => x.ConnectionId == connectionId && x.Reported && x.Ended is null && x.Name == task && now - x.Last <= Forget);
        if (t is null)
        {
            // The request that led to this report was counted before the task had a name.
            t = _tasks.FirstOrDefault(x => x.ConnectionId == connectionId && !x.Reported && now - x.Started <= LeadIn);
            if (t is null) Add(t = New(connectionId, app, now));
            t.Name = task;
        }
        if (step.Length > 0 && t.Steps[^1].Name != step)
        {
            if (t.Steps[^1] is { Name.Length: 0, Models.Count: 0 }) t.Steps[^1].Name = step;
            else if (t.Steps.Count < MaxSteps) t.Steps.Add(new WorkStep { Name = step, Started = now });
        }
        t.Last = now; t.State = state;
        t.Ended = state == WorkState.Working ? null : now;
        Changed();
        return t;
    }

    /// <summary>A task Gufo Manager runs started or ended. Its goal and answer aren't kept.</summary>
    public void Note(AgentTask task, DateTime now)
    {
        var t = _tasks.FirstOrDefault(x => x.Id == task.Id);
        if (t is null)
        {
            Add(t = New("", task.Agent, task.Started));
            t.Id = task.Id; t.Name = Clean(task.Name); t.By = Clean($"Started by {task.By} in {task.Folder}");
        }
        t.State = task.State; t.Last = now; t.Ended = task.Going ? null : now;
        Changed();
    }

    /// <summary>A request through the Gateway from a connection. One that isn't an agent only counts while it reports a task.</summary>
    public void Add(string connectionId, string app, bool agent, MonitoredRequest r)
    {
        var at = r.Ended;
        var mine = _tasks.Where(t => t.ConnectionId == connectionId).ToList();
        // The step under way then. With two tasks at once, the one reported last.
        var step = mine.Where(t => t.Reported && at - t.Last <= Forget && (t.Ended is not { } end || at <= end + Slack))
            .SelectMany(t => t.Steps.Select(s => (Task: t, Step: s))).Where(x => x.Step.Started <= at).OrderByDescending(x => x.Step.Started).FirstOrDefault();
        if (step.Task is null && mine.Where(t => t.Reported && t.Started > at && t.Started - at <= LeadIn).MinBy(t => t.Started) is { } next)
            step = (next, next.Steps[0]);
        if (step.Task is null)
        {
            if (!agent) return;
            var t = mine.FirstOrDefault(t => !t.Reported && at >= t.Started - Gap && at - t.Last <= Gap);
            if (t is null) Add(t = New(connectionId, app, r.Began));
            step = (t, t.Steps[^1]);
        }
        var m = step.Step.Models.FirstOrDefault(m => m.Model == r.Model);
        if (m is null) step.Step.Models.Add(m = new WorkModel { Model = r.Model });
        m.Requests++;
        if (r.Failed) m.Failed++;
        m.TokensIn += r.Request.PromptTokens ?? 0;
        m.TokensOut += r.Request.GeneratedTokens ?? 0;
        m.Milliseconds += r.Request.DurationMs ?? 0;
        if (at > step.Task.Last) step.Task.Last = at;
        Changed();
    }

    /// <summary>Forgets everything; returns what there was, for Undo.</summary>
    public IReadOnlyList<WorkTask> Clear()
    {
        var old = _tasks.ToList();
        _tasks.Clear();
        Changed();
        return old;
    }

    public void Restore(IEnumerable<WorkTask> old)
    {
        var all = _tasks.Concat(old).DistinctBy(t => t.Id).OrderByDescending(t => t.Started).Take(Keep).ToList();
        _tasks.Clear(); _tasks.AddRange(all);
        Changed();
    }

    private static WorkTask New(string connectionId, string app, DateTime at) => new()
    {
        Id = Guid.NewGuid().ToString("N"), ConnectionId = connectionId, App = Clean(app), Started = at, Last = at, Steps = { new WorkStep { Started = at } },
    };

    private void Add(WorkTask t)
    {
        _tasks.Insert(0, t);
        if (_tasks.Count > Keep) _tasks.RemoveRange(Keep, _tasks.Count - Keep);
    }

    private void Changed() { _changed = true; Version++; }

    private static string Clean(string? s) => SafeText.Line(s?.Trim(), MaxName);
}
