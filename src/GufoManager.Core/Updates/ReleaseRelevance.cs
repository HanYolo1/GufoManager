using System.Text.RegularExpressions;
using GufoManager.Core.Servers;

namespace GufoManager.Core.Updates;

/// <summary>What the user's servers use, for picking out the release-note lines that concern them.</summary>
public sealed record UsedSetup(IReadOnlyCollection<string> Options, IReadOnlyCollection<string> Models, IReadOnlyCollection<ServerKind> Kinds);

/// <summary>
/// "What changed for me": the release-note lines that mention an option the user's servers pass, one of their
/// models, or the kind of server they run (Gufo's notes start a line with the part it changes, as in "tts: ...").
/// Matching is plain text, so it can miss a change or include one that doesn't matter; the full notes stay a click away.
/// </summary>
public static partial class ReleaseRelevance
{
    public static List<NoteLine> ForYou(IEnumerable<NoteLine> notes, UsedSetup used)
    {
        var lines = notes.Where(l => !l.IsHeading && l.Text.Length > 0).ToList();
        var optionHits = UpdatePolicy.BreakingHits(lines.Select(l => l.Text), used.Options).ToHashSet(StringComparer.Ordinal);
        var words = used.Models.SelectMany(ModelWords).Where(m => m.Length > 2)
            .Concat(used.Kinds.SelectMany(KindWords))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return lines.Where(l => optionHits.Contains(l.Text) || words.Any(w => Mentions(l.Text, w))).ToList();
    }

    /// <summary>The words Gufo's notes use for a kind of server.</summary>
    public static IEnumerable<string> KindWords(ServerKind kind) => kind switch
    {
        ServerKind.Llm => new[] { "llm", "chat" },
        ServerKind.Asr => new[] { "asr", "transcription", "speech-to-text" },
        ServerKind.Tts => new[] { "tts", "speech" },
        ServerKind.Embedding => new[] { "embedding", "embeddings" },
        ServerKind.Rerank => new[] { "rerank", "reranker" },
        ServerKind.Image => new[] { "image", "images" },
        ServerKind.Video => new[] { "video" },
        ServerKind.Decision => new[] { "decision" },
        ServerKind.AudioGeneration => new[] { "music", "audio-generation", "sound-effects" },
        _ => Array.Empty<string>(),
    };

    /// <summary>
    /// A model id and its family without the quantisation part: Gufo's notes name "qwen4-35b-a3b" for the
    /// installed "qwen4-35b-a3b-q4", and "qwen27" for "qwen27-q8".
    /// </summary>
    public static IEnumerable<string> ModelWords(string id)
    {
        yield return id;
        var family = QuantSuffix().Replace(id, "");
        if (family.Length > 2 && !family.Equals(id, StringComparison.OrdinalIgnoreCase)) yield return family;
    }

    [GeneratedRegex(@"-(q\d\w*|ud-\w+|bf16|f16|fp8|int4|int8|turbo)$", RegexOptions.IgnoreCase)]
    private static partial Regex QuantSuffix();

    private static bool Mentions(string line, string word) =>
        Regex.IsMatch(line, $@"(?<![\w-]){Regex.Escape(word)}(?![\w-])", RegexOptions.IgnoreCase);
}
