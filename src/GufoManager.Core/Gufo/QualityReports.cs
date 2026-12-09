namespace GufoManager.Core.Gufo;

/// <summary>
/// Gufo's principle "quality before speed": every model it ships has a quality report comparing it with an
/// independent reference (docs/internal/models/&lt;model&gt;/QUALITY.md, linked from each model page). These
/// are the reports checked to exist on 6 Dec 2026 (all 13 answered), keyed by the built-in extension that
/// serves the model. A model with no entry, or from a community extension, gets no link: none is invented.
/// </summary>
public static class QualityReports
{
    public const string Base = "https://github.com/gufo-org/gufo/blob/main/docs/internal/models/";

    /// <summary>What Gufo's quality reports don't cover: a GGUF file picked by hand, or options typed in "Extra options".</summary>
    public const string NotChecked = "not checked by Gufo's quality reports";

    /// <summary>For defaults that came from our own measurement, kept apart from Gufo's recommendations.</summary>
    public const string MeasuredHere = "measured on this machine";

    private static readonly Dictionary<string, string> Folders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["deepseek_v4_flash"] = "deepseek-v4-flash",
        ["deepseek41flash"] = "deepseek-v4.1-flash",
        ["embedding_gemma2"] = "embeddinggemma-2",
        ["inkling2"] = "inkling-2-mini",
        ["minimax_h3"] = "minimax-h3",
        ["qwen"] = "qwen3.8-27b",
        ["qwen38_flash_next"] = "qwen3.8-flash-next",
        ["qwen3_asr"] = "qwen3-asr",
        ["qwen3_reranker"] = "qwen3-reranker-0.6b",
        ["qwen3_tts"] = "qwen3-tts",
        ["qwen4_35b_a3b"] = "qwen4-35b-a3b",
        ["qwen_image_21"] = "qwen-image-2.1",
        ["loom"] = "loom",
    };

    /// <summary>The quality report for a catalog model, or null when Gufo publishes none we know of.</summary>
    public static string? Url(string? extension, string? extensionStatus) =>
        extension is { Length: > 0 } e && Folders.TryGetValue(e, out var folder)
        && (string.IsNullOrEmpty(extensionStatus) || extensionStatus.Equals("built-in", StringComparison.OrdinalIgnoreCase))
            ? Base + folder + "/QUALITY.md"
            : null;

    public static string? Url(CatalogModel? m) => m is null ? null : Url(m.Extension, m.ExtensionStatus);
}
