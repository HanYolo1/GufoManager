namespace GufoManager.Core.Servers;

/// <summary>
/// The one cmd.exe line that starts gufo with its output appended to a log (0.34.1: shared by Gufo Manager's own
/// servers and by restarting servers other apps started, which built it separately).
/// </summary>
public static class CmdLaunch
{
    /// <summary>Characters cmd.exe acts on outside quotes. <see cref="ServerArgs.Quote"/> quotes any argument that has one.</summary>
    public static readonly char[] Unsafe = { '&', '|', '<', '>', '^', '%', '\r', '\n' };

    /// <summary>
    /// What cmd.exe can't take even inside quotes: it still expands %...%, a quote ends the quoting, and a line break
    /// ends the command. Everything else (a user name like "R&amp;D", "D:\Models &amp; Data") is passed quoted.
    /// </summary>
    private static readonly char[] UnsafeInQuotes = { '%', '"', '\r', '\n' };

    /// <summary>One argument Gufo Manager builds; it's quoted as needed, so only % " and line breaks are refused.</summary>
    public static bool SafeArgument(string a) => a.IndexOfAny(UnsafeInQuotes) < 0;

    public static bool SafePath(string path) => path.IndexOfAny(UnsafeInQuotes) < 0;

    /// <summary>
    /// An already-joined argument line (such as another app's): no %, no line breaks, and cmd's special characters
    /// only inside quotes. A quote toggles cmd's quoting (a backslash doesn't escape it for cmd).
    /// </summary>
    public static bool SafeJoined(string joined)
    {
        bool quoted = false;
        foreach (var ch in joined)
        {
            if (ch is '%' or '\r' or '\n') return false;
            if (ch == '"') { quoted = !quoted; continue; }
            if (!quoted && ch is '&' or '|' or '<' or '>' or '^') return false;
        }
        return !quoted;
    }

    /// <summary>cmd.exe's arguments, or null when the arguments, gufo.exe's path or the log's path can't be passed safely.</summary>
    public static string? Arguments(string gufoExe, string joinedArgs, string log) =>
        SafeJoined(joinedArgs) && SafePath(gufoExe) && SafePath(log)
            ? $"/d /s /c \"{ServerArgs.Quote(gufoExe)} {joinedArgs} < nul >> {ServerArgs.Quote(log)} 2>&1\""
            : null;
}
