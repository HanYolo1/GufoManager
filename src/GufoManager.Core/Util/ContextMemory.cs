using System.Globalization;
using GufoManager.Core.Models;

namespace GufoManager.Core.Util;

/// <summary>A context and session count, as a server runs with them (0 sessions: Gufo's default).</summary>
public readonly record struct MemoryShape(long Context, int Sessions)
{
    /// <summary>Gufo's default when --sessions isn't given (Gufo 0.40.0 and later).</summary>
    public const int DefaultSessions = 1;
    public int SessionsOrDefault => Sessions > 0 ? Sessions : DefaultSessions;
    /// <summary>Token slots the cache holds: context times sessions.</summary>
    public long Tokens => Math.Max(0, Context) * SessionsOrDefault;
    public string Key => $"{Context.ToString(CultureInfo.InvariantCulture)}x{Sessions.ToString(CultureInfo.InvariantCulture)}";

    public static MemoryShape? Parse(string? key)
    {
        var parts = (key ?? "").Split('x');
        return parts.Length == 2 && long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var c)
               && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) && c >= 0 && s >= 0
            ? new MemoryShape(c, s) : null;
    }
}

/// <summary>What a model needs with one set of settings, and what that comes from.</summary>
/// <param name="Assumed">Measured before the run's shape was saved, so it's taken to have run with these settings.</param>
/// <param name="Ran">The context and sessions of the measured run.</param>
public sealed record SettingsNeed(MemoryShape Shape, long BaseBytes, long PerToken, bool Measured, bool Assumed, MemoryShape? Ran)
{
    public long CacheBytes => PerToken * Shape.Tokens;
    public long Bytes => ContextMemory.Estimate(BaseBytes, PerToken, Shape);
    public MemoryEstimate Estimate => new(Bytes, Measured, Measured
        ? "measured on this PC when it last ran, adjusted for its context and sessions"
        : "its model files plus the cache for its context and sessions");
}

/// <summary>
/// 0.56.0, the context calculator: what a text server's context and sessions cost in GPU memory. The cost per token
/// comes from the model file's header (attention layers x KV heads x key and value width, 16-bit cache); the rest from
/// what the model used when it last ran here, at the context and sessions it ran with. On Qwen4 35B-A3B the header
/// says 22,528 bytes per token; Gufo's load lines on this PC grew by 22,370 per token from 32k x 1 to 128k x 2.
/// </summary>
public static class ContextMemory
{
    /// <summary>GPU memory one token of context takes in one session, from the header; null when it doesn't say.</summary>
    public static long? BytesPerToken(GgufInfo g)
    {
        var arch = g.Architecture;
        if (arch.Length == 0 || g.Layers <= 0) return null;
        long V(string key) => g.Values.TryGetValue($"{arch}.{key}", out var s)
                              && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
        long heads = V("attention.head_count"), kvHeads = V("attention.head_count_kv");
        if (kvHeads <= 0) kvHeads = heads;
        long key = V("attention.key_length"), value = V("attention.value_length");
        if (key <= 0 && heads > 0 && g.EmbeddingLength > 0) key = g.EmbeddingLength / heads;
        if (value <= 0) value = key;
        if (kvHeads <= 0 || key <= 0) return null;
        // Hybrid models (Qwen3.8, Qwen4) keep a cache only in every n-th layer; the others hold a fixed-size state.
        // The MTP block at the end has attention too.
        long interval = V("full_attention_interval");
        int mtp = Math.Clamp(g.MtpLayers, 0, g.Layers - 1);
        long layers = interval > 1 ? (g.Layers - mtp) / interval + mtp : g.Layers;
        return layers * kvHeads * (key + value) * 2;
    }

    /// <summary>The context a server gets: the one set, or the model's own when 0 (Gufo's default).</summary>
    public static long EffectiveContext(long set, long modelContext) => set > 0 ? set : Math.Max(0, modelContext);

    /// <summary>
    /// What the model takes apart from its cache: a measured run minus that run's cache, else the model's files
    /// (which can be more than it holds in GPU memory, so that estimate is marked as rough).
    /// </summary>
    public static long? BaseBytes(long? measured, MemoryShape? measuredShape, long perToken, long? fileBytes)
    {
        if (measured is > 0 && measuredShape is { } shape)
            return Math.Max(0, measured.Value - perToken * shape.Tokens);
        return fileBytes is > 0 ? fileBytes : null;
    }

    /// <summary>The estimate for a shape, from a base and the cost per token.</summary>
    public static long Estimate(long baseBytes, long perToken, MemoryShape shape) => baseBytes + perToken * shape.Tokens;

    /// <summary>
    /// What a model needs with these settings: 128k of context takes more than 32k, so two settings of one model differ.
    /// Null when the header doesn't say what the context costs, or the model's own part isn't known.
    /// </summary>
    /// <param name="measured">What the model used when it last ran here, and with which shape (null: not saved; then these settings').</param>
    public static SettingsNeed? Need(GgufInfo? g, long context, int sessions, long? measured, MemoryShape? measuredShape, long? fileBytes)
    {
        if (g is null || BytesPerToken(g) is not { } perToken) return null;
        var shape = new MemoryShape(EffectiveContext(context, g.ContextLength), sessions);
        if (measured is not > 0) measured = null;
        bool assumed = measured is not null && measuredShape is null;
        MemoryShape? ran = measured is null ? null : measuredShape is { } ms ? ms with { Context = EffectiveContext(ms.Context, g.ContextLength) } : shape;
        if (BaseBytes(measured, ran, perToken, fileBytes) is not { } baseBytes) return null;
        return new SettingsNeed(shape, baseBytes, perToken, measured is not null, assumed, ran);
    }

    /// <summary>The contexts the table offers, up to the model's own (and the one set, if it's another).</summary>
    public static IReadOnlyList<long> TableContexts(long modelContext, long set)
    {
        var list = new List<long> { 8192, 32768, 65536, 131072, 262144, 524288, 1048576 }
            .Where(c => modelContext <= 0 || c <= modelContext).ToList();
        if (modelContext > 0 && !list.Contains(modelContext)) list.Add(modelContext);
        if (set > 0 && !list.Contains(set)) list.Add(set);
        list.Sort();
        return list;
    }

    /// <summary>"32k", "128k", "1M", or the number for an uneven context.</summary>
    public static string ContextLabel(long tokens) =>
        tokens >= 1048576 && tokens % 1048576 == 0 ? $"{tokens / 1048576}M"
        : tokens >= 1024 && tokens % 1024 == 0 ? $"{tokens / 1024}k"
        : tokens.ToString("N0", CultureInfo.CurrentCulture);
}
