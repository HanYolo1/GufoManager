namespace GufoManager.Core.Util;

/// <summary>
/// Keeps server logs from growing without end. A running server's log is held open by the
/// process writing it, so logs roll over when a server starts: a log over the limit becomes
/// name.1.log (older ones move to .2, .3) and the server writes a fresh one.
/// </summary>
public static class LogRotation
{
    public const long DefaultMaxBytes = 50L * 1024 * 1024;
    public const int DefaultKeep = 3;

    /// <summary>Rolls the log over if it is larger than maxBytes. Returns true if it did.</summary>
    public static bool RollIfLarge(string log, long maxBytes = DefaultMaxBytes, int keep = DefaultKeep)
    {
        try
        {
            var fi = new FileInfo(log);
            if (!fi.Exists || fi.Length <= maxBytes) return false;
            string Old(int n) => Path.Combine(fi.DirectoryName!, $"{Path.GetFileNameWithoutExtension(log)}.{n}{fi.Extension}");
            File.Delete(Old(keep));
            for (int n = keep - 1; n >= 1; n--)
                if (File.Exists(Old(n))) File.Move(Old(n), Old(n + 1));
            File.Move(log, Old(1));
            return true;
        }
        catch (IOException) { return false; }          // in use: try again at the next start
        catch (UnauthorizedAccessException) { return false; }
    }
}
