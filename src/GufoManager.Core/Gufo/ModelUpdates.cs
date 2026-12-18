using GufoManager.Core.Util;

namespace GufoManager.Core.Gufo;

/// <summary>
/// An installed model for which Gufo now pins newer files (0.29.0): the parts that changed, the parts it adds, and
/// about how much `gufo model update` downloads.
/// </summary>
public sealed record ModelUpdate(CatalogModel Model, IReadOnlyList<string> Changed, IReadOnlyList<string> Added, long DownloadBytes)
{
    public string Id => Model.Id;

    /// <summary>"newer weights, separate MTP file and image input; adds speed-up model (DFlash2)".</summary>
    public string What
    {
        get
        {
            var parts = new List<string>();
            if (Changed.Count > 0) parts.Add("newer " + ModelUpdates.Join(Changed.Select(ModelUpdates.Part)));
            if (Added.Count > 0) parts.Add("adds " + ModelUpdates.Join(Added.Select(ModelUpdates.Part)));
            return parts.Count == 0 ? "newer files" : string.Join("; ", parts);
        }
    }

    /// <summary>"Gufo pins newer files for qwen4-35b-a3b-q4: newer weights...; adds ... (up to 39.4 GB to download)."</summary>
    public string Text => $"Gufo pins newer files for {Id}: {What}" + (DownloadBytes > 0 ? $" (up to {Format.Size(DownloadBytes)} to download)." : ".");

    /// <summary>For a row that already says "Update available" (0.31.1): "Newer weights...; adds ... · up to 39.4 GB".</summary>
    public string Summary
    {
        get
        {
            var w = What;
            w = char.ToUpperInvariant(w[0]) + w[1..];
            return DownloadBytes > 0 ? $"{w}  ·  up to {Format.Size(DownloadBytes)}" : w;
        }
    }

    /// <summary>What Gufo pins now, so the same update is announced once and a later one again.</summary>
    public string Key => Id + "|" + string.Join(",", Model.Components.OrderBy(c => c.Role, StringComparer.Ordinal).Select(c => c.Role + "=" + c.Source));
}

/// <summary>A note on a server's card: one line, a shorter form for small cards, its button, and the details for a tooltip.</summary>
public sealed record ModelNotice(string Text, string Brief, string Action, string ModelId, bool IsUpdate, string Detail = "");

public static class ModelUpdates
{
    /// <summary>
    /// Installed models with newer pinned files that still fit this GPU (gpuTotal 0: size unknown, all count). A model
    /// counts when Gufo says "update available" or when installed.json is behind the catalog's pinned sources.
    /// </summary>
    public static IReadOnlyList<ModelUpdate> Find(ModelCatalog? catalog, InstalledManifest? manifest, long gpuTotal)
    {
        var list = new List<ModelUpdate>();
        if (catalog is null) return list;
        foreach (var m in catalog.Models)
        {
            if (!m.IsInstalled) continue;
            var changed = ModelParts.Outdated(m, manifest?.Find(m.Id));
            if (!m.HasUpdate && changed.Count == 0) continue;
            if (ModelBrowse.CantRun(m.DefaultBytes, gpuTotal, m.StreamsExperts)) continue;
            var added = m.Components
                .Where(c => !c.Installed && !c.Install.Equals("optional", StringComparison.OrdinalIgnoreCase) && !changed.Contains(c.Role))
                .Select(c => c.Role).ToList();
            var bytes = m.Components.Where(c => changed.Contains(c.Role) || added.Contains(c.Role)).Sum(c => c.Bytes);
            list.Add(new ModelUpdate(m, changed, added, bytes));
        }
        return list;
    }

    /// <summary>A part's name inside a sentence: "weights", "separate MTP file", "DFlash2 draft model".</summary>
    internal static string Part(string role)
    {
        if (role.Equals("weights", StringComparison.OrdinalIgnoreCase)) return "weights";
        var d = ModelParts.Describe(role);
        return d.Length > 1 && char.IsUpper(d[0]) && char.IsLower(d[1]) ? char.ToLowerInvariant(d[0]) + d[1..] : d;
    }

    /// <summary>
    /// What a server's model card should say (0.29.0): Gufo pins newer files for its model, or it runs an experimental
    /// model that Gufo's catalog now has its own build of. Null when there's nothing to say.
    /// </summary>
    public static ModelNotice? NoticeFor(string model, IReadOnlyList<ModelUpdate> updates, ModelCatalog? catalog)
    {
        var id = model.Trim();
        if (updates.FirstOrDefault(u => u.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is { } u)
            return new ModelNotice(
                "Newer files for this model" + (u.DownloadBytes > 0 ? $", up to {Format.Size(u.DownloadBytes)} to download" : ""),
                "Newer model files available", "Update...", u.Id, IsUpdate: true, Detail: u.Text);
        if (Models.RetiredDownloads.ForFileName(id) is { } x && x.OfficialIn(catalog) is { } o)
            return new ModelNotice(
                "Gufo now has its own build of this model",
                "Gufo now has its own build", "Show it", o.Id, IsUpdate: false,
                Detail: $"Gufo's catalog has {o.Id} ({Format.Size(o.DefaultBytes)}" + (o.IsInstalled ? ", installed" : "") +
                        "). This experimental copy is no longer offered; it still runs as it is.");
        return null;
    }

    internal static string Join(IEnumerable<string> items)
    {
        var l = items.ToList();
        return l.Count switch { 0 => "", 1 => l[0], _ => string.Join(", ", l.Take(l.Count - 1)) + " and " + l[^1] };
    }
}
