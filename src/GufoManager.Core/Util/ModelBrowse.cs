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
        gpuTotal <= 0 || bytes <= gpuTotal || streams ? null : $"Bigger than this GPU's {MemoryPlan.Gb(gpuTotal)}";

    /// <summary>
    /// 0.60.3: for a model Gufo streams from the SSD that's bigger than the GPU, the tooltip of its short
    /// "Streams from the SSD" note (a quiet line, not a warning: it runs); null otherwise.
    /// </summary>
    public static string? StreamsNote(long bytes, long gpuTotal, bool streams) =>
        !streams || gpuTotal <= 0 || bytes <= gpuTotal ? null
        : $"Bigger than this GPU's {MemoryPlan.Gb(gpuTotal)}. Gufo keeps the model's dense part in GPU memory and streams " +
          "its experts from the SSD as they're needed, so it runs, more slowly than a model that fits. A fast SSD helps.";

    /// <summary>0.60.2: a model too big for the GPU that won't run (a streamed one runs), so updates to it aren't offered.</summary>
    public static bool CantRun(long bytes, long gpuTotal, bool streams) => !streams && TooBig(bytes, gpuTotal) is not null;

    /// <summary>"Used by Text model, Embeddings": the servers set up to run this model, or "" for none.</summary>
    /// <summary>Redesign: "In profiles: Coding, Voice chat": the profiles that run any setup of the model ("" for none).</summary>
    public static string InProfiles(Settings.AppSettings s, Func<Servers.ServerProfile, bool> ofModel)
    {
        var ids = s.Servers.Where(ofModel).Select(p => p.Id).ToHashSet();
        var names = s.Profiles.Where(t => t.Servers.Any(ids.Contains)).Select(t => t.Name).ToList();
        return names.Count == 0 ? "" : (names.Count == 1 ? "In profile: " : "In profiles: ") + string.Join(", ", names);
    }
}
