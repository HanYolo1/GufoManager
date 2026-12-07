using System.Runtime.InteropServices;

namespace GufoManager.App.Services;

/// <summary>
/// Keeps Windows from sleeping (the screen may still turn off) through SetThreadExecutionState. The request
/// belongs to the calling thread, so it's only ever called from the UI thread; it ends when the app quits.
/// </summary>
public static class KeepAwake
{
    private const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001;
    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint flags);
    private static bool _on;

    public static bool IsOn => _on;

    public static void Set(bool on)
    {
        if (on == _on) return;
        _on = on;
        _ = SetThreadExecutionState(on ? EsContinuous | EsSystemRequired : EsContinuous);
    }
}
