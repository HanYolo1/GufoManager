using System.Text.RegularExpressions;
using GufoManager.Core.Util;

namespace GufoManager.Core.Servers;

/// <summary>
/// 0.62.0: a model a new server can run: an installed Gufo model, one of your own (Bring your own model), or a
/// suggested Gufo model that isn't installed yet (it's downloaded when the profile is created).
/// </summary>
/// <param name="Model">The server's model: a Gufo model id, or the GGUF path of your own model.</param>
/// <param name="OwnModel">Your own model's id, for its servers.</param>
/// <param name="Engine">The engine your own model runs on; null for Gufo.</param>
/// <param name="Bytes">Its size on disk (or to download), 0 when not known.</param>
public sealed record ModelOption(ServerKind Kind, string Model, string Label, bool Installed = true, string? OwnModel = null, string? Engine = null, long Bytes = 0)
{
    public override string ToString() => Label;
}

/// <summary>A server the new profile adds (or reuses, when one with the same model and context exists).</summary>
public sealed record NewServer(ServerKind Kind, ModelOption Model, int Context = 0);

/// <summary>What creating the profile does: servers it includes or reuses, servers it adds (stopped), models to download.</summary>
public sealed record ProfilePlan(TaskProfile Profile, IReadOnlyList<ServerProfile> Reused, IReadOnlyList<ServerProfile> Added, IReadOnlyList<string> Downloads);

/// <summary>0.62.0: making a task profile from servers you have and models you have, with nothing downloaded unless asked.</summary>
public static class ProfileBuilder
{
    private static readonly Regex Quant = new(@"^(.+?)-(q\d.*|iq\d.*|bf16|f16|fp16|fp8|int4|int8|nvfp4)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>"qwen4-35b-a3b-q8" → "qwen4-35b-a3b": the same model in another size of file.</summary>
    public static string Family(string id)
    {
        var m = Quant.Match(id.Trim());
        return m.Success ? m.Groups[1].Value.ToLowerInvariant() : id.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// The model you have for a suggested part, or null to keep the suggestion (to download): the suggested model
    /// itself; else the same model in another file (q8 for q4); else, for text, the largest of yours that fits;
    /// else the first of that kind.
    /// </summary>
    /// <param name="fits">Whether a model fits the GPU; null when that isn't known (everything counts as fitting).</param>
    public static ModelOption? Pick(StarterPart part, IReadOnlyList<ModelOption> options, Func<ModelOption, bool>? fits = null)
    {
        var mine = options.Where(o => o.Kind == part.Kind && o.Installed).ToList();
        if (mine.FirstOrDefault(o => o.OwnModel is null && o.Model.Equals(part.Model, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
        bool ok(ModelOption o) => fits?.Invoke(o) ?? true;
        var family = Family(part.Model);
        var same = mine.Where(o => o.OwnModel is null && Family(o.Model) == family && ok(o)).OrderByDescending(o => o.Bytes).FirstOrDefault();
        if (same is not null) return same;
        var fitting = mine.Where(ok).ToList();
        return part.Kind == ServerKind.Llm ? fitting.OrderByDescending(o => o.Bytes).FirstOrDefault() : fitting.FirstOrDefault();
    }

    /// <summary>What a starter suggests, with your own models in place of downloads where you have one; and what changed.</summary>
    public static (IReadOnlyList<NewServer> Servers, IReadOnlyList<string> Notes) FromStarter(Starter starter, IReadOnlyList<ModelOption> options,
        Func<string, long?> sizeOf, Func<ModelOption, bool>? fits = null)
    {
        var servers = new List<NewServer>();
        var notes = new List<string>();
        foreach (var part in starter.Parts)
        {
            if (Pick(part, options, fits) is { } have)
            {
                if (!have.Model.Equals(part.Model, StringComparison.OrdinalIgnoreCase))
                    notes.Add($"You have {have.Label}, so it's used instead of downloading {part.Model}.");
                servers.Add(new NewServer(part.Kind, have, part.Context));
            }
            else
            {
                var size = sizeOf(part.Model);
                servers.Add(new NewServer(part.Kind, Suggested(part.Kind, part.Model, size), part.Context));
            }
        }
        return (servers, notes);
    }

    /// <summary>A Gufo model to download, as a choice.</summary>
    public static ModelOption Suggested(ServerKind kind, string model, long? bytes) =>
        new(kind, model, bytes is > 0 ? $"{model}  (download, {MemoryPlan.Gb(bytes.Value)})" : $"{model}  (download)", Installed: false, Bytes: bytes ?? 0);

    /// <summary>The servers a new text server of yours on another engine gets as context when none is set (its whole trained context is too much).</summary>
    public const int EngineContext = 131072;

    /// <param name="name">The profile's name (unique: the caller checks).</param>
    /// <param name="include">Servers you already have, ticked.</param>
    /// <param name="add">New servers; one matching a server you have (kind, model, context) reuses it.</param>
    /// <param name="servers">Every managed server now.</param>
    public static ProfilePlan Build(string name, IEnumerable<ServerProfile> include, IEnumerable<NewServer> add, IReadOnlyList<ServerProfile> servers,
        IEnumerable<int> takenPorts, Func<int, bool>? portInUse, IEnumerable<TaskProfile> profiles)
    {
        var taken = takenPorts.ToList();
        var all = servers.ToList();
        var reused = new List<ServerProfile>();
        var added = new List<ServerProfile>();
        foreach (var n in add)
        {
            int context = n.Model.Engine is not null && n.Context == 0 ? EngineContext : n.Context;
            var same = all.FirstOrDefault(s => s.Kind == n.Kind && string.Equals(s.Model, n.Model.Model, StringComparison.OrdinalIgnoreCase)
                                               && s.OwnModel == n.Model.OwnModel && s.Engine == n.Model.Engine
                                               && (n.Kind != ServerKind.Llm || s.Context == context));
            if (same is not null) { if (!reused.Contains(same)) reused.Add(same); continue; }
            var p = new ServerProfile
            {
                Id = ServerProfile.NewId(n.Kind, all),
                Name = n.Model.OwnModel is not null ? n.Model.Label : n.Kind == ServerKind.Llm ? $"{name.Trim()} text" : n.Kind.DisplayName(),
                Kind = n.Kind,
                Model = n.Model.Model,
                OwnModel = n.Model.OwnModel,
                Engine = n.Model.Engine,
                Context = context,
                Port = ServerPorts.Suggest(n.Kind, taken, portInUse),
            };
            taken.Add(p.Port);
            all.Add(p);
            added.Add(p);
        }
        var downloads = add.Where(n => !n.Model.Installed && n.Model.OwnModel is null).Select(n => n.Model.Model)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var profile = new TaskProfile
        {
            Id = ProfileSwitch.NewId(name, profiles),
            Name = name.Trim(),
            Servers = include.Concat(reused).Concat(added).Select(s => s.Id).Distinct(StringComparer.Ordinal).ToList(),
        };
        return new ProfilePlan(profile, reused, added, downloads);
    }
}
