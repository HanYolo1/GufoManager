namespace GufoManager.Core.Util;

/// <summary>A context size choice: a label and its token count (0 = the model's own).</summary>
public sealed record ContextPreset(string Label, int Tokens);

/// <summary>Short, friendly text for model names and context sizes.</summary>
public static class Display
{
    public static readonly IReadOnlyList<ContextPreset> ContextPresets = new[]
    {
        new ContextPreset("Gufo default", 0),
        new ContextPreset("8k", 8192),
        new ContextPreset("32k", 32768),
        new ContextPreset("64k", 65536),
        new ContextPreset("128k", 131072),
        new ContextPreset("256k", 262144),
    };

    /// <summary>
    /// The line beside an on/off option that has a Gufo default: neutral when the user left it to Gufo or chose the
    /// same, and "You turned this on (Gufo's default: off)" when they chose otherwise, so it reads as their choice
    /// rather than a warning.
    /// </summary>
    public static string DefaultNote(bool? choice, bool gufoDefault)
    {
        string Word(bool b) => b ? "on" : "off";
        return choice switch
        {
            null => $"Gufo's default for this model: {Word(gufoDefault)}",
            { } c when c == gufoDefault => $"Same as Gufo's default for this model ({Word(c)})",
            { } c => $"You turned this {Word(c)} (Gufo's default: {Word(gufoDefault)})",
        };
    }

    /// <summary>"128k" for 131072 (k = 1024, as the presets count), "1M" for 1048576, "model's own" for 0.</summary>
    public static string ContextShort(int tokens) =>
        tokens <= 0 ? "model's own"
        : tokens >= 1 << 20 && tokens % (1 << 20) == 0 ? $"{tokens >> 20}M"
        : tokens % 1024 == 0 ? $"{tokens / 1024}k" : $"{tokens / 1024.0:0.#}k";

    /// <summary>
    /// A model's name from its catalog description, which reads "Qwen4 35B-A3B, UD-Q4_K_XL GGUF":
    /// the part before the first comma. Falls back to the id.
    /// </summary>
    public static string ModelName(string id, string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return id;
        var comma = description.IndexOf(", ", StringComparison.Ordinal);
        return (comma > 0 ? description[..comma] : description).Trim();
    }

    /// <summary>The quantization in a description ("UD-Q4_K_XL", "BF16"), or "".</summary>
    public static string ModelQuant(string? description)
    {
        var m = System.Text.RegularExpressions.Regex.Match(ModelVariant(description),
            @"\b(?:UD-)?I?Q\d\w*|\b(?:BF16|F16|F32|FP8)\b");
        return m.Success ? m.Value : "";
    }

    /// <summary>The rest of the description ("UD-Q4_K_XL GGUF"), or "".</summary>
    public static string ModelVariant(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return "";
        var comma = description.IndexOf(", ", StringComparison.Ordinal);
        return comma > 0 ? description[(comma + 2)..].Trim() : "";
    }
}
