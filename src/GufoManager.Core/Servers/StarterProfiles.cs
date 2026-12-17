using System.Text;
using GufoManager.Core.Util;

namespace GufoManager.Core.Servers;

/// <summary>One server a starter profile needs: its kind, model and (text servers) context.</summary>
public sealed record StarterPart(ServerKind Kind, string Model, int Context = 0);

/// <summary>A ready-made task profile for one use, with the servers it needs.</summary>
public sealed record Starter(string Name, string Use, IReadOnlyList<StarterPart> Parts);

/// <summary>What creating a starter profile does: servers it reuses and adds, downloads, disk space, the new profile.</summary>
public sealed record StarterPlan(Starter Starter, IReadOnlyList<ServerProfile> Reused, IReadOnlyList<ServerProfile> Added,
    IReadOnlyList<string> Downloads, long DownloadBytes, int UnknownSizes, long? FreeDiskBytes, TaskProfile Profile)
{
    /// <summary>Known downloads don't fit in the free space (with 10% to spare).</summary>
    public bool DiskShort => FreeDiskBytes is { } free && DownloadBytes > free * 0.9;
}

/// <summary>
/// Starter profiles (Chat, Coding, Voice, Search/RAG, Art): Gufo Manager's own suggestion of models for each use,
/// since Gufo's catalog doesn't say which model suits which use. Servers that already run the same model are
/// reused; after creating it, the profile is the user's own and nothing here changes it again.
/// </summary>
public static class StarterProfiles
{
    public const string BigText = "qwen4-35b-a3b-q4";
    public const string SmallText = "qwen27-q4";
    public const int ChatContext = 32 * 1024;
    public const int CodingContext = 128 * 1024;

    /// <summary>Qwen4 35B-A3B Q4 needs about this much GPU memory; below it the starters use the smaller text model.</summary>
    public const long BigTextGpuBytes = 24L << 30;
    /// <summary>Below this much GPU memory, Coding gets half the context (64k), so the model and its context still fit.</summary>
    public const long FullCodingGpuBytes = 48L << 30;

    /// <summary>
    /// The GPU memory a model can use: what Gufo measured, or else the GPU's own share plus half of Windows' memory (what
    /// Windows lets a Ryzen AI GPU borrow), or null when neither is known (a first start before any server ran).
    /// </summary>
    public static long? ReachableGpuBytes(long measuredTotal, long? dedicated, long windowsMemory) =>
        measuredTotal > 0 ? measuredTotal
        : dedicated is > 0 && windowsMemory > 0 ? dedicated.Value + windowsMemory / 2
        : null;

    /// <summary>The big text model only when the GPU memory is known to be enough; unknown means the small one.</summary>
    public static bool BigTextFits(long? reachable) => reachable >= BigTextGpuBytes;

    /// <summary>The five starters, sized for the GPU memory known (null: unknown, so the small text model and 64k for Coding).</summary>
    public static IReadOnlyList<Starter> For(long? reachable) =>
        All(BigTextFits(reachable), reachable >= FullCodingGpuBytes ? CodingContext : CodingContext / 2);

    /// <summary>
    /// The starter with each model checked against the installed Gufo's catalog: a model that isn't there (an older
    /// or newer Gufo) is swapped for the other starter text model, or another model of that kind from the catalog, or
    /// left out, each with a note. An installed model counts as available. An empty catalog (not read yet) changes nothing.
    /// </summary>
    public static (Starter Starter, IReadOnlyList<string> Notes) Available(Starter starter, IReadOnlyList<(string Id, ServerKind? Kind)> catalog, IReadOnlySet<string> installed)
    {
        if (catalog.Count == 0) return (starter, Array.Empty<string>());
        bool Has(string id) => installed.Contains(id) || catalog.Any(c => c.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        var parts = new List<StarterPart>();
        var notes = new List<string>();
        foreach (var part in starter.Parts)
        {
            if (Has(part.Model)) { parts.Add(part); continue; }
            var other = part.Kind == ServerKind.Llm ? (part.Model == BigText ? SmallText : BigText) : null;
            var instead = other is not null && Has(other) ? other : catalog.FirstOrDefault(c => c.Kind == part.Kind).Id;
            if (instead is not null)
            {
                parts.Add(part with { Model = instead });
                notes.Add($"{part.Model} isn't in this Gufo's catalog, so {instead} is used in its place.");
            }
            else notes.Add($"{part.Model} isn't in this Gufo's catalog and it has no other model of that kind, so that server is left out.");
        }
        return (starter with { Parts = parts }, notes);
    }

    /// <summary>The five starters; the text model is the smaller one when Qwen4 35B-A3B doesn't fit the GPU.</summary>
    public static IReadOnlyList<Starter> All(bool bigTextFits = true, int codingContext = CodingContext)
    {
        var text = bigTextFits ? BigText : SmallText;
        return new[]
        {
            new Starter("Chat", "Talking with a local model", new[] { new StarterPart(ServerKind.Llm, text, ChatContext) }),
            new Starter("Coding", "Coding tools and agents, with a larger context", new[] { new StarterPart(ServerKind.Llm, text, codingContext) }),
            new Starter("Voice", "Speaking and listening: text, speech to text and text to speech", new[]
            {
                new StarterPart(ServerKind.Llm, text, ChatContext), new StarterPart(ServerKind.Asr, "qwen3-asr"), new StarterPart(ServerKind.Tts, "qwen3-tts"),
            }),
            new Starter("Search/RAG", "Searching your documents: text, embeddings and a reranker", new[]
            {
                new StarterPart(ServerKind.Llm, text, ChatContext), new StarterPart(ServerKind.Embedding, "embeddinggemma-2"),
                new StarterPart(ServerKind.Rerank, "qwen3-reranker-0.6b"),
            }),
            new Starter("Art", "Making images", new[] { new StarterPart(ServerKind.Image, "qwen-image-2.1-turbo") }),
        };
    }

    /// <param name="servers">The managed servers now (a matching one is reused, not copied).</param>
    /// <param name="installed">Ids of the installed models.</param>
    /// <param name="sizeOf">A catalog model's download size, or null when Gufo doesn't say.</param>
    /// <param name="takenPorts">Ports of managed servers and servers started elsewhere.</param>
    /// <param name="portInUse">Whether another program holds a port.</param>
    public static StarterPlan Plan(Starter starter, IReadOnlyList<ServerProfile> servers, IReadOnlySet<string> installed,
        Func<string, long?> sizeOf, IEnumerable<int> takenPorts, Func<int, bool>? portInUse, long? freeDiskBytes,
        IEnumerable<TaskProfile> profiles)
    {
        var taken = takenPorts.ToList();
        var ids = servers.ToList();
        var reused = new List<ServerProfile>();
        var added = new List<ServerProfile>();
        foreach (var part in starter.Parts)
        {
            var same = servers.FirstOrDefault(s => s.Kind == part.Kind && string.Equals(s.Model, part.Model, StringComparison.OrdinalIgnoreCase)
                                                   && (part.Kind != ServerKind.Llm || s.Context == part.Context));
            if (same is not null) { reused.Add(same); continue; }
            var p = new ServerProfile
            {
                Id = ServerProfile.NewId(part.Kind, ids),
                Name = part.Kind == ServerKind.Llm ? $"{starter.Name} text" : part.Kind.DisplayName(),
                Kind = part.Kind,
                Model = part.Model,
                Context = part.Context,
                Port = ServerPorts.Suggest(part.Kind, taken, portInUse),
            };
            taken.Add(p.Port);
            ids.Add(p);
            added.Add(p);
        }
        var downloads = starter.Parts.Select(p => p.Model).Distinct(StringComparer.OrdinalIgnoreCase).Where(m => !installed.Contains(m)).ToList();
        var sizes = downloads.Select(sizeOf).ToList();
        var name = UniqueName(starter.Name, profiles);
        var profile = new TaskProfile
        {
            Id = ProfileSwitch.NewId(name, profiles),
            Name = name,
            Servers = reused.Concat(added).Select(s => s.Id).Distinct(StringComparer.Ordinal).ToList(),
        };
        return new StarterPlan(starter, reused, added, downloads, sizes.Sum(s => s ?? 0), sizes.Count(s => s is null), freeDiskBytes, profile);
    }

    private static string UniqueName(string name, IEnumerable<TaskProfile> profiles)
    {
        var names = profiles.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(name)) return name;
        for (int i = 2; ; i++) if (!names.Contains($"{name} {i}")) return $"{name} {i}";
    }

    /// <summary>The confirmation text: what's reused, added (with ports), downloaded, and whether it fits on disk.</summary>
    public static string Preview(StarterPlan plan)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.CurrentCulture, $"Create the \"{plan.Profile.Name}\" profile ({plan.Starter.Use})?\n\n");
        sb.Append("The models are Gufo Manager's suggestion for this use, not Gufo's.\n");
        if (plan.Reused.Count > 0)
            sb.Append("\nUses servers you already have:\n").Append(string.Join("\n", plan.Reused.Select(s => $"   {s.Name} ({s.Model}, port {s.Port})"))).Append('\n');
        if (plan.Added.Count > 0)
            sb.Append("\nAdds servers (stopped until you switch to the profile):\n")
              .Append(string.Join("\n", plan.Added.Select(s => $"   {s.Kind.DisplayName()}: {s.Model}, port {s.Port}" +
                  (s.Context > 0 ? $", {Display.ContextShort(s.Context)} context" : "")))).Append('\n');
        if (plan.Downloads.Count == 0) sb.Append("\nEvery model is already installed.\n");
        else
        {
            sb.Append("\nDownloads (on the Models page, one after another):\n").Append(string.Join("\n", plan.Downloads.Select(d => "   " + d))).Append('\n');
            if (plan.DownloadBytes > 0)
                sb.Append(CultureInfo.CurrentCulture, $"About {MemoryPlan.Gb(plan.DownloadBytes)}{(plan.UnknownSizes > 0 ? " plus models whose size Gufo doesn't say" : "")}");
            else sb.Append("Gufo doesn't say how large they are");
            sb.Append(plan.FreeDiskBytes is { } free ? $"; {MemoryPlan.Gb(free)} free on the models drive.\n" : ".\n");
            if (plan.DiskShort) sb.Append("That's more than the free space: free some up first (Models > ... > Free up disk space).\n");
        }
        sb.Append("\nAfterwards the profile is yours to change; it isn't updated when the suggestions change.");
        return sb.ToString();
    }
}
