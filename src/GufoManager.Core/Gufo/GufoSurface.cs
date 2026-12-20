using System.Text.Json;
using GufoManager.Core.Servers;
using GufoManager.Core.Updates;

namespace GufoManager.Core.Gufo;

/// <summary>
/// What an installed Gufo offers (0.31.0): its models and their types, its draft methods and each server's options,
/// as `gufo model list --json` and `gufo serve KIND --help` give them. Kept from one Gufo version to the next, so
/// Settings > Updates can say what a new Gufo added, dropped or changed.
/// </summary>
public sealed class GufoSurface
{
    public string Version { get; set; } = "";
    /// <summary>Model id to its type (Gufo extension).</summary>
    public Dictionary<string, string> Models { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Model id to its name ("Qwen4 35B-A3B"), for the summary.</summary>
    public Dictionary<string, string> Names { get; set; } = new(StringComparer.Ordinal);
    public List<string> DraftMethods { get; set; } = new();
    /// <summary>Server kind (serve subcommand) to the long options its help lists.</summary>
    public Dictionary<string, List<string>> Options { get; set; } = new(StringComparer.Ordinal);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static GufoSurface From(string version, ModelCatalog? catalog, IReadOnlyDictionary<string, string> serveHelp)
    {
        var s = new GufoSurface { Version = version };
        foreach (var m in catalog?.Models ?? new List<CatalogModel>())
        {
            s.Models[m.Id] = m.Extension;
            s.Names[m.Id] = Util.Display.ModelName(m.Id, m.Description);
        }
        if (serveHelp.TryGetValue("llm", out var llm)) s.DraftMethods = ServerArgs.ParseSpeculativeModes(llm).ToList();
        foreach (var (kind, help) in serveHelp)
        {
            var opts = UpdatePolicy.HelpOptions(help);
            if (opts.Count > 0) s.Options[kind] = opts.Where(o => o != "--help").Order(StringComparer.Ordinal).ToList();
        }
        return s;
    }

    /// <summary>Reads the installed Gufo: its version, model list and every server kind's help.</summary>
    public static async Task<GufoSurface?> CaptureAsync(GufoCli cli, CancellationToken ct = default)
    {
        var v = await cli.GetVersionAsync(ct).ConfigureAwait(false);
        if (v is null) return null;
        var cat = await cli.GetCatalogAsync(registry: false, ct).ConfigureAwait(false);
        var help = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var k in Enum.GetValues<ServerKind>())
        {
            var r = await cli.RunAsync(new[] { "serve", k.Subcommand(), "--help" }, null, ct).ConfigureAwait(false);
            if (r.Ok) help[k.Subcommand()] = r.Output;
        }
        return cat is null ? null : From(v.Version, cat, help);
    }

    public static GufoSurface? Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<GufoSurface>(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Util.AtomicFile.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }
}

/// <summary>What changed between two Gufo versions, as far as Gufo Manager can see (0.31.0).</summary>
public sealed record GufoChanges(
    string From, string To,
    IReadOnlyList<string> NewModels, IReadOnlyList<string> GoneModels, IReadOnlyList<string> NewTypes,
    IReadOnlyList<string> NewDraftMethods, IReadOnlyList<string> GoneDraftMethods,
    IReadOnlyList<(string Kind, string Option)> NewOptions, IReadOnlyList<(string Kind, string Option)> GoneOptions,
    IReadOnlyList<(string Kind, string Option)> GoneOptionsYouUse)
{
    public bool IsEmpty => NewModels.Count + GoneModels.Count + NewTypes.Count + NewDraftMethods.Count + GoneDraftMethods.Count
                           + NewOptions.Count + GoneOptions.Count == 0;

    /// <summary>One line: "2 new models, new draft method: eagle3, 1 server option no longer listed".</summary>
    public string Summary => IsEmpty ? "Nothing Gufo Manager can see changed." : string.Join(", ", new[]
    {
        Count(NewModels.Count, "new model"), Count(GoneModels.Count, "model", " no longer listed"),
        NewTypes.Count == 0 ? "" : "new model type" + (NewTypes.Count == 1 ? "" : "s") + ": " + string.Join(", ", NewTypes),
        NewDraftMethods.Count == 0 ? "" : "new draft method" + (NewDraftMethods.Count == 1 ? "" : "s") + ": " + string.Join(", ", NewDraftMethods),
        GoneDraftMethods.Count == 0 ? "" : "draft method gone: " + string.Join(", ", GoneDraftMethods),
        Count(NewOptions.Count, "new server option"), Count(GoneOptions.Count, "server option", " no longer listed"),
    }.Where(s => s.Length > 0));

    private static string Count(int n, string what, string tail = "") => n == 0 ? "" : $"{n} {what}{(n == 1 ? "" : "s")}{tail}";

    /// <summary>The details, one line each, the ones that concern the user's servers first.</summary>
    public IReadOnlyList<string> Lines(IReadOnlyDictionary<string, string>? names = null)
    {
        string Name(string id) => names?.GetValueOrDefault(id) is { Length: > 0 } n && n != id ? $"{n} ({id})" : id;
        var lines = new List<string>();
        foreach (var (k, o) in GoneOptionsYouUse)
            lines.Add($"Your {ServerKinds.Parse(k)?.DisplayName() ?? k} server passes {o}, which gufo serve {k} --help no longer lists: check it starts.");
        if (NewModels.Count > 0) lines.Add("New models: " + string.Join(", ", NewModels.Select(Name)) + ".");
        if (GoneModels.Count > 0) lines.Add("No longer in Gufo's catalog: " + string.Join(", ", GoneModels.Select(Name)) + ".");
        if (NewTypes.Count > 0) lines.Add("New model types: " + string.Join(", ", NewTypes) + " (the Models page asks which server runs them).");
        if (NewDraftMethods.Count > 0) lines.Add("New draft methods (speed-up): " + string.Join(", ", NewDraftMethods) + ".");
        if (GoneDraftMethods.Count > 0) lines.Add("Draft methods no longer listed: " + string.Join(", ", GoneDraftMethods) + ".");
        static string Kind(string k) => ServerKinds.Parse(k)?.DisplayName() ?? k;
        foreach (var g in NewOptions.GroupBy(x => x.Kind))
            lines.Add($"New {Kind(g.Key)} server options: {string.Join(", ", g.Select(x => x.Option))}.");
        foreach (var g in GoneOptions.Where(x => !GoneOptionsYouUse.Contains(x)).GroupBy(x => x.Kind))
            lines.Add($"{Kind(g.Key)} server options no longer listed: {string.Join(", ", g.Select(x => x.Option))}.");
        return lines;
    }

    /// <param name="used">Server kind to the options the user's servers of that kind pass.</param>
    public static GufoChanges Between(GufoSurface before, GufoSurface after, IReadOnlyDictionary<string, IReadOnlyCollection<string>>? used = null)
    {
        var newModels = after.Models.Keys.Except(before.Models.Keys).Order(StringComparer.Ordinal).ToList();
        var gone = before.Models.Keys.Except(after.Models.Keys).Order(StringComparer.Ordinal).ToList();
        var newTypes = after.Models.Values.Where(e => e.Length > 0).Distinct()
            .Except(before.Models.Values).Where(e => !ModelKinds.IsKnown(e)).Order(StringComparer.Ordinal).ToList();
        var newOpts = new List<(string, string)>();
        var goneOpts = new List<(string, string)>();
        // Only kinds both versions answered for with a real server help (it lists --port): a kind one of them couldn't
        // show isn't a change.
        foreach (var k in after.Options.Keys.Intersect(before.Options.Keys).Order(StringComparer.Ordinal))
        {
            if (!after.Options[k].Contains("--port") || !before.Options[k].Contains("--port")) continue;
            newOpts.AddRange(after.Options[k].Except(before.Options[k]).Select(o => (k, o)));
            goneOpts.AddRange(before.Options[k].Except(after.Options[k]).Select(o => (k, o)));
        }
        var youUse = goneOpts.Where(x => used?.GetValueOrDefault(x.Item1)?.Contains(x.Item2) == true).ToList();
        return new GufoChanges(before.Version, after.Version, newModels, gone, newTypes,
            after.DraftMethods.Except(before.DraftMethods).ToList(), before.DraftMethods.Except(after.DraftMethods).ToList(),
            newOpts, goneOpts, youUse);
    }
}
