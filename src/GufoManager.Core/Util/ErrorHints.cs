namespace GufoManager.Core.Util;

/// <summary>Turns file errors into messages that say what to do about them.</summary>
public static class ErrorHints
{
    public const string ControlledFolderAccess =
        "Windows refused access. If Microsoft Defender's \"Controlled folder access\" is on, it blocks programs it doesn't know " +
        "from changing protected folders: allow Gufo Manager and gufo.exe in Windows Security > Virus & threat protection > " +
        "Ransomware protection > Allow an app through Controlled folder access. Gufo Manager doesn't need administrator rights.";

    public const string Quarantine =
        "If this file was just downloaded, antivirus may have removed or locked it: check Windows Security > Protection history, " +
        "and consider an exclusion for the Gufo and models folders.";

    public static bool IsAccessDenied(Exception e) =>
        e is UnauthorizedAccessException || (e is IOException && (e.HResult & 0xFFFF) == 5);

    /// <summary>The exception's message, plus what is probably behind it.</summary>
    public static string Explain(Exception e)
    {
        if (IsAccessDenied(e) || e.InnerException is { } inner && IsAccessDenied(inner))
            return e.Message + "\n\n" + ControlledFolderAccess;
        if (e is FileNotFoundException)
            return e.Message + "\n\n" + Quarantine;
        return e.Message;
    }
}
