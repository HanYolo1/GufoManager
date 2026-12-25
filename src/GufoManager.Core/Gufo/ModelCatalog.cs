using System.Text.Json;
using System.Text.Json.Serialization;
using GufoManager.Core.Servers;

namespace GufoManager.Core.Gufo;

/// <summary>`gufo model list --json`.</summary>
public sealed class ModelCatalog
{
    public string? Store { get; set; }
    public List<CatalogModel> Models { get; set; } = new();
    public List<JsonElement> Problems { get; set; } = new();

    private static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true };

    public static ModelCatalog? Parse(string json)
    {
        try { return JsonSerializer.Deserialize<ModelCatalog>(json, Opts); }
        catch (JsonException) { return null; }
    }

    public CatalogModel? Find(string id) => Models.FirstOrDefault(m => m.Id == id);
}

public sealed class CatalogModel
{
    public string Id { get; set; } = "";
    public string Extension { get; set; } = "";
    public string Description { get; set; } = "";
    public string Status { get; set; } = "";
    public bool Downloadable { get; set; }
    public string ExtensionStatus { get; set; } = "";
    public string? Provider { get; set; }
    public string? License { get; set; }
    public long DefaultBytes { get; set; }
    public List<CatalogComponent> Components { get; set; } = new();

    /// <summary>
    /// 0.60.2: Gufo runs it even when it's bigger than GPU memory: it keeps the dense weights in memory and streams
    /// the routed experts from the SSD through a cache sized to the free memory (`--stream-experts`, automatic when
    /// the model doesn't fit; DeepSeek V4.1 Flash from Gufo 0.41.0, NemoChonk Nano from 0.45.0). Its file size says nothing
    /// about its GPU use. 0.66.0: which models is read from the installed Gufo's help, so later ones need no update here.
    /// </summary>
    [JsonIgnore] public bool StreamsExperts => StreamingExtensions.Contains(Extension)
        || (Provider is { Length: > 0 } p && ServerArgs.StreamingProviders?.Contains(p, StringComparer.OrdinalIgnoreCase) == true);
    /// <summary>The types known to stream, for before Gufo's help has been read.</summary>
    public static readonly IReadOnlySet<string> StreamingExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "deepseek41flash" };

    /// <summary>
    /// Installed, including when Gufo pins newer files for it ("update available", from Gufo 0.41.0: the old files
    /// are still there and still serve).
    /// A status this version doesn't know (a later Gufo's) counts as installed when Gufo says every required part is
    /// on disk (0.30.0), so a new word never hides a model that serves.
    /// </summary>
    [JsonIgnore] public bool IsInstalled =>
        Status.StartsWith("installed", StringComparison.OrdinalIgnoreCase) || HasUpdate
        || (IsUnknownStatus && Components.Any(c => c.IsRequired) && Components.Where(c => c.IsRequired).All(c => c.Installed));
    /// <summary>Statuses Gufo Manager knows; others are shown in Gufo's own words.</summary>
    public static readonly string[] KnownStatuses = { "installed", "available", "update available" };
    [JsonIgnore] public bool IsUnknownStatus => Status.Length > 0 && !KnownStatuses.Any(k => Status.StartsWith(k, StringComparison.OrdinalIgnoreCase));
    /// <summary>A model type (Gufo extension) Gufo Manager doesn't know, with no server type picked for it yet.</summary>
    [JsonIgnore] public bool IsNewKind => ModelKinds.IsNew(Extension);
    /// <summary>Gufo pins newer files than the installed ones; `gufo model update` moves to them.</summary>
    [JsonIgnore] public bool HasUpdate => Status.Equals("update available", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool NeedsExtension => ExtensionStatus.Equals("not installed", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool CanDownload => Downloadable && !NeedsExtension;
    [JsonIgnore] public string Kind => ModelKinds.Describe(Extension);
    [JsonIgnore] public ServerKind? ServerKind => ModelKinds.ServerKindOf(Extension);

    /// <summary>Parts Gufo installs only when asked (`--component ROLE`), e.g. a separate MTP file.</summary>
    [JsonIgnore] public IEnumerable<CatalogComponent> OptionalComponents =>
        Components.Where(c => c.Install.Equals("optional", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Optional model parts: what to call them and how to install them.</summary>
public static class ModelParts
{
    /// <summary>A readable name for a component role; unknown roles keep their own name ("eagle draft model" when it's one).</summary>
    public static string Describe(string role) => Describe(role, null);

    public static string Describe(string role, string? option) => role.ToLowerInvariant() switch
    {
        "mtp" => "separate MTP file",
        // 0.59.0: plain words first; the technical name in brackets for anyone looking it up
        "dflash" or "dflash2" => "speed-up model (DFlash2)",
        "dspark" => "speed-up model (DSpark)",
        "mmproj" => "Image input",
        _ => ServerArgs.SpeculativeMode(role, option) is not null ? role + " draft model" : role,
    };

    /// <summary>
    /// Installed parts whose files Gufo now pins at a different repository or revision than the
    /// ones installed (catalog source "owner/name@revision" against installed.json), e.g. after a
    /// Gufo update. `gufo model update ID` moves them.
    /// </summary>
    public static List<string> Outdated(CatalogModel catalog, InstalledModel? installed)
    {
        var result = new List<string>();
        if (installed is null) return result;
        foreach (var have in installed.Components)
        {
            var want = catalog.Components.FirstOrDefault(c => c.Role == have.Role);
            if (want is null || string.IsNullOrEmpty(want.Source) || string.IsNullOrEmpty(have.Repo)) continue;
            var at = want.Source.LastIndexOf('@');
            var repo = at > 0 ? want.Source[..at] : want.Source;
            var rev = at > 0 ? want.Source[(at + 1)..] : null;
            bool sameRepo = string.Equals(repo, have.Repo, StringComparison.OrdinalIgnoreCase);
            bool sameRev = rev is null || string.IsNullOrEmpty(have.Revision) || string.Equals(rev, have.Revision, StringComparison.OrdinalIgnoreCase);
            if (!sameRepo || !sameRev) result.Add(have.Role);
        }
        return result;
    }

    /// <summary>`gufo model install ID [--component ROLE]...`</summary>
    public static string[] InstallArgs(string id, IEnumerable<string>? roles = null)
    {
        var a = new List<string> { "model", "install", id };
        foreach (var r in (roles ?? Enumerable.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase)) { a.Add("--component"); a.Add(r); }
        return a.ToArray();
    }

    /// <summary>
    /// Whether one of a model's parts is installed, going by installed.json and the file on disk
    /// (the catalog's own "installed" flag isn't reliable for this).
    /// </summary>
    public static bool IsInstalled(InstalledManifest? manifest, string modelsDir, string id, string role) =>
        manifest?.HasComponent(modelsDir, id, role) == true;
}

public sealed class CatalogComponent
{
    public string Role { get; set; } = "";
    public string Option { get; set; } = "";
    public string Install { get; set; } = "";
    public string Source { get; set; } = "";
    public long Bytes { get; set; }
    public bool Installed { get; set; }
    [JsonIgnore] public bool IsRequired => Install.Equals("required", StringComparison.OrdinalIgnoreCase);
}

/// <summary>What each Gufo extension's models do, and which `gufo serve` subcommand runs them.</summary>
public static class ModelKinds
{
    private static readonly Dictionary<string, (string Label, ServerKind? Kind)> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["qwen4_35b_a3b"] = ("Text (LLM)", Servers.ServerKind.Llm),
        ["qwen"] = ("Text (LLM)", Servers.ServerKind.Llm),
        ["qwen38_flash_next"] = ("Text (LLM)", Servers.ServerKind.Llm),
        ["inkling2"] = ("Text (LLM)", Servers.ServerKind.Llm),
        ["deepseek_v4_flash"] = ("Text (LLM)", Servers.ServerKind.Llm),   // until Gufo 0.40.0
        ["deepseek41flash"] = ("Text (LLM)", Servers.ServerKind.Llm),     // from Gufo 0.41.0
        ["loom"] = ("Text (Loom)", Servers.ServerKind.Llm),
        ["nemochonk_nano"] = ("Text (LLM)", Servers.ServerKind.Llm),     // Gufo 0.44.0: NemoChonk Nano 95B-A7B, reads images too
        ["lfm3"] = ("Small LFM3", null),
        ["diffusion_gemma"] = ("Text (diffusion)", null),
        ["qwen3_asr"] = ("Speech to text", Servers.ServerKind.Asr),
        ["qwen3_tts"] = ("Text to speech", Servers.ServerKind.Tts),
        ["embedding_gemma2"] = ("Embeddings", Servers.ServerKind.Embedding),
        ["qwen3_reranker"] = ("Reranker", Servers.ServerKind.Rerank),
        ["qwen_image_21"] = ("Image", Servers.ServerKind.Image),
        ["minimax_h3"] = ("Video", Servers.ServerKind.Video),
        ["upscale"] = ("Video upscale", null),
        ["yue2"] = ("Music and sound", null),   // Gufo 0.43.0: gufo serve audio-generation; no server here yet
    };

    /// <summary>
    /// Server types the user picked for model types this version doesn't know (0.30.0), by extension; set from
    /// settings at start and when picked.
    /// </summary>
    public static IReadOnlyDictionary<string, ServerKind> Chosen { get; set; } =
        new Dictionary<string, ServerKind>(StringComparer.OrdinalIgnoreCase);

    public static bool IsKnown(string extension) => Map.ContainsKey(extension);
    /// <summary>A model type from a later Gufo, with no server type picked for it yet.</summary>
    public static bool IsNew(string extension) => extension.Length > 0 && !IsKnown(extension) && !Chosen.ContainsKey(extension);

    public static string Describe(string extension) =>
        Map.TryGetValue(extension, out var v) ? v.Label
        : Chosen.TryGetValue(extension, out var k) ? k.DisplayName()
        : extension.Length == 0 ? "" : "New type: " + extension;

    /// <summary>The serve subcommand for an extension's models; null when unknown (and not picked) or not servable.</summary>
    public static ServerKind? ServerKindOf(string extension) =>
        Map.TryGetValue(extension, out var v) ? v.Kind : Chosen.TryGetValue(extension, out var k) ? k : null;
}
