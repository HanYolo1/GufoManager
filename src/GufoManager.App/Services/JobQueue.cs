using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;

namespace GufoManager.App.Services;

/// <param name="Hold">0.67.2: what keeps servers off the model's files; let go when the job ends or leaves the queue.</param>
public sealed record GufoJob(string Label, IReadOnlyList<string> Args, string? ModelId = null, IDisposable? Hold = null);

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

    /// <summary>0.63.0: the exit code a job stopped with Cancel reports to <see cref="JobFinished"/>.</summary>
    public const int CancelledCode = -2;
    private CancellationTokenSource? _cts;
    private TaskCompletionSource? _ended;
    private Func<Task>? _afterCancel;
    private bool _looping;
    // Written only by the job running (one at a time), read on the UI thread: swapped whole, never locked.
    private volatile int[] _ownPids = Array.Empty<int>();

    /// <summary>0.65.0: takes the snapshot of the partial download files when a job starts (set by the Models page).</summary>
    public Func<IReadOnlyDictionary<string, DateTime>>? TakeSnapshot { get; set; }

    /// <summary>0.65.0: the partial files there when the running job started; its own are the ones new or written since.</summary>
    public IReadOnlyDictionary<string, DateTime> CurrentSnapshot { get; private set; } = new Dictionary<string, DateTime>();

    /// <summary>0.63.0: whether a gufo process is one a job here started (the running one or the two before it, which may still be exiting).</summary>
    public bool IsOwnProcess(int pid) => pid != 0 && _ownPids.Contains(pid);

    /// <summary>Raised on the UI thread when a job ends (job, exit code).</summary>
    public event Action<GufoJob, int>? JobFinished;

    private readonly ServerManager _servers;

    public JobQueue(GufoCli cli, ServerManager servers)
    {
        _cli = cli;
        _servers = servers;
        // Output can arrive very fast (progress bars); refresh the text box a few times a second while a job runs.
        _flush = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _flush.Tick += (_, _) => FlushOutput();
    }

    public bool IsBusy => Current is not null;

    /// <summary>The output of the job that just ended (read in <see cref="JobFinished"/>).</summary>
    public string LastOutput { get; private set; } = "";

    /// <summary>0.67.2: the exit code of the job that ended last.</summary>
    public int LastCode { get; private set; }

    public IEnumerable<GufoJob> Pending => _queue;

    public bool IsQueuedOrRunning(string args) =>
        (Current is not null && string.Join(' ', Current.Args) == args) || _queue.Any(j => string.Join(' ', j.Args) == args);

    /// <summary>
    /// 0.63.0: stops the running job (its gufo process and the processes it started). <paramref name="afterEnd"/>
    /// runs once it has ended and before the next queued job starts (so deleting its files can't race the next
    /// download); the task completes after that. Null when nothing runs. Jobs queued after it still run.
    /// </summary>
    public Task? CancelCurrent(Func<Task>? afterEnd = null)
    {
        if (Current is null || _cts is null || _ended is null) return null;
        if (_cts.IsCancellationRequested) return _ended.Task;   // already being cancelled
        _afterCancel = afterEnd;
        _cts.Cancel();
        return _ended.Task;
    }

    /// <summary>0.63.0: takes a model's jobs off the queue (not the running one); how many were taken off.</summary>
    public int RemoveQueued(string modelId)
    {
        var keep = _queue.Where(j => j.ModelId != modelId).ToList();
        int removed = _queue.Count - keep.Count;
        if (removed == 0) return 0;
        foreach (var j in _queue.Except(keep).ToList()) j.Hold?.Dispose();
        _queue.Clear();
        foreach (var j in keep) _queue.Enqueue(j);
        QueuedCount = _queue.Count;
        UpdateStatus();
        return removed;
    }

    public void Enqueue(GufoJob job)
    {
        if (IsQueuedOrRunning(string.Join(' ', job.Args))) { job.Hold?.Dispose(); return; }
        _queue.Enqueue(job);
        QueuedCount = _queue.Count;
        if (!_looping) _ = RunNextAsync();
        else UpdateStatus();
    }

    private async Task RunNextAsync()
    {
        _looping = true;
        try { await RunLoopAsync(); }
        finally { _looping = false; }
    }

    private const string WaitingText = "Waiting for the Gufo update to finish...";

    private async Task RunLoopAsync()
    {
        while (_queue.Count > 0)
        {
            // 0.65.4: a Gufo update stops the running job; the next one waits until the versions are switched, or its
            // gufo.exe would lock the folder being replaced. It stays queued meanwhile, so it can still be taken off.
            if (_servers.TryBeginStart() is not { } begun)
            {
                StatusText = WaitingText;
                await Task.Delay(1000);
                continue;
            }
            using var starting = begun;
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
            using var cts = new CancellationTokenSource();
            _cts = cts;
            _ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _afterCancel = null;
            try { CurrentSnapshot = TakeSnapshot?.Invoke() ?? new Dictionary<string, DateTime>(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { CurrentSnapshot = new Dictionary<string, DateTime>(); }
            void Started(int pid) { _ownPids = _ownPids.Append(pid).TakeLast(3).ToArray(); starting.Dispose(); }
            try
            {
                var r = await Task.Run(() => _cli.RunAsync(job.Args, text => _incoming.Enqueue(text), Started, cts.Token));
                code = r.ExitCode;
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                code = CancelledCode;
            }
            catch (Exception e)
            {
                _incoming.Enqueue("\n" + e.Message + "\n");
                code = -1;
            }
            starting.Dispose();   // it never started
            _flush.Stop();
            _incoming.Enqueue(code == 0 ? "\n[finished]\n" : code == CancelledCode ? "\n[cancelled]\n" : $"\n[failed: exit code {code}]\n");
            FlushOutput();
            LastOutput = _buffer.Text;
            LastCode = code;
            job.Hold?.Dispose();
            _cts = null;
            Current = null;
            StatusText = code == 0 ? $"{job.Label}: finished." : code == CancelledCode ? $"{job.Label}: cancelled."
                : $"{job.Label}: failed (exit code {code}); details below.";
            if (code == CancelledCode && _afterCancel is { } after)
            {
                _afterCancel = null;
                try { await after(); }
                catch (Exception e) { App.LogError($"After cancelling \"{job.Label}\"", e); }
            }
            _ended.TrySetResult();
            // 0.34.1: each handler on its own, so one that fails doesn't stop the jobs still queued.
            foreach (var handler in JobFinished?.GetInvocationList() ?? Array.Empty<Delegate>())
            {
                try { ((Action<GufoJob, int>)handler)(job, code); }
                catch (Exception e) { App.LogError($"After the job \"{job.Label}\"", e); }
            }
        }
        QueuedCount = 0;
        if (StatusText == WaitingText) StatusText = "";   // the jobs that waited were all taken off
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
