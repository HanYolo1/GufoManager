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

    /// <summary>When the process started (local time); null when unknown. With the pid it identifies the process, since pids are reused.</summary>
    public DateTime? StartedAt { get; init; }

    /// <summary>
    /// 0.36.0: false for a registered other engine's process (llama-server, Lemonade...), listed so its server card
    /// can find it. Everything about Gufo (its command lines, its folder, its downloads) looks only at gufo.exe.
    /// </summary>
    public bool IsGufo { get; init; } = true;

    /// <summary>What this gufo's command line says it serves; null for anything that isn't a `gufo serve`.</summary>
    public Servers.ServerArgs.ServeInfo? Serve => IsGufo ? Servers.ServerArgs.ParseServe(CommandLine) : null;
}

/// <summary>Any process, as far as the "started by" record needs it.</summary>
public sealed record ProcessInfo(int Pid, int ParentPid, string Name, string? ExePath, DateTime? StartedAt);

/// <summary>Finds running gufo.exe processes, whoever started them.</summary>
public static class GufoProcesses
{
    public static List<GufoProcess> List()
    {
        var result = new List<GufoProcess>();
        try
        {
            // 0.36.0: the registered other engines' programs too, by file name (WQL quotes doubled away).
            var engines = Servers.Engines.Registered.Select(e => e.Exe).Where(x => x.Length > 0).ToList();
            var names = engines.Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n) && !n.Equals("gufo.exe", StringComparison.OrdinalIgnoreCase))
                .Select(n => n!.Replace("'", "", StringComparison.Ordinal).Replace("\\", "", StringComparison.Ordinal))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var where = string.Concat(names.Select(n => $" OR Name='{n}'"));
            using var q = new ManagementObjectSearcher(
                "SELECT ProcessId, ParentProcessId, Name, CommandLine, ExecutablePath, CreationDate FROM Win32_Process WHERE Name='gufo.exe'" + where);
            foreach (ManagementObject o in q.Get())
            {
                using (o)
                {
                    var exe = o["ExecutablePath"] as string;
                    bool gufo = string.Equals(o["Name"] as string, "gufo.exe", StringComparison.OrdinalIgnoreCase);
                    // Another engine's program counts only when it's one the user registered (same path), or unreadable.
                    if (!gufo && exe is not null && !engines.Any(e => string.Equals(e, exe, StringComparison.OrdinalIgnoreCase))) continue;
                    result.Add(new GufoProcess(
                        Convert.ToInt32(o["ProcessId"], CultureInfo.InvariantCulture),
                        Convert.ToInt32(o["ParentProcessId"], CultureInfo.InvariantCulture),
                        o["CommandLine"] as string ?? "",
                        exe)
                    { StartedAt = WmiTime(o["CreationDate"]), IsGufo = gufo });
                }
            }
        }
        catch (ManagementException) { }
        catch (System.Runtime.InteropServices.COMException) { }
        return result;
    }

    internal static DateTime? WmiTime(object? value)
    {
        if (value is not string s || s.Length == 0) return null;
        try { return ManagementDateTimeConverter.ToDateTime(s); }
        catch (FormatException) { return null; }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    /// <summary>Name, parent and start time of one process (any program); null when it's gone.</summary>
    public static ProcessInfo? Info(int pid)
    {
        if (pid <= 0) return null;
        try
        {
            using var q = new ManagementObjectSearcher(
                $"SELECT ProcessId, ParentProcessId, Name, ExecutablePath, CreationDate FROM Win32_Process WHERE ProcessId={pid}");
            foreach (ManagementObject o in q.Get())
                using (o)
                    return new ProcessInfo(pid, Convert.ToInt32(o["ParentProcessId"], CultureInfo.InvariantCulture), o["Name"] as string ?? "",
                        o["ExecutablePath"] as string, WmiTime(o["CreationDate"]));
        }
        catch (ManagementException) { }
        catch (System.Runtime.InteropServices.COMException) { }
        return null;
    }

    /// <summary>
    /// The processes whose gufo.exe lives in this folder. One whose path can't be read is
    /// included, since it might be holding files in the folder.
    /// </summary>
    public static List<GufoProcess> InFolder(IEnumerable<GufoProcess> processes, string folder)
    {
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return processes.Where(p => p.IsGufo).Where(p => p.ExePath is null ||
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
