namespace GufoManager.Core.Servers;

/// <summary>Redesign: what a profile is for, in "Help me pick".</summary>
public enum ProfileUse { Chatting, Coding, Voice, Documents, Images }

/// <summary>One thing a profile needs ("Chat model", "Speech to text"), with the installed models that can do it.</summary>
/// <param name="Shares">For coding: the chat model can be shared instead.</param>
/// <param name="Why">Why the suggestion: the best score in the user's quality checks, or the largest that fits.</param>
public sealed record BuilderNeed(string Id, string Label, ServerKind Kind, IReadOnlyList<RunnableModel> Choices, RunnableModel? Suggested, bool Shares = false, string Why = "");

/// <summary>
/// Redesign: "Help me pick" suggests one installed model per need: of those that fit the GPU memory still free (with
/// what's already picked), the one with the best score in the user's own quality checks; with none checked, the largest
/// that fits; with none fitting, the smallest. Choices list the checked ones first, best first. Coding prefers a coding model; Documents also needs the chat model.
/// It never downloads anything: a need with no installed model has no choices ("Get one" opens Models).
/// </summary>
public static class ProfilePicker
{
    public static string UseName(ProfileUse u) => u switch
    {
        ProfileUse.Chatting => "Chatting",
        ProfileUse.Coding => "Coding",
        ProfileUse.Voice => "Voice",
        ProfileUse.Documents => "Documents",
        ProfileUse.Images => "Images",
        _ => u.ToString(),
    };

    public static string UseHint(ProfileUse u) => u switch
    {
        ProfileUse.Chatting => "A text model to talk to",
        ProfileUse.Coding => "A model for writing and fixing code",
        ProfileUse.Voice => "Talk and listen: speech to text and text to speech",
        ProfileUse.Documents => "Search your files and ask about them (embeddings, with the chat model)",
        ProfileUse.Images => "Make pictures from text",
        _ => "",
    };

    /// <summary>A coding model, by its name ("coder", "codestral", "devstral"...).</summary>
    public static bool IsCoder(RunnableModel m)
    {
        var n = (m.Key + " " + m.Display).ToLowerInvariant();
        return n.Contains("coder", StringComparison.Ordinal) || n.Contains("codestral", StringComparison.Ordinal) || n.Contains("devstral", StringComparison.Ordinal)
               || n.Contains("code-", StringComparison.Ordinal) || n.Contains("-code", StringComparison.Ordinal);
    }

    /// <summary>The needs for these uses, in a fixed order, each with a suggestion.</summary>
    /// <param name="free">GPU memory free for the profile (0: unknown, then the largest model is suggested).</param>
    /// <param name="bytesOf">Expected GPU memory of a model (its file size when not measured).</param>
    /// <param name="score">Builder ranking: the share of questions a model passed in the user's latest quality check
    /// (0 to 1), or null when it hasn't been checked.</param>
    public static List<BuilderNeed> Needs(IReadOnlyCollection<ProfileUse> uses, IReadOnlyList<RunnableModel> installed, long free, Func<RunnableModel, long>? bytesOf = null,
                                          Func<RunnableModel, double?>? score = null)
    {
        bytesOf ??= m => m.Bytes;
        score ??= _ => null;
        long left = free;
        var needs = new List<BuilderNeed>();
        (RunnableModel? Pick, string Why) Pick(IEnumerable<RunnableModel> choices)
        {
            var list = choices.ToList();
            if (list.Count == 0) return (null, "");
            var fitting = free <= 0 ? list : list.Where(m => bytesOf(m) <= left).ToList();
            RunnableModel? pick; string why;
            if (fitting.Where(m => score(m) is not null).OrderByDescending(m => score(m)).ThenByDescending(bytesOf).FirstOrDefault() is { } best)
                (pick, why) = (best, free <= 0 ? "Best score in your quality checks." : "Best score in your quality checks of the models that fit.");
            else if (fitting.MaxBy(bytesOf) is { } largest)
                (pick, why) = (largest, free <= 0 ? "The largest: none of these has a quality check yet." : "The largest that fits: none of these has a quality check yet.");
            else
                (pick, why) = (list.MinBy(bytesOf), "The smallest: none of these fits the GPU memory left.");
            if (pick is not null) left -= bytesOf(pick);
            return (pick, why);
        }
        void Add(string id, string label, ServerKind kind, Func<RunnableModel, bool>? prefer = null, bool shares = false)
        {
            var all = installed.Where(m => m.Kind == kind)
                .OrderByDescending(m => score(m) ?? -1).ThenBy(m => m.Display, StringComparer.CurrentCultureIgnoreCase).ToList();
            var preferred = prefer is null ? all : all.Where(prefer).ToList();
            var (suggested, why) = Pick(preferred.Count > 0 ? preferred : shares ? Array.Empty<RunnableModel>() : all);
            needs.Add(new BuilderNeed(id, label, kind, all, suggested, shares, why));
        }
        bool chat = uses.Contains(ProfileUse.Chatting) || uses.Contains(ProfileUse.Documents);
        if (chat) Add("chat", "Chat model", ServerKind.Llm, m => !IsCoder(m));
        if (uses.Contains(ProfileUse.Coding)) Add("code", "Coding model", ServerKind.Llm, IsCoder, shares: chat);
        if (uses.Contains(ProfileUse.Voice)) { Add("asr", "Speech to text", ServerKind.Asr); Add("tts", "Text to speech", ServerKind.Tts); }
        if (uses.Contains(ProfileUse.Documents))
        {
            Add("embed", "Embeddings", ServerKind.Embedding);
            if (installed.Any(m => m.Kind == ServerKind.Rerank)) Add("rerank", "Reranker", ServerKind.Rerank);
        }
        if (uses.Contains(ProfileUse.Images)) Add("image", "Images", ServerKind.Image);
        return needs;
    }

    /// <summary>"Chat and Coding", "Voice", "Chat, Coding and Images": the name a new profile starts with.</summary>
    public static string NameFor(IReadOnlyCollection<ProfileUse> uses)
    {
        var names = Enum.GetValues<ProfileUse>().Where(uses.Contains).Select(UseName).ToList();
        return names.Count switch
        {
            0 => "New profile",
            1 => names[0],
            _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
        };
    }
}
