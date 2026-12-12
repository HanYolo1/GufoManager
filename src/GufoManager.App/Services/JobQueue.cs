using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.Core.Gufo;

namespace GufoManager.App.Services;

public sealed record GufoJob(string Label, IReadOnlyList<string> Args, string? ModelId = null);

/// <summary>Runs gufo model commands one at a time and shows their output.</summary>
public sealed partial class JobQueue : ObservableObject
{
    private readonly GufoCli _cli;
    private readonly System.Windows.Threading.DispatcherTimer _flush;
    private readonly Queue<GufoJob> _queue = new();
    // Output arrives on background threads; it is queued without locks and drained on the UI
    // thread (blocking the UI thread, even briefly on a lock, must never happen in this app).
    private readonly ConsoleBuffer _buffer = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _incoming = new();

    [ObservableProperty] private GufoJob? _current;
    [ObservableProperty] private string _output = "Downloads run one at a time and resume if interrupted; Gufo checks every file.";
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private int _queuedCount;

    /// <summary>Raised on the UI thread when a job ends (job, exit code).</summary>
    public event Action<GufoJob, int>? JobFinished;

    public JobQueue(GufoCli cli)
    {
        _cli = cli;
        // Output can arrive very fast (progress bars); refresh the text box a few times a second while a job runs.
        _flush = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _flush.Tick += (_, _) => FlushOutput();
    }

    public bool IsBusy => Current is not null;

    /// <summary>The output of the job that just ended (read in <see cref="JobFinished"/>).</summary>
    public string LastOutput { get; private set; } = "";

    public IEnumerable<GufoJob> Pending => _queue;

    public bool IsQueuedOrRunning(string args) =>
        (Current is not null && string.Join(' ', Current.Args) == args) || _queue.Any(j => string.Join(' ', j.Args) == args);

    public void Enqueue(GufoJob job)
    {
        if (IsQueuedOrRunning(string.Join(' ', job.Args))) return;
        _queue.Enqueue(job);
        QueuedCount = _queue.Count;
        if (Current is null) _ = RunNextAsync();
        else UpdateStatus();
    }

    private async Task RunNextAsync()
    {
        while (_queue.Count > 0)
        {
            var job = _queue.Dequeue();
            QueuedCount = _queue.Count;
            Current = job;
            UpdateStatus();
            _incoming.Clear();
            _buffer.Clear();
            _buffer.AppendLine("> gufo " + string.Join(' ', job.Args));
            Output = _buffer.Text;
            _flush.Start();
            int code;
            try
            {
                var r = await Task.Run(() => _cli.RunAsync(job.Args, text => _incoming.Enqueue(text)));
                code = r.ExitCode;
            }
            catch (Exception e)
            {
                _incoming.Enqueue("\n" + e.Message + "\n");
                code = -1;
            }
            _flush.Stop();
            _incoming.Enqueue(code == 0 ? "\n[finished]\n" : $"\n[failed: exit code {code}]\n");
            FlushOutput();
            LastOutput = _buffer.Text;
            Current = null;
            StatusText = code == 0 ? $"{job.Label}: finished." : $"{job.Label}: failed (exit code {code}); details below.";
            // 0.34.1: each handler on its own, so one that fails doesn't stop the jobs still queued.
            foreach (var handler in JobFinished?.GetInvocationList() ?? Array.Empty<Delegate>())
            {
                try { ((Action<GufoJob, int>)handler)(job, code); }
                catch (Exception e) { App.LogError($"After the job \"{job.Label}\"", e); }
            }
        }
        QueuedCount = 0;
    }

    private void UpdateStatus()
    {
        if (Current is null) return;
        StatusText = Current.Label + "..." + (_queue.Count > 0 ? $"  ({_queue.Count} more queued)" : "");
    }

    private void FlushOutput()
    {
        bool any = false;
        while (_incoming.TryDequeue(out var s)) { _buffer.Append(s); any = true; }
        if (any) Output = _buffer.Text;
    }
}
