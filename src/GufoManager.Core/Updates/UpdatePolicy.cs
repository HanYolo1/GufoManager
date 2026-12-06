using System.Text.RegularExpressions;
using GufoManager.Core.Gufo;

namespace GufoManager.Core.Updates;

/// <summary>An update the user asked to install later ("tonight"): which release, and not before when.</summary>
public sealed record ScheduledUpdate(string Tag, DateTime NotBefore);

/// <summary>A server option the installed (or new) Gufo doesn't list in its --help.</summary>
public sealed record OptionProblem(string Server, string Option);

/// <summary>
/// Safer updates: pinning a Gufo version, installing later when nothing is running a request, flagging breaking
/// changes that mention options the servers use, and checking the servers' options against Gufo's --help.
/// </summary>
public static partial class UpdatePolicy
{
    /// <summary>The hour "tonight" means (3:00), and how long after it a night install may start.</summary>
    public const int NightHour = 3;

    /// <summary>Whether a newer release is held back because the user pinned the installed version.</summary>
    public static bool HeldBack(string? pinned, GufoRelease? latest) =>
        pinned is { Length: > 0 } && latest?.Version is { } lv && GufoCli.ParseVersionNumber(pinned) is { } pv && lv > pv;

    /// <summary>The next 3:00 after now (today's if it's still before 3:00).</summary>
    public static DateTime NextNight(DateTime now)
    {
        var today = now.Date.AddHours(NightHour);
        return now < today ? today : today.AddDays(1);
    }

    /// <summary>
    /// A scheduled install may run once its time has come and no server is answering a request or has a program
    /// connected; if that never happens it keeps waiting (it runs at the next quiet moment).
    /// </summary>
    public static bool Due(ScheduledUpdate? s, DateTime now, bool anyRequestOpen, bool anyAppConnected) =>
        s is not null && now >= s.NotBefore && !anyRequestOpen && !anyAppConnected;

    /// <summary>"--port", "--model"...: the options a server's arguments use (the value after "=" left out).</summary>
    public static IReadOnlyList<string> UsedOptions(IEnumerable<string> args) =>
        args.Where(a => a.StartsWith("--", StringComparison.Ordinal) && a.Length > 2)
            .Select(a => a.Split('=')[0].ToLowerInvariant()).Distinct().ToList();

    /// <summary>Every long option a `gufo ... --help` text lists.</summary>
    public static HashSet<string> HelpOptions(string help) =>
        OptionRegex().Matches(help).Select(m => m.Value.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);

    /// <summary>The help command for a server's arguments: "serve", its subcommand, then "--help".</summary>
    public static string[] HelpCommandFor(IReadOnlyList<string> args)
    {
        // Arguments look like: serve --port 8080 [--host x] llm --model ...: the words that aren't options or values.
        var words = new List<string>();
        for (int i = 0; i < args.Count && words.Count < 2; i++)
        {
            var a = args[i];
            if (a is "--port" or "--host" or "-p" or "-i") { i++; continue; }   // serve's own options and their values
            if (a.StartsWith("-", StringComparison.Ordinal)) break;            // the subcommand's options start here
            words.Add(a);
        }
        return words.Append("--help").ToArray();
    }

    /// <summary>
    /// Options a server uses that the help doesn't list (--help itself never counts). Help that doesn't even list
    /// --port isn't a real `gufo serve` help (an error, or an old or test build), so nothing is reported from it.
    /// </summary>
    public static IReadOnlyList<string> Unknown(IEnumerable<string> used, IReadOnlySet<string> listed) =>
        !IsServeHelp(listed) ? Array.Empty<string>() : used.Where(o => o != "--help" && !listed.Contains(o)).ToList();

    public static bool IsServeHelp(IReadOnlySet<string> listed) => listed.Contains("--port");

    /// <summary>Breaking-change lines that mention an option the servers use ("--ctx-size" or "ctx-size").</summary>
    public static IReadOnlyList<string> BreakingHits(IEnumerable<string> breaking, IEnumerable<string> usedOptions)
    {
        // A one-word option ("model", "port") only counts with its dashes: as a plain word it's ordinary English.
        var opts = usedOptions.Select(o => o.TrimStart('-')).Where(o => o.Length > 2).ToList();
        return breaking.Where(line => opts.Any(o => Regex.IsMatch(line,
            $@"(?<![\w-]){(o.Contains('-') ? "(--)?" : "--")}{Regex.Escape(o)}(?![\w-])", RegexOptions.IgnoreCase))).ToList();
    }

    /// <summary>"Text server: --foo, --bar" lines for the option check.</summary>
    public static string Describe(IEnumerable<OptionProblem> problems) =>
        string.Join("\n", problems.GroupBy(p => p.Server).Select(g => $"{g.Key}: {string.Join(", ", g.Select(p => p.Option))}"));

    [GeneratedRegex(@"(?<![\w-])--[a-z0-9][a-z0-9-]*", RegexOptions.IgnoreCase)]
    private static partial Regex OptionRegex();
}
