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

    [JsonIgnore] public bool IsInstalled => Status.StartsWith("installed", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool NeedsExtension => ExtensionStatus.Equals("not installed", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool CanDownload => Downloadable && !NeedsExtension;
    [JsonIgnore] public string Kind => ModelKinds.Describe(Extension);
    [JsonIgnore] public ServerKind? ServerKind => ModelKinds.ServerKindOf(Extension);
}

public sealed class CatalogComponent
{
    public string Role { get; set; } = "";
    public string Option { get; set; } = "";
    public string Install { get; set; } = "";
    public string Source { get; set; } = "";
    public long Bytes { get; set; }
    public bool Installed { get; set; }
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
        ["deepseek_v4_flash"] = ("Text (LLM)", Servers.ServerKind.Llm),
        ["loom"] = ("Text (Loom)", Servers.ServerKind.Llm),
        ["lfm3"] = ("Small LFM3", null),
        ["diffusion_gemma"] = ("Text (diffusion)", null),
        ["qwen3_asr"] = ("Speech to text", Servers.ServerKind.Asr),
        ["qwen3_tts"] = ("Text to speech", Servers.ServerKind.Tts),
        ["embedding_gemma2"] = ("Embeddings", Servers.ServerKind.Embedding),
        ["qwen3_reranker"] = ("Reranker", Servers.ServerKind.Rerank),
        ["qwen_image_21"] = ("Image", Servers.ServerKind.Image),
        ["minimax_h3"] = ("Video", Servers.ServerKind.Video),
        ["upscale"] = ("Video upscale", null),
    };

    public static string Describe(string extension) =>
        Map.TryGetValue(extension, out var v) ? v.Label : extension;

    /// <summary>The serve subcommand for an extension's models; null when unknown or not servable.</summary>
    public static ServerKind? ServerKindOf(string extension) =>
        Map.TryGetValue(extension, out var v) ? v.Kind : null;
}
