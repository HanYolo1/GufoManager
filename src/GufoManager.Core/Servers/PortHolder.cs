using GufoManager.Core.Util;

namespace GufoManager.Core.Servers;

/// <summary>Which program listens on a port, for "Port 8083 is held by Hermes (hermes.exe, PID 1234)".</summary>
public static class PortHolder
{
    /// <summary>The process listening on the port (IPv4 or IPv6), or null.</summary>
    public static int? ListenerPid(IEnumerable<TcpRow> tcp, int port) =>
        tcp.Where(r => r.State == TcpState.Listen && r.LocalPort == port && r.Pid > 0).Select(r => (int?)r.Pid).FirstOrDefault();

    /// <summary>The listener on a port, described, or null when nothing listens or it can't be named.</summary>
    public static string? Who(int port) => ListenerPid(TcpTable.Read(), port) is { } pid ? Describe(pid) : null;

    /// <summary>"Hermes (hermes.exe, PID 1234)", "hermes.exe (PID 1234)" or "PID 4 (Windows)"; null if it's gone.</summary>
    public static string? Describe(int pid)
    {
        if (pid == 4) return "Windows itself (PID 4, for example a web service using http.sys)";
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            var exe = p.ProcessName + ".exe";
            string? desc = null;
            try { desc = p.MainModule?.FileVersionInfo.FileDescription?.Trim(); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
            return Name(exe, desc, pid);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }
    }

    /// <summary>Puts the parts together; a description that's just the exe name again is left out.</summary>
    public static string Name(string exe, string? description, int pid) =>
        !string.IsNullOrWhiteSpace(description) && description.Length <= 40 &&
        !description.Equals(Path.GetFileNameWithoutExtension(exe), StringComparison.OrdinalIgnoreCase) &&
        !description.Equals(exe, StringComparison.OrdinalIgnoreCase)
            ? $"{description} ({exe}, PID {pid})"
            : $"{exe} (PID {pid})";
}
