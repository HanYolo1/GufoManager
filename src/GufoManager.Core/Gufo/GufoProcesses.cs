using System.Diagnostics;
using System.Management;

namespace GufoManager.Core.Gufo;

public sealed record GufoProcess(int Pid, int ParentPid, string CommandLine, string? ExePath)
{
    /// <summary>
    /// False for a gufo this app can't inspect: one started elevated (from an administrator
    /// window) shows no command line or path to a normal process, and can't be stopped by it.
    /// </summary>
    public bool CanRead => CommandLine.Length > 0 && ExePath is not null;
}

/// <summary>Finds running gufo.exe processes, whoever started them.</summary>
public static class GufoProcesses
{
    public static List<GufoProcess> List()
    {
        var result = new List<GufoProcess>();
        try
        {
            using var q = new ManagementObjectSearcher(
                "SELECT ProcessId, ParentProcessId, CommandLine, ExecutablePath FROM Win32_Process WHERE Name='gufo.exe'");
            foreach (ManagementObject o in q.Get())
            {
                using (o)
                {
                    result.Add(new GufoProcess(
                        Convert.ToInt32(o["ProcessId"]),
                        Convert.ToInt32(o["ParentProcessId"]),
                        o["CommandLine"] as string ?? "",
                        o["ExecutablePath"] as string));
                }
            }
        }
        catch (ManagementException) { }
        catch (System.Runtime.InteropServices.COMException) { }
        return result;
    }

    /// <summary>
    /// The processes whose gufo.exe lives in this folder. One whose path can't be read is
    /// included, since it might be holding files in the folder.
    /// </summary>
    public static List<GufoProcess> InFolder(IEnumerable<GufoProcess> processes, string folder)
    {
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return processes.Where(p => p.ExePath is null ||
            Path.GetFullPath(p.ExePath).StartsWith(dir, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>Kills the processes and waits until they (and the given extra processes) are gone.</summary>
    public static async Task KillAndWaitAsync(IEnumerable<int> pids, IEnumerable<int>? alsoWaitFor = null, TimeSpan? timeout = null)
    {
        var kill = pids.ToList();
        foreach (var pid in kill)
        {
            try { using var p = Process.GetProcessById(pid); p.Kill(entireProcessTree: true); }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
        var wait = kill.Concat(alsoWaitFor ?? Enumerable.Empty<int>()).Distinct().ToList();
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(20));
        while (DateTime.UtcNow < deadline)
        {
            if (!wait.Any(IsAlive)) return;
            await Task.Delay(250).ConfigureAwait(false);
        }
    }

    public static bool IsAlive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }
}
