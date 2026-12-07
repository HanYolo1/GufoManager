using GufoManager.Core.Servers;

namespace GufoManager.Core.Util;

/// <summary>Which Gufo server does which job for an agent harness. Any role can be missing.</summary>
/// <param name="Main">The text server the harness thinks with.</param>
/// <param name="Second">Another text server, for Hermes' side tasks (and as a second chat model in Continue).</param>
public sealed record HarnessRoles(DirectoryServer? Main, DirectoryServer? Second, DirectoryServer? Embed, DirectoryServer? Rerank, DirectoryServer? Asr)
{
    public bool IsEmpty => Main is null && Embed is null && Rerank is null && Asr is null;

    /// <summary>
    /// The roles from a set of servers: the main text server (by id, else the first text server), the next text
    /// server, and the first embeddings, reranker and speech-to-text servers. Gufo Manager only lays out what
    /// exists; which model a request goes to stays the harness's choice.
    /// </summary>
    public static HarnessRoles Pick(IEnumerable<DirectoryServer> servers, string? mainId)
    {
        var list = servers.OrderBy(s => s.Port).ToList();
        var text = list.Where(s => s.Kind == ServerKind.Llm.Subcommand()).ToList();
        var main = text.FirstOrDefault(s => s.Id is not null && s.Id == mainId) ?? text.FirstOrDefault();
        DirectoryServer? First(ServerKind k) => list.FirstOrDefault(s => s.Kind == k.Subcommand());
        return new HarnessRoles(main, text.FirstOrDefault(s => s != main), First(ServerKind.Embedding), First(ServerKind.Rerank), First(ServerKind.Asr));
    }
}

/// <summary>
/// Role-to-model settings for harnesses whose config supports several models, checked against their docs on
/// 6 Dec 2026. Hermes (config.yaml in %LOCALAPPDATA%\hermes on Windows, ~/.hermes elsewhere): model (main), auxiliary.&lt;task&gt; with its own base_url, api_key
/// and model (side tasks), delegation (subagents), stt with STT_OPENAI_BASE_URL; it has no embeddings or
/// reranker setting. Continue (config.yaml): models with roles chat / edit / apply / embed / rerank; its
/// "openai" provider embeds at apiBase + "embeddings", its "cohere" provider reranks at apiBase + "rerank",
/// which Gufo's reranker answers at /v2/rerank (Cohere's format). VS Code's Custom Endpoint takes one model,
/// so it keeps the single-model values.
/// </summary>
public static class HarnessSetup
{
    /// <summary>Hermes side tasks that run on the second text model (the user's choice, 6 Dec 2026: subagents stay on the main model).</summary>
    public static readonly string[] HermesSideTasks = { "compression", "title_generation", "session_search" };

    private static string Q(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    public static string Hermes(HarnessRoles r, string source)
    {
        var l = new List<string> { $"# Gufo servers for Hermes ({source}). Merge into its config.yaml (on Windows in %LOCALAPPDATA%\\hermes)." };
        if (r.Main is { } m)
        {
            l.Add("model:");
            l.Add("  provider: custom");
            l.Add($"  base_url: {Q(m.BaseUrl)}");
            l.Add($"  default: {Q(m.Model)}");
            l.Add($"  api_key: {Q(AppSnippets.ApiKey)}");
        }
        if (r.Second is { } f)
        {
            l.Add($"# Side tasks on the second text model ({f.Name}). Subagents (delegation) stay on the main model.");
            l.Add("auxiliary:");
            foreach (var task in HermesSideTasks)
            {
                l.Add($"  {task}:");
                l.Add($"    base_url: {Q(f.BaseUrl)}");
                l.Add($"    api_key: {Q(AppSnippets.ApiKey)}");
                l.Add($"    model: {Q(f.Model)}");
            }
        }
        if (r.Asr is { } a)
        {
            l.Add("stt:");
            l.Add("  enabled: true");
            l.Add("  provider: openai");
            l.Add("  openai:");
            l.Add($"    model: {Q(a.Model)}");
            l.Add("# And in the .env beside it, for speech to text:");
            l.Add($"#   STT_OPENAI_BASE_URL={a.BaseUrl}");
            l.Add($"#   VOICE_TOOLS_OPENAI_KEY={AppSnippets.ApiKey}");
        }
        if (r.Embed is not null || r.Rerank is not null)
            l.Add("# Embeddings and reranker servers are left out: Hermes has no setting for them.");
        return string.Join("\r\n", l);
    }

    public static string Continue(HarnessRoles r, string source)
    {
        var l = new List<string> { $"# Gufo servers for Continue ({source}). The models: list for config.yaml.", "models:" };
        void Model(DirectoryServer s, string provider, string apiBase, string[] roles, bool tools)
        {
            l.Add($"  - name: {Q(s.Model + " (Gufo)")}");
            l.Add($"    provider: {provider}");
            l.Add($"    model: {Q(s.Model)}");
            l.Add($"    apiBase: {Q(apiBase)}");
            l.Add($"    apiKey: {Q(AppSnippets.ApiKey)}");
            l.Add("    roles:");
            foreach (var role in roles) l.Add($"      - {role}");
            if (tools) { l.Add("    capabilities:"); l.Add("      - tool_use"); }
        }
        string Slash(string u) => u.EndsWith('/') ? u : u + "/";
        if (r.Main is { } m) Model(m, "openai", Slash(m.BaseUrl), new[] { "chat", "edit", "apply" }, true);
        if (r.Second is { } f) Model(f, "openai", Slash(f.BaseUrl), new[] { "chat", "edit", "apply" }, true);
        if (r.Embed is { } e) Model(e, "openai", Slash(e.BaseUrl), new[] { "embed" }, false);
        // Gufo's reranker answers Cohere's /v2/rerank; Continue's cohere provider posts to apiBase + "rerank".
        if (r.Rerank is { } k) Model(k, "cohere", $"http://127.0.0.1:{k.Port}/v2/", new[] { "rerank" }, false);
        return string.Join("\r\n", l);
    }
}
