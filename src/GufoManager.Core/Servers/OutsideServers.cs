using System.Diagnostics;
using GufoManager.Core.Gufo;
using GufoManager.Core.Settings;

namespace GufoManager.Core.Servers;

/// <summary>A `gufo serve` running from the Gufo folder that isn't one of Gufo Manager's servers (another app or a terminal started it).</summary>
public sealed record OutsideServer(int Pid, int ParentPid, int Port, ServerKind Kind, string? Model, string CommandLine)
{
    /// <summary>The arguments after gufo.exe, as given (e.g. "serve tts --port 8082 --model qwen3-tts").</summary>
    public string Arguments => OutsideServers.ArgumentsOf(CommandLine);

    public string Describe() => $"{Kind.ToString().ToLowerInvariant()} on port {Port}{(Model is null ? "" : " (" + Model + ")")}";
}

/// <summary>
/// Servers started outside Gufo Manager. A Gufo update or rollback has to stop every gufo process in
/// the Gufo folder (Windows can't replace files in use); these are started again afterwards with the
/// same arguments, so the apps that rely on them keep working.
/// </summary>
public static class OutsideServers
{
    /// <summary>Running `gufo serve` processes whose port isn't one of the profiles'.</summary>
    public static List<OutsideServer> Find(IEnumerable<GufoProcess> processes, IEnumerable<ServerProfile> profiles)
    {
        var ports = profiles.Select(p => p.Port).ToHashSet();
        var list = new List<OutsideServer>();
        foreach (var p in processes)
        {
            if (!p.CanRead || ServerArgs.ParseServe(p.CommandLine) is not { } info || ports.Contains(info.Port)) continue;
            list.Add(new OutsideServer(p.Pid, p.ParentPid, info.Port, info.Kind, info.Model, p.CommandLine));
        }
        return list.OrderBy(o => o.Port).ToList();
    }

    /// <summary>The command line without the program: what follows gufo.exe, quoted or not.</summary>
    public static string ArgumentsOf(string commandLine)
    {
        var s = commandLine.TrimStart();
        int end;
        if (s.StartsWith('"')) { end = s.IndexOf('"', 1); end = end < 0 ? s.Length : end + 1; }
        else
        {
            var exe = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            end = exe >= 0 ? exe + 4 : s.IndexOf(' ') is var sp and >= 0 ? sp : s.Length;
        }
        return s[end..].Trim();
    }

    public static string LogFileFor(AppSettings s, OutsideServer o) => Path.Combine(s.LogDir, $"outside-{o.Port}.log");

    /// <summary>
    /// The cmd.exe arguments that start the server again from this Gufo folder, logging to
    /// <see cref="LogFileFor"/> (where its own output went can't be read). Null when an argument
    /// holds characters cmd.exe would treat specially.
    /// </summary>
    public static string? RestartCommand(AppSettings s, OutsideServer o)
    {
        var args = o.Arguments;
        if (args.IndexOfAny(new[] { '&', '|', '<', '>', '^', '%', '\r', '\n' }) >= 0) return null;
        return $"/d /s /c \"{ServerArgs.Quote(s.GufoExe)} {args} < nul >> {ServerArgs.Quote(LogFileFor(s, o))} 2>&1\"";
    }

    /// <summary>Starts it again; returns an error message, or null on success.</summary>
    public static string? Restart(AppSettings s, OutsideServer o)
    {
        if (!File.Exists(s.GufoExe)) return $"gufo.exe isn't at {s.GufoExe}";
        if (ServerManager.PortInUse(o.Port)) return $"port {o.Port} is in use again";
        var cmd = RestartCommand(s, o);
        if (cmd is null) return $"its options can't be passed safely; start it again yourself: gufo {o.Arguments}";
        var log = LogFileFor(s, o);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.AppendAllText(log, $"\r\n==== {DateTime.Now:yyyy-MM-dd HH:mm:ss}  restarted by Gufo Manager after a Gufo update: gufo {o.Arguments}\r\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"couldn't write its log {log}: {Util.ErrorHints.Explain(e)}"; }
        var psi = new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe", cmd)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = s.GufoDir,
        };
        GufoCli.ApplyEnvironment(psi.Environment, s);
        try { using var proc = Process.Start(psi); return proc is null ? "couldn't start cmd.exe" : null; }
        catch (Exception e) { return Util.ErrorHints.Explain(e); }
    }

    /// <summary>The warning for the update / rollback confirmation, or null when there are none.</summary>
    public static string? Warning(IReadOnlyList<OutsideServer> outside, AppSettings s)
    {
        if (outside.Count == 0) return null;
        return $"This also stops {outside.Count} server{(outside.Count == 1 ? "" : "s")} started by other apps:\n   " +
               string.Join("\n   ", outside.Select(o => o.Describe())) +
               $"\nGufo Manager starts {(outside.Count == 1 ? "it" : "them")} again afterwards with the same options; " +
               $"their output then goes to {Path.Combine(s.LogDir, "outside-<port>.log")}.";
    }

    /// <summary>
    /// The newest non-empty log in the log folder that is probably this server's: outside-&lt;port&gt;.log
    /// (after a restart by Gufo Manager), &lt;id or kind&gt;.err.log or &lt;id or kind&gt;.log. Null when none is found.
    /// </summary>
    public static string? FindLog(string logDir, int port, ServerKind kind, string? id = null)
    {
        var k = kind.ToString().ToLowerInvariant();
        var names = new List<string> { $"outside-{port}.log" };
        if (id is not null) names.AddRange(new[] { $"{id}.log", $"{id}.err.log" });
        names.AddRange(new[] { $"{k}.err.log", $"{k}.log", $"{k}-{port}.log", $"{port}.log" });
        return names.Select(n => new FileInfo(Path.Combine(logDir, n)))
            .Where(f => f.Exists && f.Length > 0)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault()?.FullName;
    }

    /// <summary>
    /// A Gufo Manager server with the same kind, port, model and other options as this one, so it can be
    /// managed (started, stopped, restarted after updates) like the text server. Options other than
    /// --port and --model go under Extra options.
    /// </summary>
    public static ServerProfile ToProfile(OutsideServer o, IEnumerable<ServerProfile> existing)
    {
        var args = ServerArgs.Split(o.Arguments);
        var rest = new List<string>();
        for (int i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (i == 0 && a.Equals("serve", StringComparison.OrdinalIgnoreCase)) continue;
            if (a.Equals(o.Kind.Subcommand(), StringComparison.OrdinalIgnoreCase) && !rest.Any()) continue;
            if ((a.Equals("--port", StringComparison.OrdinalIgnoreCase) || a.Equals("--model", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Count) { i++; continue; }
            if (a.StartsWith("--port=", StringComparison.OrdinalIgnoreCase) || a.StartsWith("--model=", StringComparison.OrdinalIgnoreCase)) continue;
            rest.Add(a);
        }
        var kind = o.Kind.ToString().ToLowerInvariant();
        var id = kind;
        for (int n = 2; existing.Any(p => p.Id == id); n++) id = $"{kind}-{n}";
        return new ServerProfile
        {
            Id = id,
            Name = o.Kind.DisplayName(),
            Kind = o.Kind,
            Port = o.Port,
            Model = o.Model ?? "",
            ExtraArgs = ServerArgs.Join(rest),
        };
    }}
