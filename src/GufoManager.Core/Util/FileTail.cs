using System.Text;

namespace GufoManager.Core.Util;

public static class FileTail
{
    /// <summary>Reads the end of a file another process is still writing.</summary>
    public static string Read(string path, int maxBytes = 64 * 1024)
    {
        if (!File.Exists(path)) return "";
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length > maxBytes)
            {
                fs.Seek(-maxBytes, SeekOrigin.End);
                // Skip the partial first line.
                int b;
                while ((b = fs.ReadByte()) != -1 && b != '\n') { }
            }
            using var r = new StreamReader(fs, Encoding.UTF8);
            return r.ReadToEnd();
        }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
    }
}
