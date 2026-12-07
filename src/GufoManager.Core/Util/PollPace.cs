namespace GufoManager.Core.Util;

/// <summary>
/// How often Gufo Manager looks at its servers. Every two seconds while the window shows or something is going on;
/// less often while it waits hidden in the tray with nothing to follow, to save battery.
/// </summary>
public static class PollPace
{
    public static readonly TimeSpan Busy = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(6);

    /// <param name="windowShown">The window is open and not minimized.</param>
    /// <param name="busy">A task or download runs, a server is starting, or an app is connected to a server.</param>
    public static TimeSpan Next(bool windowShown, bool busy) => windowShown || busy ? Busy : Quiet;
}
