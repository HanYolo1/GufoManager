namespace GufoManager.Core.Servers;

/// <summary>
/// Limits automatic restarts so a server that keeps crashing (a bad option, too little GPU
/// memory) isn't restarted forever: at most <see cref="MaxRestarts"/> in <see cref="Window"/>.
/// </summary>
public sealed class CrashGuard
{
    /// <summary>What to do about a server that stopped by itself.</summary>
    public enum Action { Nothing, Tell, TooMany, Restart }

    /// <summary>
    /// 0.65.3: decides it in one place. While a Gufo update runs (<paramref name="paused"/>) nothing is done or counted:
    /// the update stops the servers and starts them again itself.
    /// </summary>
    public Action OnStopped(bool paused, bool restartOnCrash, DateTime now) =>
        paused ? Action.Nothing : !restartOnCrash ? Action.Tell : TryRestart(now) ? Action.Restart : Action.TooMany;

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
