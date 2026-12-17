using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GufoManager.Core.Mcp;

/// <summary>
/// Adding Gufo Manager's MCP server to LM Studio (mcp.json) and Continue (config.yaml) in one click, like Hermes:
/// a plan with the file's new text and the entry before and after (tokens hidden), so the app can show it first.
/// Only Gufo Manager's own entry changes; an entry that matches is AlreadyThere; a file it can't change safely is
/// CantMerge and left alone.
/// </summary>
public static class McpAppFiles
{
    /// <summary>LM Studio's folder: the path in ~/.lmstudio-home-pointer when LM Studio moved it, otherwise ~/.lmstudio.</summary>
    public static string LmStudioHome(string home, Func<string, string?>? read = null)
    {
        read ??= p => File.Exists(p) ? File.ReadAllText(p) : null;
        try
        {
            if (read(Path.Combine(home, ".lmstudio-home-pointer"))?.Trim() is { Length: > 0 } moved && Path.IsPathFullyQualified(moved)) return moved;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Path.Combine(home, ".lmstudio");
    }

    public static string LmStudioConfigPath => Path.Combine(LmStudioHome(McpClientConfig.Home), "mcp.json");
    public static string ContinueHome => Path.Combine(McpClientConfig.Home, ".continue");
    public static string ContinueConfigPath => Path.Combine(ContinueHome, "config.yaml");

    /// <summary>The settings Gufo Manager writes in its LM Studio entry; others in it are kept.</summary>
    private static readonly string[] JsonOwned = { "url", "command", "args", "headers" };

    /// <summary>LM Studio's mcp.json with Gufo Manager's entry added or brought up to date. Comments are allowed in the file but not kept.</summary>
    public static McpClientConfig.McpFilePlan PlanLmStudio(string? existing, McpConnection c)
    {
        var mine = McpClientConfig.LmStudioEntry(c);
        var newEntry = McpClientConfig.HideTokens(mine.ToJsonString(McpJson.Indented));
        JsonObject root;
        if (string.IsNullOrWhiteSpace(existing)) root = new JsonObject();
        else
        {
            try
            {
                if (JsonNode.Parse(existing, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, AllowDuplicateProperties = false }) is not JsonObject o)
                    return new(McpClientConfig.HermesChange.CantMerge, null, null, newEntry);
                root = o;
            }
            catch (JsonException) { return new(McpClientConfig.HermesChange.CantMerge, null, null, newEntry); }
        }
        root["mcpServers"] ??= new JsonObject();
        if (root["mcpServers"] is not JsonObject servers) return new(McpClientConfig.HermesChange.CantMerge, null, null, newEntry);

        if (servers[McpClientConfig.Key] is null)
        {
            servers[McpClientConfig.Key] = mine;
            return new(McpClientConfig.HermesChange.Added, root.ToJsonString(McpJson.Indented), null, newEntry);
        }
        if (servers[McpClientConfig.Key] is not JsonObject old) return new(McpClientConfig.HermesChange.CantMerge, null, null, newEntry);
        var oldEntry = McpClientConfig.HideTokens(old.ToJsonString(McpJson.Indented));
        if (old["headers"] is JsonObject h && h.Any(kv => !kv.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)))
            return new(McpClientConfig.HermesChange.CantMerge, null, oldEntry, newEntry);

        // The entry after: Gufo Manager's settings, then the entry's own others (such as LM Studio's "disabled").
        var after = (JsonObject)mine.DeepClone();
        foreach (var (k, v) in old) if (!JsonOwned.Contains(k)) after[k] = v?.DeepClone();
        if (JsonNode.DeepEquals(after, old)) return new(McpClientConfig.HermesChange.AlreadyThere, null, oldEntry, oldEntry);
        servers[McpClientConfig.Key] = after;
        return new(McpClientConfig.HermesChange.Updated, root.ToJsonString(McpJson.Indented), oldEntry, McpClientConfig.HideTokens(after.ToJsonString(McpJson.Indented)));
    }

    private static readonly Regex SectionLine = new(@"^mcpServers\s*:\s*(#.*)?$");
    private static readonly Regex AnySection = new(@"^mcpServers\s*:", RegexOptions.Multiline);
    private static readonly string[] YamlOwned = { "name", "type", "url", "command", "args", "requestOptions" };

    /// <summary>Gufo Manager's item for Continue's mcpServers list, indented by 2 ("  - name: ..."), from <see cref="McpClientConfig.Continue"/>.</summary>
    private static List<string> ContinueItem(McpConnection c)
    {
        var all = McpClientConfig.Continue(c).Split('\n').ToList();
        return all.Skip(all.IndexOf("mcpServers:") + 1).ToList();
    }

    private static int Depth(string l) => l.Length - l.TrimStart(' ').Length;
    private static bool Blank(string l) => l.Trim().Length == 0 || l.TrimStart().StartsWith('#');

    /// <summary>
    /// Continue's config.yaml with Gufo Manager's item ("name: Gufo Manager") in its mcpServers list: added at the end
    /// of the list (or a new list at the end of the file), or brought up to date, keeping the item's other settings
    /// (such as env or connectionTimeout). Written on one line, indented with tabs, or not a list: CantMerge.
    /// </summary>
    public static McpClientConfig.McpFilePlan PlanContinue(string existing, McpConnection c)
    {
        var nl = existing.Contains("\r\n") ? "\r\n" : "\n";
        var item = ContinueItem(c);
        string Show(IEnumerable<string> ls, int d) => McpClientConfig.HideTokens(string.Join("\n", ls.Select(l => l.Length >= d ? l[d..] : l.TrimStart())));
        var newEntry = Show(item, 2);
        McpClientConfig.McpFilePlan Cant(string? old = null) => new(McpClientConfig.HermesChange.CantMerge, null, old, newEntry);

        if (!AnySection.IsMatch(existing))
        {
            var start = existing.Length == 0 || existing.EndsWith('\n') ? "" : nl;
            return new(McpClientConfig.HermesChange.Added, existing + start + "mcpServers:" + nl + string.Join(nl, item) + nl, null, newEntry);
        }
        var lines = existing.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        int at = lines.FindIndex(l => SectionLine.IsMatch(l));
        if (at < 0 || lines.Count(l => AnySection.IsMatch(l)) > 1) return Cant();
        int end = at + 1;
        while (end < lines.Count && (lines[end].Length == 0 || lines[end][0] is ' ' or '\t' or '#' || lines[end].StartsWith('-'))) end++;
        while (end > at + 1 && lines[end - 1].Trim().Length == 0) end--;
        var body = Enumerable.Range(at + 1, end - at - 1).Where(i => !Blank(lines[i])).ToList();
        if (body.Any(i => lines[i].Contains('\t'))) return Cant();
        int d = body.Count == 0 ? 2 : body.Min(i => Depth(lines[i]));
        if (body.Count > 0 && !lines[body[0]].TrimStart().StartsWith('-')) return Cant();   // a map, not a list
        bool IsItemStart(int i) => !Blank(lines[i]) && Depth(lines[i]) == d && (lines[i].TrimStart() == "-" || lines[i].TrimStart().StartsWith("- ", StringComparison.Ordinal));
        var reindented = item.Select(l => new string(' ', Math.Max(0, Depth(l) - 2 + d)) + l.TrimStart()).ToList();

        // Find Gufo Manager's item by its name.
        var starts = Enumerable.Range(at + 1, end - at - 1).Where(IsItemStart).ToList();
        int s = -1, e = -1;
        foreach (var i in starts)
        {
            int stop = i + 1;
            while (stop < end && !IsItemStart(stop) && (Blank(lines[stop]) || Depth(lines[stop]) > d)) stop++;
            while (stop > i + 1 && lines[stop - 1].Trim().Length == 0) stop--;
            if (Enumerable.Range(i, stop - i).Any(k => Regex.IsMatch(lines[k].Trim().TrimStart('-').Trim(), @"^name\s*:\s*['""]?Gufo Manager['""]?\s*(#.*)?$"))) { s = i; e = stop; break; }
        }
        if (s < 0)
        {
            lines.InsertRange(end, reindented);
            return new(McpClientConfig.HermesChange.Added, string.Join(nl, lines), null, newEntry);
        }

        // The item's settings, split into Gufo Manager's (with their deeper lines) and the rest. "- key: v" counts as a setting.
        var flat = Enumerable.Range(s, e - s).Select(k => k == s ? new string(' ', d + 2) + lines[k].TrimStart()[1..].TrimStart() : lines[k]).ToList();
        var oldEntry = Show(Enumerable.Range(s, e - s).Select(k => lines[k]), d);
        int setting = d + 2;
        if (flat.Any(l => !Blank(l) && Depth(l) < setting)) return Cant(oldEntry);
        var owned = new List<string>(); var kept = new List<string>(); bool inOwned = false;
        foreach (var l in flat)
        {
            if (!Blank(l) && Depth(l) == setting)
            {
                var m = Regex.Match(l.Trim(), @"^['""]?([A-Za-z_]+)['""]?\s*:");
                if (!m.Success) return Cant(oldEntry);
                inOwned = YamlOwned.Contains(m.Groups[1].Value);
            }
            (inOwned ? owned : kept).Add(l);
        }
        static string Norm(IEnumerable<string> ls) => string.Join("\n", ls.Select(l => l.Trim().TrimStart('-').Trim()).Where(t => t.Length > 0 && !t.StartsWith('#'))
            .Select(t => Regex.Replace(t, @"['""]", "")));
        if (Norm(owned) == Norm(reindented)) return new(McpClientConfig.HermesChange.AlreadyThere, null, oldEntry, oldEntry);
        var replaced = reindented.Concat(kept).ToList();
        lines.RemoveRange(s, e - s);
        lines.InsertRange(s, replaced);
        return new(McpClientConfig.HermesChange.Updated, string.Join(nl, lines), oldEntry, Show(replaced, d));
    }
}
