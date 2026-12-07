using System.Management;

namespace GufoManager.Core.Gufo;

/// <summary>
/// Tells about each new gufo.exe within about a second of its start (WMI __InstanceCreationEvent;
/// no admin needed, unlike Win32_ProcessStartTrace), so its starter can be looked up while it is
/// more likely still running. The 2-second poll stays as the fallback.
/// </summary>
public sealed class GufoStartWatcher : IDisposable
{
    private ManagementEventWatcher? _watcher;

    /// <summary>Raised on a WMI thread with the new process, its parent and its grandparent (null when gone).</summary>
    public event Action<GufoProcess, ProcessInfo?, ProcessInfo?>? Started;

    /// <summary>Starts watching; false when WMI events aren't available (the poll still works).</summary>
    public bool Start()
    {
        try
        {
            _watcher = new ManagementEventWatcher(new WqlEventQuery(
                "SELECT * FROM __InstanceCreationEvent WITHIN 1 WHERE TargetInstance ISA 'Win32_Process' AND TargetInstance.Name = 'gufo.exe'"));
            _watcher.EventArrived += OnEvent;
            _watcher.Start();
            return true;
        }
        catch (Exception e) when (e is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            _watcher?.Dispose();
            _watcher = null;
            return false;
        }
    }

    private void OnEvent(object sender, EventArrivedEventArgs e)
    {
        try
        {
            if (e.NewEvent["TargetInstance"] is not ManagementBaseObject o) return;
            using (o)
            {
                var p = new GufoProcess(Convert.ToInt32(o["ProcessId"], CultureInfo.InvariantCulture), Convert.ToInt32(o["ParentProcessId"], CultureInfo.InvariantCulture),
                    o["CommandLine"] as string ?? "", o["ExecutablePath"] as string)
                { StartedAt = GufoProcesses.WmiTime(o["CreationDate"]) };
                // Parent first: it's the one most likely to exit any moment.
                var parent = GufoProcesses.Info(p.ParentPid);
                var grand = parent is null ? null : GufoProcesses.Info(parent.ParentPid);
                Started?.Invoke(p, parent, grand);
            }
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or InvalidCastException or FormatException) { }
    }

    public void Dispose()
    {
        try { _watcher?.Stop(); } catch (Exception e) when (e is ManagementException or System.Runtime.InteropServices.COMException) { }
        _watcher?.Dispose();
        _watcher = null;
    }
}
