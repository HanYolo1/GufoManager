using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gateway;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>A step of a task: what the agent called it, and a line for each model it used.</summary>
public sealed record WorkStepRow(string Name, string Took, IReadOnlyList<string> Models);

/// <summary>A task on the Work page: one line, and its steps when it's picked.</summary>
public sealed class WorkRow
{
    public WorkRow(WorkTask t, DateTime now, AgentTask? running = null)
    {
        Of = t;
        bool quiet = t.Quiet(now);
        Title = t.Reported ? t.Name : "Work without a name";
        int requests = t.Models.Sum(m => m.Requests), failed = t.Models.Sum(m => m.Failed);
        long tokens = t.Models.Sum(m => m.TokensIn + m.TokensOut);
        State = t.State switch
        {
            WorkState.Done => "Done",
            WorkState.Failed => "Failed",
            WorkState.Stopped => "Stopped",
            _ when !quiet => "Working",
            _ => t.Reported ? "No word since " + Clock(t.Last) : "",
        };
        Working = State == "Working";
        Failed = t.State == WorkState.Failed;
        CanStop = running is { Going: true };
        Goal = running?.Goal.Trim() ?? "";
        Answer = running is null ? "" : string.Join("\n\n", new[] { running.Going ? "" : running.Answer, running.Problem, running.Error }.Where(x => x.Length > 0));
        var step = t.Steps[^1].Name;
        Line = string.Join("  ·  ", new[]
        {
            t.App, Clock(t.Started), GufoLog.Elapsed((Working ? now : t.Ended ?? t.Last) - t.Started),
            requests == 0 ? t.By.Length > 0 ? "" : "no requests yet" : $"{requests:N0} request{(requests == 1 ? "" : "s")}" + (failed == 0 ? "" : $", {failed:N0} failed"),
            tokens == 0 ? "" : $"{tokens:N0} tokens",
            Working && step.Length > 0 ? step : "",
        }.Where(x => x.Length > 0));
        Steps = t.Steps.Where(s => s.Name.Length > 0 || s.Models.Count > 0).Select(s =>
        {
            int at = t.Steps.IndexOf(s);
            var end = at + 1 < t.Steps.Count ? t.Steps[at + 1].Started : Working ? now : t.Ended ?? t.Last;
            return new WorkStepRow(s.Name.Length > 0 ? s.Name : t.Reported ? "Before its first step" : "Requests", GufoLog.Elapsed(end - s.Started), s.Models.Select(ModelLine).ToList());
        }).ToList();
    }

    public WorkTask Of { get; }
    public string Title { get; }
    public string Line { get; }
    public string State { get; }
    public bool Working { get; }
    public bool Failed { get; }
    public IReadOnlyList<WorkStepRow> Steps { get; }
    public bool CanStop { get; }
    /// <summary>What was asked and answered, for a task started in Gufo Manager: only while it stays open.</summary>
    public string Goal { get; }
    public string Answer { get; }
    /// <summary>Its requests are its app's; Gufo Manager's own tasks don't know theirs.</summary>
    public bool HasRequests => Of.By.Length == 0;
    public string About => Of.By.Length > 0 ? Of.By + "." : Of.Reported ? "" : $"{Of.App} didn't say what it was doing, so its requests are grouped by time.";
    public override string ToString() => $"{Title}, {State}, {Line}";

    private static string Clock(DateTime t) => t.ToString(t.Date == DateTime.Today ? "HH:mm" : "d MMM HH:mm", CultureInfo.CurrentCulture);
    private static string ModelLine(WorkModel m) =>
        $"{m.Model}: {m.Requests:N0} request{(m.Requests == 1 ? "" : "s")}, {GufoLog.Elapsed(TimeSpan.FromMilliseconds(m.Milliseconds))}, {m.TokensIn:N0} tokens in, {m.TokensOut:N0} out"
        + (m.Failed == 0 ? "" : $", {m.Failed:N0} failed");
}

/// <summary>Work: what the connected agents do, task by task, with the models each step used.</summary>
public sealed partial class WorkViewModel(AppHost host) : ObservableObject
{
    private int _shown = -1;
    private DateTime _at;

    public ObservableCollection<WorkRow> Rows { get; } = new();
    [ObservableProperty] private WorkRow? _picked;
    /// <summary>A task Gufo Manager can stop goes on.</summary>
    [ObservableProperty] private bool _anyGoing;
    public bool HasAny => host.Work.Tasks.Count > 0;
    public bool HasAgent => host.Connections.Data.Connections.Any(c => c.Kind == ConnectionKind.Agent);
    public string EmptyText => HasAgent
        ? "Nothing yet. Tasks show here once an agent uses your models through its connection."
        : "Connect an agent, and what it does shows here: its tasks and steps, the models each step used, and how long it took. Or start a task with an agent you have.";
    /// <summary>On the sidebar's Work: how many tasks go on now.</summary>
    [ObservableProperty] private string _navBadge = "";
    public string NavBadgeTip => NavBadge.Length == 0 ? "" : "An agent is working";

    /// <summary>A request that came through the Gateway with a connection's key.</summary>
    public void Add(string connectionId, MonitoredRequest r)
    {
        if (host.Connections.Data.Connections.FirstOrDefault(c => c.Id == connectionId) is { } c)
            host.Work.Add(c.Id, c.Name, c.Kind == ConnectionKind.Agent, r);
    }

    /// <summary>From the two-second check: saves now and then, and redraws the page while it shows.</summary>
    public void Refresh(bool shown, DateTime now)
    {
        host.Work.Save(now);
        NavBadge = host.Work.Tasks.Any(t => t is { Reported: true, Ended: null } && !t.Quiet(now)) ? "•" : "";
        OnPropertyChanged(nameof(NavBadgeTip));
        if (!shown || (_shown == host.Work.Version && now - _at < TimeSpan.FromSeconds(20))) return;
        _shown = host.Work.Version; _at = now;
        var picked = Picked?.Of.Id;
        Rows.Clear();
        var going = host.Tasks.All.ToDictionary(t => t.Id);
        foreach (var t in host.Work.Tasks) Rows.Add(new WorkRow(t, now, going.GetValueOrDefault(t.Id)));
        AnyGoing = going.Values.Any(t => t.Going);
        Picked = picked is null ? null : Rows.FirstOrDefault(r => r.Of.Id == picked);
        foreach (var n in new[] { nameof(HasAny), nameof(HasAgent), nameof(EmptyText) }) OnPropertyChanged(n);
    }

    [RelayCommand]
    private void ClearWork()
    {
        if (!HasAny || !UndoBar.Instance.Proceed("Clear the list of agents' tasks?\n\nNew ones show from now on.", "Clear tasks")) return;
        var old = host.Work.Clear();
        Redraw();
        host.Activity.Record($"Work: cleared the list of agents' tasks ({old.Count})");
        UndoBar.Instance.Offer("Cleared the agents' tasks.", () => { host.Work.Restore(old); Redraw(); host.Activity.Record("Work: brought the list of agents' tasks back"); });

        void Redraw() { host.Work.Save(DateTime.Now, always: true); Refresh(true, DateTime.Now); }
    }
}
