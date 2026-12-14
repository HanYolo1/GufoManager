namespace GufoManager.Core.Servers;

/// <summary>What Gufo Manager can do about a stop, offered as a button on the server card.</summary>
public enum StopFix { None, CheckFiles }

/// <summary>Why a server stopped, in plain words, and what to try.</summary>
/// <param name="Cause">"The GPU ran out of memory."</param>
/// <param name="Fix">What to try, or "".</param>
/// <param name="Evidence">The log line it was read from ("" when the log said nothing).</param>
/// <param name="Guide">0.52.0: the guide section that explains it (a heading's anchor in docs/guide.md).</param>
public sealed record StopReason(string Cause, string Fix, StopFix Action, string Evidence, string Guide = StopReasons.GuideOther);

/// <summary>
/// Reads the end of a server's log after it stopped by itself and names the cause. The patterns are messages and
/// events Gufo 0.41.0 writes (from its log format and the strings in gufo.exe); anything else falls back to the last
/// error line, and a log with nothing after the start to a plain "it ended without a reason".
/// Only the lines after Gufo Manager's last "==== " start header count, so an older run's error isn't blamed.
/// </summary>
public static class StopReasons
{
    private sealed record Rule(string[] Needles, string Cause, string Fix, StopFix Action, string Guide);

    // 0.52.0: the guide's sections for each cause (headings under "Why a server stopped").
    public const string GuidePort = "its-port-is-in-use";
    public const string GuideOption = "gufo-didnt-accept-an-option";
    public const string GuideTemplate = "gufo-doesnt-run-this-file";
    public const string GuideFiles = "its-model-is-missing-or-damaged";
    public const string GuideDriver = "the-graphics-driver-reset-the-gpu";
    public const string GuideMemory = "the-gpu-ran-out-of-memory";
    public const string GuideInternal = "gufo-stopped-with-an-internal-error";
    public const string GuideShutdown = "something-asked-it-to-shut-down";
    public const string GuideOther = "it-ended-without-a-reason";

    /// <summary>Every section a stop reason can link to.</summary>
    public static readonly IReadOnlyList<string> GuideSections =
        new[] { GuidePort, GuideOption, GuideTemplate, GuideFiles, GuideDriver, GuideMemory, GuideInternal, GuideShutdown, GuideOther };

    /// <summary>
    /// The git ref the guide is read from: the release tag the app was built from ("v0.55.0"), so the guide matches
    /// the installed version and later renames don't break old installs; "main" for local builds (set at start).
    /// </summary>
    public static string GuideRef { get; set; } = "main";

    /// <summary>The guide's address for a section (the guide on GitHub; it opens in the browser).</summary>
    public static string GuideUrl(string section) => $"https://github.com/{Updates.AppUpdate.Repo}/blob/{GuideRef}/docs/guide.md#{section}";

    // First match wins, so the most specific causes come first.
    private static readonly Rule[] Rules =
    {
        new(new[] { "address in use", "address already in use", "only one usage of each socket address" },
            "Another program is using its port.",
            "Change the port in this server's settings, or stop the program that holds it.", StopFix.None, GuidePort),
        new(new[] { "unexpected argument", "unrecognized subcommand", "invalid value '", "unknown option" },
            "Gufo didn't accept one of its options.",
            "Check \"Extra options\" in this server's settings: an option may be misspelled or not exist in this Gufo version.", StopFix.None, GuideOption),
        // 0.41.0: Gufo runs some model families (Qwen3.8) only with a chat template it knows; fine-tunes often change it.
        new(new[] { "chat template sha-256 is not a recognized pinned version" },
            "Gufo doesn't run this file: its built-in chat template isn't one Gufo knows (fine-tunes often change it).",
            "Run it on llama.cpp instead: choose the engine on its card in Models > Bring your own model (Settings > Other engines adds one).", StopFix.None, GuideTemplate),
        new(new[] { "is not installed; run gufo model install", "is neither installed nor offered by an extension" },
            "Its model isn't installed.",
            "Download the model on the Models page, or choose another one in this server's settings.", StopFix.None, GuideFiles),
        new(new[] { "sha-256 mismatch", "failed to open gguf", "failed to open or map file", "failed to open mtp model",
                    "failed to open dflash gguf", "failed to open dspark model" },
            "Gufo couldn't read the model's files: one may be missing or damaged.",
            "Check the model's files; Gufo Manager downloads a damaged part again.", StopFix.CheckFiles, GuideFiles),
        new(new[] { "event=device_lost", "device lost", "hiperrorlaunchfailure", "hiperrorillegaladdress" },
            "The graphics driver reset the GPU while it was working.",
            "Start it again. If it keeps happening, update the AMD graphics driver, or go back to the one that worked.", StopFix.None, GuideDriver),
        new(new[] { "event=memory_exhausted", "event=staging_exhausted", "hiperroroutofmemory", "out of device memory",
                    "ran out of gpu memory", "insufficient memory", "failed to map model views", "out of memory" },
            "The GPU ran out of memory.",
            "Stop another server, or lower its context or sessions in this server's settings. The GPU memory card below shows what uses it.", StopFix.None, GuideMemory),
        new(new[] { "event=load_failed" },
            "The model didn't load.",
            "The log's last lines say why. Checking the model's files rules out a damaged download.", StopFix.CheckFiles, GuideFiles),
        new(new[] { "panicked at", "fatal internal error", "fatal runtime error" },
            "Gufo itself stopped with an internal error.",
            "Start it again. If it keeps happening, check the Updates page for a newer Gufo.", StopFix.None, GuideInternal),
        new(new[] { "event=shutdown_requested" },
            "Something asked it to shut down.",
            "Another program, or a command typed elsewhere, stopped it. Untick \"Restart it if it stops unexpectedly\" if that's expected.", StopFix.None, GuideShutdown),
    };

    /// <summary>The lines of the last run: after the last "==== " header (all lines if there's none).</summary>
    public static IReadOnlyList<string> LastRun(IReadOnlyList<string> lines)
    {
        for (int i = lines.Count - 1; i >= 0; i--)
            if (lines[i].StartsWith("==== ", StringComparison.Ordinal)) return lines.Skip(i + 1).ToList();
        return lines;
    }

    /// <summary>Why the last run stopped, from the log's lines (oldest first).</summary>
    public static StopReason Explain(IReadOnlyList<string> logLines)
    {
        var run = LastRun(logLines).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        // Search from the end: the line nearest the stop is the best evidence.
        foreach (var rule in Rules)
            for (int i = run.Count - 1; i >= 0; i--)
                if (rule.Needles.Any(n => run[i].Contains(n, StringComparison.OrdinalIgnoreCase)))
                    return new StopReason(rule.Cause, rule.Fix, rule.Action, Shorten(run[i]), rule.Guide);

        var lastError = run.LastOrDefault(l => l.Contains("[ERROR]", StringComparison.Ordinal) || l.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)
                                               || l.StartsWith("error:", StringComparison.Ordinal));
        if (lastError is not null)
            return new StopReason("Gufo logged an error before it stopped.", "", StopFix.CheckFiles, Shorten(lastError));
        return new StopReason("It ended without writing a reason to its log.",
            "Windows may have stopped it, for example when the PC was low on memory. Start it again; if it keeps happening, check the PC's free memory.",
            StopFix.CheckFiles, "");
    }

    /// <summary>Why the last run stopped, from the end of its log file (64 KB is plenty for one run's last lines).</summary>
    /// <param name="engine">0.36.0: another engine's name, for a server it ran (null for Gufo).</param>
    public static StopReason ExplainLog(string logFile, string? engine = null)
    {
        var lines = Util.FileTail.Read(logFile, 64 * 1024).Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        return engine is null ? Explain(lines) : ExplainEngine(lines, engine);
    }

    /// <summary>
    /// 0.36.0: why another engine's server stopped. Only the causes that aren't Gufo's own (port, GPU memory, driver
    /// reset) are named; otherwise its log's last line is quoted. Gufo's file check doesn't apply.
    /// </summary>
    public static StopReason ExplainEngine(IReadOnlyList<string> logLines, string engine)
    {
        var run = LastRun(logLines).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        foreach (var rule in Rules.Where(r => r.Cause.StartsWith("Another program", StringComparison.Ordinal)
                                              || r.Cause.StartsWith("The GPU ran out", StringComparison.Ordinal)
                                              || r.Cause.StartsWith("The graphics driver", StringComparison.Ordinal)))
            for (int i = run.Count - 1; i >= 0; i--)
                if (rule.Needles.Any(n => run[i].Contains(n, StringComparison.OrdinalIgnoreCase)))
                    return new StopReason(rule.Cause, rule.Fix.Replace(" or sessions", "", StringComparison.Ordinal), StopFix.None, Shorten(run[i]), rule.Guide);
        var last = run.LastOrDefault(l => l.Contains("error", StringComparison.OrdinalIgnoreCase) || l.Contains("fail", StringComparison.OrdinalIgnoreCase));
        if (last is not null) return new StopReason($"{engine} stopped. Its log's last error: {Shorten(last)}", "", StopFix.None, Shorten(last));
        return run.Count == 0
            ? new StopReason($"{engine} ended without writing to its log.", "Check its command line in Settings > Other engines, and that the program runs on its own.", StopFix.None, "")
            : new StopReason($"{engine} ended without an error in its log.", "It may have been closed, or Windows stopped it (for example when the PC was low on memory).", StopFix.None, "");
    }

    /// <summary>
    /// The last errors and warnings of the current run, newest last, without the warnings Gufo writes for every probe
    /// of an endpoint it doesn't have (404, error_code=not_found).
    /// </summary>
    public static IReadOnlyList<string> RecentErrors(IReadOnlyList<string> logLines, int max = 5) =>
        LastRun(logLines)
            .Where(l => (l.Contains("[ERROR]", StringComparison.Ordinal) || l.Contains("[WARN]", StringComparison.Ordinal) ||
                         l.StartsWith("Error:", StringComparison.OrdinalIgnoreCase) || l.StartsWith("error:", StringComparison.Ordinal))
                        && !l.Contains("error_code=not_found", StringComparison.Ordinal))
            .TakeLast(max)
            .Select(l => l.Length > 300 ? l[..300] + "..." : l)
            .ToList();

    /// <summary>One line for a card or notification: "The GPU ran out of memory. Stop another server, ...".</summary>
    public static string Describe(StopReason r) => r.Fix.Length == 0 ? r.Cause : r.Cause + " " + r.Fix;

    private static string Shorten(string line)
    {
        // Drop the timestamp and level ("2026-12-08 22:31:10 [ERROR] "), keep the message.
        var i = line.IndexOf("] ", StringComparison.Ordinal);
        var s = i >= 0 && i < 40 ? line[(i + 2)..] : line;
        return s.Length > 300 ? s[..300] + "..." : s;
    }
}
