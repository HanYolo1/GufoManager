namespace GufoManager.Core.Util;

/// <summary>For the Models page: searching the catalog, task states on a row, and short labels.</summary>
public static class ModelBrowse
{
    public const string AllKinds = "All types";

    /// <summary>
    /// Whether a catalog model matches the search box (every word must appear in its id, description or type)
    /// and the type filter (<see cref="AllKinds"/> or empty for any type).
    /// </summary>
    public static bool Matches(string id, string description, string kind, string? search, string? kindFilter)
    {
        if (!string.IsNullOrEmpty(kindFilter) && kindFilter != AllKinds && !kind.Equals(kindFilter, StringComparison.OrdinalIgnoreCase))
            return false;
        var words = (search ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var text = $"{id} {description} {kind}";
        return words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A row status Gufo Manager sets while a task runs for that model (queued, downloading, checking).</summary>
    public static bool IsTask(string status) =>
        status is "queued" or "working on it..." ||
        status.StartsWith("downloading", StringComparison.OrdinalIgnoreCase) ||
        status.StartsWith("checking files", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A warning for a download that can't run on this GPU at all (bigger than its memory); null otherwise or when
    /// unknown. 0.60.2: a model Gufo streams from the SSD still runs, more slowly: it says so instead.
    /// </summary>
    public static string? TooBig(long bytes, long gpuTotal, bool streams = false) =>
        gpuTotal <= 0 || bytes <= gpuTotal ? null
        : streams ? $"Bigger than this GPU's {MemoryPlan.Gb(gpuTotal)}: Gufo streams it from the SSD, so it runs, more slowly"
        : $"Bigger than this GPU's {MemoryPlan.Gb(gpuTotal)}";

    /// <summary>0.60.2: a model too big for the GPU that won't run (a streamed one runs), so updates to it aren't offered.</summary>
    public static bool CantRun(long bytes, long gpuTotal, bool streams) => !streams && TooBig(bytes, gpuTotal) is not null;

    /// <summary>"Used by Text model, Embeddings": the servers set up to run this model, or "" for none.</summary>
    public static string UsedBy(IEnumerable<(string Name, string Model)> servers, string id)
    {
        var names = servers.Where(s => s.Model.Trim().Equals(id, StringComparison.OrdinalIgnoreCase)).Select(s => s.Name).Distinct().ToList();
        return names.Count == 0 ? "" : "Used by " + string.Join(", ", names);
    }
}
