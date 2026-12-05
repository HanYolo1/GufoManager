namespace GufoManager.Core.Servers;

/// <summary>
/// Limits automatic restarts so a server that keeps crashing (a bad option, too little GPU
/// memory) isn't restarted forever: at most <see cref="MaxRestarts"/> in <see cref="Window"/>.
/// </summary>
public sealed class CrashGuard
{
    public const int MaxRestarts = 3;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    private readonly Queue<DateTime> _restarts = new();

    /// <summary>Call when the server stopped unexpectedly; true if it may be restarted now.</summary>
    public bool TryRestart(DateTime now)
    {
        while (_restarts.Count > 0 && now - _restarts.Peek() > Window) _restarts.Dequeue();
        if (_restarts.Count >= MaxRestarts) return false;
        _restarts.Enqueue(now);
        return true;
    }

    /// <summary>Forget past crashes, e.g. after the user starts the server by hand.</summary>
    public void Reset() => _restarts.Clear();
}
