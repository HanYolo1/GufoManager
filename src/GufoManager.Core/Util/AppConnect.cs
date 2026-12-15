using System.Text.Json;
using System.Text.Json.Nodes;

namespace GufoManager.Core.Util;

/// <summary>One app one-click Connect can write: where its file is and the folder that shows it's installed.</summary>
public sealed record ConnectApp(string Id, string Name, string Path, string InstalledFolder)
{
    public bool Installed => Directory.Exists(InstalledFolder);
}

/// <summary>What Connect would do to one file: the new text, and what to say before writing it.</summary>
/// <param name="OldEntry">Gufo's entry as the file had it (empty when there was none), shown in the preview.</param>
public sealed record ConnectPlan(ConnectApp App, string? Before, string After, bool Replaces, string Entry, string OldEntry = "")
{
    public bool Creates => Before is null;
    public bool NoChange => Before is not null && Before == After;
}

/// <summary>
/// 0.55.0, one-click Connect: adds Gufo's model entry (the "gufo" provider) to an app's own settings file. Only that
/// entry is added or replaced; everything else in the file stays as it was, and a merge that would change anything
/// else is refused. Files with comments are refused too (writing would drop them). The app writes a backup and
/// offers Undo; this class only plans.
/// </summary>
public static class AppConnect
{
    public static IReadOnlyList<ConnectApp> Apps(string home, string copilotHome) => new[]
    {
        new ConnectApp("copilot", "GitHub Copilot", System.IO.Path.Combine(copilotHome, "providers.json"), copilotHome),
        new ConnectApp("opencode", "OpenCode", System.IO.Path.Combine(home, ".config", "opencode", "opencode.json"), System.IO.Path.Combine(home, ".config", "opencode")),
        new ConnectApp("cline", "Cline", System.IO.Path.Combine(home, ".cline", "data", "settings", "models.json"), System.IO.Path.Combine(home, ".cline")),
        new ConnectApp("openclaw", "OpenClaw", System.IO.Path.Combine(home, ".openclaw", "openclaw.json"), System.IO.Path.Combine(home, ".openclaw")),
    };

    /// <summary>Where Gufo's entry sits in each app's file, for the preview.</summary>
    public static string Location(string id) => id switch
    {
        "copilot" => "in the providers and models lists, as the entries named gufo",
        "openclaw" => "under models → providers → gufo",
        _ => "under providers → gufo",
    };

    /// <summary>The app the "Apps' saved settings" check names, for its Fix button (null: not one Connect writes).</summary>
    public static string? IdForCheckedApp(string app) => app switch
    {
        "GitHub Copilot" => "copilot", "OpenCode" => "opencode", "Cline" => "cline", "OpenClaw" => "openclaw", _ => null,
    };

    /// <summary>Plans the change; throws <see cref="InvalidDataException"/> (with a reason to show) when the file can't be changed safely.</summary>
    /// <param name="snippet">The app's settings from <see cref="AgentApps"/>: the gufo entry in the file's shape.</param>
    public static ConnectPlan Plan(ConnectApp app, string? existing, string snippet)
    {
        var add = JsonNode.Parse(snippet)!.AsObject();
        JsonObject root;
        if (string.IsNullOrWhiteSpace(existing)) root = new JsonObject();
        else
        {
            try
            {
                root = JsonNode.Parse(existing) as JsonObject ?? throw new InvalidDataException("it isn't a JSON object");
                // A key written twice: reading keeps one, so rewriting would drop the other. Leave the file alone.
                using (JsonDocument.Parse(existing, new JsonDocumentOptions { AllowDuplicateProperties = false })) { }
                _ = root.DeepClone();
            }
            catch (Exception e) when (e is ArgumentException || e is JsonException && HasDuplicateKey(existing))
            {
                throw new InvalidDataException("it has a key written twice, and rewriting it would drop one");
            }
            catch (JsonException)
            {
                bool withComments;
                try { withComments = JsonNode.Parse(existing, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) is not null; }
                catch (JsonException) { withComments = false; }
                throw new InvalidDataException(withComments ? "it has comments or trailing commas, which rewriting it would remove" : "it isn't valid JSON");
            }
        }
        var original = root.DeepClone();
        var oldEntry = root.Count == 0 ? "" : GufoPart(app.Id, root);
        bool replaces = app.Id == "copilot" ? MergeCopilot(root, add) : MergeProvider(root, add);
        if (!OnlyGufoChanged(app.Id, original, root)) throw new InvalidDataException("the change would touch more than Gufo's own entry");
        var after = root.ToJsonString(Mcp.McpJson.Indented);
        if (existing is not null && existing.Contains("\r\n", StringComparison.Ordinal)) after = after.Replace("\n", "\r\n", StringComparison.Ordinal);
        if (existing is not null && SameJson(existing, after)) after = existing;   // already right: no rewrite, no reformat
        return new ConnectPlan(app, existing, after, replaces, GufoPart(app.Id, root), oldEntry);
    }

    private static bool HasDuplicateKey(string text)
    {
        try { using var d = JsonDocument.Parse(text); }
        catch (JsonException) { return false; }   // invalid for another reason
        return true;
    }

    /// <summary>The file a path stands for: the target of a symbolic link (dotfile setups), else the path itself.</summary>
    public static string Resolve(string path)
    {
        try { return File.Exists(path) && new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true) is { } t ? t.FullName : path; }
        catch (IOException) { return path; }
    }

    private static bool SameJson(string a, string b)
    {
        try { return JsonNode.DeepEquals(JsonNode.Parse(a), JsonNode.Parse(b)); }
        catch (JsonException) { return false; }
    }

    /// <summary>Copies the snippet's "gufo" objects into the file, replacing only those (OpenCode, Cline, OpenClaw).</summary>
    private static bool MergeProvider(JsonObject root, JsonObject add)
    {
        bool replaced = false;
        void Walk(JsonObject to, JsonObject from)
        {
            foreach (var (key, value) in from.ToList())
            {
                if (key == AgentApps.Provider)
                {
                    replaced |= to.ContainsKey(key);
                    to[key] = value!.DeepClone();
                }
                else if (value is JsonObject child && child.ContainsKey(AgentApps.Provider) || value is JsonObject c2 && HasGufo(c2))
                {
                    if (to[key] is not JsonObject target)
                    {
                        if (to.ContainsKey(key)) throw new InvalidDataException($"its \"{key}\" isn't the kind of entry Gufo Manager expects");
                        target = new JsonObject();
                        to[key] = target;
                    }
                    Walk(target, (JsonObject)value!);
                }
                else if (!to.ContainsKey(key)) to[key] = value?.DeepClone();   // e.g. Cline's "version" in a new file
            }
        }
        Walk(root, add);
        return replaced;
    }

    private static bool HasGufo(JsonObject o) => o.Any(kv => kv.Key == AgentApps.Provider || kv.Value is JsonObject c && HasGufo(c));

    /// <summary>Copilot's providers.json: the provider named gufo and the models it serves are replaced; others stay.</summary>
    private static bool MergeCopilot(JsonObject root, JsonObject add)
    {
        bool replaced = false;
        foreach (var (list, key) in new[] { ("providers", "name"), ("models", "provider") })
        {
            if (root[list] is not JsonArray arr)
            {
                if (root.ContainsKey(list)) throw new InvalidDataException($"its \"{list}\" isn't a list");
                arr = new JsonArray();
                root[list] = arr;
            }
            foreach (var old in arr.Where(n => n?[key]?.GetValueKind() == JsonValueKind.String && n[key]!.GetValue<string>() == AgentApps.Provider).ToList())
            {
                arr.Remove(old);
                replaced = true;
            }
            foreach (var n in add[list]!.AsArray()) arr.Add(n!.DeepClone());
        }
        return replaced;
    }

    /// <summary>Whether the two differ only in Gufo's own entries.</summary>
    public static bool OnlyGufoChanged(string appId, JsonNode before, JsonNode after) =>
        JsonNode.DeepEquals(WithoutGufo(appId, before.DeepClone()), WithoutGufo(appId, after.DeepClone()));

    private static JsonNode WithoutGufo(string appId, JsonNode n)
    {
        if (n is not JsonObject o) return n;
        if (appId == "copilot")
        {
            foreach (var (list, key) in new[] { ("providers", "name"), ("models", "provider") })
                if (o[list] is JsonArray arr)
                {
                    foreach (var g in arr.Where(x => x?[key]?.GetValueKind() == JsonValueKind.String && x[key]!.GetValue<string>() == AgentApps.Provider).ToList()) arr.Remove(g);
                    if (arr.Count == 0) o.Remove(list);
                }
            return o;
        }
        void Strip(JsonObject x)
        {
            x.Remove(AgentApps.Provider);
            foreach (var (k, v) in x.ToList())
                if (v is JsonObject c) { Strip(c); if (c.Count == 0) x.Remove(k); }
        }
        Strip(o);
        o.Remove("version");   // Cline's, added to a new file
        return o;
    }

    /// <summary>The gufo part as it will be written, for the preview.</summary>
    private static string GufoPart(string appId, JsonObject root)
    {
        if (appId == "copilot")
        {
            JsonNode?[] Gufo(string list, string key) => (root[list] as JsonArray)?.Where(p => p?[key]?.ToString() == AgentApps.Provider).Select(p => p!.DeepClone()).ToArray() ?? [];
            var providers = Gufo("providers", "name");
            var models = Gufo("models", "provider");
            return providers.Length + models.Length == 0 ? ""
                : new JsonObject { ["providers"] = new JsonArray(providers), ["models"] = new JsonArray(models) }.ToJsonString(Mcp.McpJson.Indented);
        }
        JsonNode? Find(JsonObject x) => x[AgentApps.Provider] ?? x.Select(kv => kv.Value is JsonObject c ? Find(c) : null).FirstOrDefault(f => f is not null);
        return Find(root)?.ToJsonString(Mcp.McpJson.Indented) ?? "";
    }
}
