namespace GufoManager.Core.Util;

/// <summary>
/// Writes a file through a temporary one beside it and a rename, so a crash or power cut mid-write leaves the old file
/// whole instead of half a file (0.34.1: the same way settings.json was already written).
/// </summary>
public static class AtomicFile
{
    public static void WriteAllText(string path, string text)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }
}
