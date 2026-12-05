using System.Diagnostics;
using System.Management;

namespace GufoManager.Core.Gufo;

public sealed record GufoProcess(int Pid, int ParentPid, string CommandLine, string? ExePath);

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
