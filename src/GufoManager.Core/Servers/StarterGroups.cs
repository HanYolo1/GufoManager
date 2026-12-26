using GufoManager.Core.Settings;

namespace GufoManager.Core.Servers;

/// <summary>What making a starter group did: the group, the model settings it added, and what Undo needs.</summary>
/// <param name="Added">Settings made for models that had none (stopped; the models to download).</param>
/// <param name="Filled">The empty place for the first chat model, when one of the models took it.</param>
/// <param name="FilledBefore">That place as it was.</param>
public sealed record StarterResult(ModelGroup Group, IReadOnlyList<ServerProfile> Added, ServerProfile? Filled, ServerProfile? FilledBefore);

/// <summary>
/// Starter groups: "Help me pick" for someone who doesn't have the models yet. The same uses and the same planning
/// (<see cref="GroupPicker"/>), but a need none of the installed models can fill gets a model to download: Gufo
/// Manager's own suggestion, since Gufo's catalog doesn't say which model suits which use. Nothing here downloads or
/// starts anything, and groups and settings that exist are never changed.
/// </summary>
public static class StarterGroups
{
    public const string BigText = "qwen4-35b-a3b-q4";
    public const string SmallText = "qwen27-q4";

    /// <summary>The big text model is suggested only from this much GPU memory, even when the catalog lists a smaller size.</summary>
    public const long BigTextGpuBytes = 24L << 30;

    /// <summary>The suggested model of each type; for text see <see cref="TextModels"/>.</summary>
    private static readonly IReadOnlyDictionary<ServerKind, string> Suggested = new Dictionary<ServerKind, string>
    {
        [ServerKind.Asr] = "qwen3-asr",
        [ServerKind.Tts] = "qwen3-tts",
        [ServerKind.Embedding] = "embeddinggemma-2",
        [ServerKind.Rerank] = "qwen3-reranker-0.6b",
        [ServerKind.Image] = "qwen-image-2.1-turbo",
    };

    /// <summary>
    /// The GPU memory a model can use: what Gufo measured, or else the GPU's own share plus half of Windows' memory (what
    /// Windows lets a Ryzen AI GPU borrow), or 0 when neither is known (a first start before any server ran).
    /// </summary>
    public static long ReachableGpuBytes(long measuredTotal, long? dedicated, long windowsMemory) =>
        measuredTotal > 0 ? measuredTotal
        : dedicated is > 0 && windowsMemory > 0 ? dedicated.Value + windowsMemory / 2
        : 0;

    /// <summary>The uses a starter has ticked: its own, and for Voice also Chatting (something has to answer).</summary>
    public static IReadOnlyList<GroupUse> UsesOf(GroupUse starter) => starter == GroupUse.Voice ? new[] { GroupUse.Chatting, GroupUse.Voice } : new[] { starter };

    /// <summary>
    /// The needs for these uses, as Help me pick has them, with a model to download where no installed one can do it
    /// (none of that type, or none that fits the GPU). The larger text model only when all of the group fits with it.
    /// </summary>
    /// <param name="downloadable">Models in Gufo's catalog that aren't installed and can be downloaded.</param>
    /// <param name="room">GPU memory for the group (0: unknown, then the smaller text model is suggested).</param>
    public static List<BuilderNeed> Needs(IReadOnlyCollection<GroupUse> uses, IReadOnlyList<RunnableModel> installed, IReadOnlyList<RunnableModel> downloadable,
                                          long room, Func<RunnableModel, long>? bytesOf = null, Func<RunnableModel, double?>? score = null)
    {
        bytesOf ??= m => m.Bytes;
        bool fits(RunnableModel m) => room <= 0 || bytesOf(m) <= room;
        // A type with an installed model that fits needs no download; one with only models too big gets one that fits.
        bool wanted(RunnableModel m) => !installed.Any(i => i.Kind == m.Kind && (fits(i) || !fits(m)));

        var others = Suggested.Select(x => Find(downloadable, x.Key, x.Value)).OfType<RunnableModel>().Where(wanted).ToList();
        List<BuilderNeed> plan(RunnableModel? text)
        {
            var offers = text is null ? others : others.Append(text).ToList();
            return GroupPicker.Needs(uses, installed.Concat(offers).ToList(), room, bytesOf, score)
                .Select(n => n.Suggested is { } s && offers.Contains(s) ? n with { Why = Why(s, installed) } : n).ToList();
        }
        List<BuilderNeed>? last = null;
        foreach (var text in TextModels(downloadable, room, bytesOf).Where(wanted))
        {
            last = plan(text);
            if (last.Select(n => n.Suggested).OfType<RunnableModel>().Distinct().Sum(bytesOf) <= room) break;
        }
        return last ?? plan(null);
    }

    /// <summary>The text models to suggest, the preferred one first: the larger when the GPU surely has room for it, then the smaller.</summary>
    private static IEnumerable<RunnableModel> TextModels(IReadOnlyList<RunnableModel> downloadable, long room, Func<RunnableModel, long> bytesOf)
    {
        if (Exact(downloadable, ServerKind.Llm, BigText) is { } big && Math.Max(BigTextGpuBytes, bytesOf(big)) <= room) yield return big;
        if (Find(downloadable, ServerKind.Llm, SmallText) is { } small) yield return small;
    }

    private static RunnableModel? Exact(IEnumerable<RunnableModel> models, ServerKind kind, string id) =>
        models.FirstOrDefault(m => m.Kind == kind && m.Model.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The suggested model, or with a Gufo that doesn't have it, the smallest of that type it does have.</summary>
    private static RunnableModel? Find(IReadOnlyList<RunnableModel> models, ServerKind kind, string id) =>
        Exact(models, kind, id) ?? models.Where(m => m.Kind == kind).MinBy(m => m.Bytes > 0 ? m.Bytes : long.MaxValue);

    private static string Why(RunnableModel m, IReadOnlyList<RunnableModel> installed) =>
        installed.Any(i => i.Kind == m.Kind) ? "Gufo Manager's choice: none of your models of this type fits the GPU memory."
                                             : "Gufo Manager's choice: you have no model of this type yet.";

    /// <summary>
    /// Adds the group (the caller saves). A picked model that has settings keeps them as they are; one to download gets
    /// its default settings now, so the group is complete and runs once the download is done.
    /// </summary>
    public static StarterResult Create(AppSettings s, string name, IReadOnlyList<RunnableModel> picked, IEnumerable<int>? alsoTaken = null, Func<int, bool>? inUse = null)
    {
        var before = s.Servers.Where(p => p.Model.Length == 0).ToDictionary(p => p, p => p.Clone());
        var added = Setups.Ensure(s, picked.Where(m => Setups.For(s, m).Count == 0), alsoTaken, inUse);
        var filled = added.FirstOrDefault(before.ContainsKey);
        var group = new ModelGroup
        {
            Id = ModelGroups.NewId(name, s.Groups),
            Name = name,
            Models = picked.Select(m => Setups.For(s, m)[0].Id).Distinct(StringComparer.Ordinal).ToList(),
            Rules = s.NewGroupRules.Copy(),
        };
        s.Groups.Add(group);
        return new StarterResult(group, added, filled, filled is null ? null : before[filled]);
    }

    /// <summary>
    /// Takes the group back, with the settings made for it, except those another group uses by now or
    /// <paramref name="keep"/> wants (it runs, or its model is installed). Returns the settings removed (the caller saves).
    /// </summary>
    public static List<ServerProfile> Undo(AppSettings s, StarterResult made, Func<ServerProfile, bool> keep)
    {
        s.Groups.Remove(made.Group);
        if (s.StartupGroupId == made.Group.Id) s.StartupGroupId = null;
        if (s.LastGroupId == made.Group.Id) s.LastGroupId = null;
        var removed = made.Added.Where(p => s.Servers.Contains(p) && !keep(p) && !s.Groups.Any(g => g.Models.Contains(p.Id))).ToList();
        foreach (var p in removed)
        {
            if (p != made.Filled || made.FilledBefore is not { } was) { s.Servers.Remove(p); continue; }
            // The first chat model's place stays, empty again.
            p.Model = was.Model; p.Name = was.Name; p.Nickname = was.Nickname; p.IsDefaultSetup = was.IsDefaultSetup;
        }
        return removed;
    }
}
