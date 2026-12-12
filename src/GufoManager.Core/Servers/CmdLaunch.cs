namespace GufoManager.Core.Servers;

/// <summary>
/// The one cmd.exe line that starts gufo with its output appended to a log (0.34.1: shared by Gufo Manager's own
/// servers and by restarting servers other apps started, which built it separately).
/// </summary>
public static class CmdLaunch
{
    /// <summary>Characters cmd.exe acts on in an unquoted argument.</summary>
    public static readonly char[] Unsafe = { '&', '|', '<', '>', '^', '%', '\r', '\n' };

    /// <summary>In a quoted path cmd.exe still expands %...% and a quote ends the quoting.</summary>
    private static readonly char[] UnsafeInPath = { '%', '"', '\r', '\n' };

    public static bool SafeArgument(string a) => a.IndexOfAny(Unsafe) < 0;

    public static bool SafePath(string path) => path.IndexOfAny(UnsafeInPath) < 0;

    /// <summary>cmd.exe's arguments, or null when the arguments, gufo.exe's path or the log's path can't be passed safely.</summary>
    public static string? Arguments(string gufoExe, string joinedArgs, string log) =>
        SafeArgument(joinedArgs) && SafePath(gufoExe) && SafePath(log)
            ? $"/d /s /c \"{ServerArgs.Quote(gufoExe)} {joinedArgs} < nul >> {ServerArgs.Quote(log)} 2>&1\""
            : null;
}
