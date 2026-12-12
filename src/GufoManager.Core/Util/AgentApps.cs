using System.Text.Json.Nodes;
using GufoManager.Core.Mcp;

namespace GufoManager.Core.Util;

/// <summary>
/// Model settings for coding-agent apps that keep a model's limits in their own config (0.33.0). Each entry gives
/// the server's real context window and a reply limit, so the app compacts before the window ends instead of
/// guessing (most assume 128,000 or 200,000 tokens and an 8,192 or 32,000-token reply for a model they don't know).
/// The shapes are the ones the Harness Leaderboard (harness-hub on Hugging Face) runs these apps with, checked
/// 12 Dec 2026: Copilot CLI 1.0.109 (also used by the GitHub Copilot app), OpenCode 2.2.6, Cline 3.0.74,
/// OpenClaw 2026.11.1. Gufo needs no key, so "none" stands in where an app wants one.
/// </summary>
public static class AgentApps
{
    public const string Provider = "gufo";

    /// <summary>
    /// The longest reply to allow: a quarter of the window, at most 32,768 tokens and at least 1,024, so a long
    /// answer never leaves too little room for the conversation (and Copilot refuses a limit that fills the window).
    /// </summary>
    public static int ReplyLimit(int context) => Math.Clamp(context / 4, Math.Min(1024, context), 32768);

    private static string Json(JsonNode n) => n.ToJsonString(McpJson.Indented).Replace("\n", "\r\n");

    /// <summary>~/.copilot/providers.json: bring-your-own-key, so no GitHub sign-in or plan is needed. Pick the model as gufo/&lt;model&gt;.</summary>
    public static string Copilot(string baseUrl, string model, int context) => Json(new JsonObject
    {
        ["providers"] = new JsonArray(new JsonObject
        {
            ["name"] = Provider, ["type"] = "openai", ["wireApi"] = "completions", ["baseUrl"] = baseUrl, ["apiKey"] = AppSnippets.ApiKey,
        }),
        ["models"] = new JsonArray(new JsonObject
        {
            ["id"] = model, ["provider"] = Provider,
            ["maxContextWindowTokens"] = context, ["maxPromptTokens"] = context, ["maxOutputTokens"] = ReplyLimit(context),
            ["capabilities"] = new JsonObject { ["supports"] = new JsonObject { ["vision"] = false } },
        }),
    });

    /// <summary>OpenCode 2's opencode.json (~/.config/opencode): an OpenAI-compatible provider with the model's limits. Pick it as gufo/&lt;model&gt;.</summary>
    public static string OpenCode(string baseUrl, string model, int context) => Json(new JsonObject
    {
        ["providers"] = new JsonObject
        {
            [Provider] = new JsonObject
            {
                ["name"] = "Gufo",
                ["package"] = "@opencode/ai/providers/openai-compatible",
                ["settings"] = new JsonObject { ["baseURL"] = baseUrl },
                ["models"] = new JsonObject
                {
                    [model] = new JsonObject
                    {
                        ["limit"] = new JsonObject { ["context"] = context, ["output"] = ReplyLimit(context) },
                        ["capabilities"] = new JsonObject { ["input"] = new JsonArray("text") },
                    },
                },
            },
        },
    });

    /// <summary>Cline's models.json (~/.cline/data/settings): a provider of its own with the model's entry, then picked in Cline.</summary>
    public static string Cline(string baseUrl, string model, int context) => Json(new JsonObject
    {
        ["version"] = 1,
        ["providers"] = new JsonObject
        {
            [Provider] = new JsonObject
            {
                ["provider"] = new JsonObject { ["name"] = "Gufo", ["baseUrl"] = baseUrl, ["protocol"] = "openai-chat" },
                ["models"] = new JsonObject
                {
                    [model] = new JsonObject
                    {
                        ["id"] = model, ["name"] = model + " (Gufo)",
                        ["contextWindow"] = context, ["maxInputTokens"] = context, ["maxTokens"] = ReplyLimit(context),
                        ["capabilities"] = new JsonArray("tools", "reasoning"),
                    },
                },
            },
        },
    });

    /// <summary>
    /// OpenClaw's openclaw.json (~/.openclaw): a Chat Completions provider. As shipped, OpenClaw sends a model's
    /// earlier reasoning back only to providers it knows; requiresReasoningContentOnAssistantMessages makes it send
    /// it to Gufo too (Gufo streams it as reasoning_content), which thinking models need to keep their train of thought.
    /// </summary>
    public static string OpenClaw(string baseUrl, string model, int context) => Json(new JsonObject
    {
        ["models"] = new JsonObject
        {
            ["providers"] = new JsonObject
            {
                [Provider] = new JsonObject
                {
                    ["baseUrl"] = baseUrl,
                    ["api"] = "openai-completions",
                    ["apiKey"] = AppSnippets.ApiKey,
                    ["models"] = new JsonArray(new JsonObject
                    {
                        ["id"] = model, ["name"] = model + " (Gufo)", ["reasoning"] = true,
                        ["compat"] = new JsonObject
                        {
                            ["supportsDeveloperRole"] = false,
                            ["supportsReasoningEffort"] = true,
                            ["requiresReasoningContentOnAssistantMessages"] = true,
                        },
                        ["maxTokens"] = ReplyLimit(context), ["contextWindow"] = context, ["input"] = new JsonArray("text"),
                    }),
                },
            },
        },
    });
}
