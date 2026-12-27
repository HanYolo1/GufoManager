using System.Collections.Concurrent;
using System.IO;
using GufoManager.Core.Gufo;
using GufoManager.Core.Models;
using GufoManager.Core.Servers;

namespace GufoManager.App.Services;

/// <summary>Model files' headers, read once while the file is unchanged.</summary>
public static class ModelHeaders
{
    private static readonly ConcurrentDictionary<string, (DateTime Stamp, GgufInfo? Info)> Read = new(StringComparer.OrdinalIgnoreCase);

    private static (string Dir, DateTime Stamp, InstalledManifest? List) _manifest;
    private static InstalledManifest? Manifest(string dir)
    {
        var stamp = File.GetLastWriteTimeUtc(Path.Combine(dir, "installed.json"));
        var m = _manifest;
        if (m.Dir != dir || m.Stamp != stamp || m.List is null) _manifest = m = (dir, stamp, InstalledManifest.Load(dir));
        return m.List;
    }

    /// <summary>The header of a model (an installed id or a GGUF path), or null when there's no readable file.</summary>
    public static GgufInfo? For(string model, string modelsDir)
    {
        try
        {
            var path = ServerArgs.IsGgufPath(model) ? model : Manifest(modelsDir)?.WeightsPath(modelsDir, model);
            if (path is null || !File.Exists(path)) return null;
            var stamp = File.GetLastWriteTimeUtc(path);
            if (Read.TryGetValue(path, out var h) && h.Stamp == stamp) return h.Info;
            GgufInfo? info = null;
            try { info = GgufHeader.Read(path); } catch (InvalidDataException) { }
            Read[path] = (stamp, info);
            return info;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }
}
