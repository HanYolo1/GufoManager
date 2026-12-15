using GufoManager.Core.Servers;

namespace GufoManager.Core.Models;

/// <summary>
/// A model that older versions offered as an "Experimental" (tested) download, before Gufo's catalog had its own
/// build. The download list is gone (0.55.0); what's left is enough to recognise the files on disk: to name them on a
/// server card, point at Gufo's own build, and offer the files in "Free up disk space". The files still run as a GGUF
/// file of your own.
/// </summary>
public sealed record RetiredDownload(string Id, string Name, string Folder, IReadOnlyList<string> FileNames, string SupersededBy, string TestedWith)
{
    /// <summary>Gufo's own build of the same model, when this Gufo's catalog has it.</summary>
    public Gufo.CatalogModel? OfficialIn(Gufo.ModelCatalog? catalog) => catalog?.Find(SupersededBy);

    /// <summary>Where the download put it: a folder of its own in the GGUF folder.</summary>
    public string Dir(string ggufDir) => Path.Combine(ggufDir, Folder);
}

public static class RetiredDownloads
{
    /// <summary>The one model the Experimental list ever had; Gufo 0.41.0's catalog has it as qwen4-35b-a3b-q8.</summary>
    public static IReadOnlyList<RetiredDownload> All { get; } = new[]
    {
        new RetiredDownload("qwen4-35b-a3b-q8_0", "Qwen4 35B-A3B Q8_0", "Qwen4-35B-A3B-Q8_0",
            new[] { "Qwen4-35B-A3B-Q8_0-00001-of-00002.gguf", "Qwen4-35B-A3B-Q8_0-00002-of-00002.gguf" },
            "qwen4-35b-a3b-q8", "0.41.0"),
    };

    /// <summary>The retired download a GGUF path is one of the files of, by file name wherever it is.</summary>
    public static RetiredDownload? ForFileName(string model, IEnumerable<RetiredDownload>? list = null)
    {
        if (!ServerArgs.IsGgufPath(model)) return null;
        var name = Path.GetFileName(model.Trim());
        return (list ?? All).FirstOrDefault(m => m.FileNames.Any(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Whether any of its files (or unfinished ".part" files) are still in the GGUF folder.</summary>
    public static bool OnDisk(RetiredDownload m, string ggufDir) =>
        m.FileNames.Any(f => File.Exists(Path.Combine(m.Dir(ggufDir), f)) || File.Exists(Path.Combine(m.Dir(ggufDir), f + ".part")));
}
