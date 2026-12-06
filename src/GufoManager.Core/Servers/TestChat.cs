using System.Net.Http.Json;
using System.Text.Json;

namespace GufoManager.Core.Servers;

/// <summary>One message of a test chat.</summary>
public sealed record ChatMessage(string Role, string Content);

/// <summary>A reply and what it took: tokens and time.</summary>
public sealed record ChatReply(string Text, int? PromptTokens, int? CompletionTokens, TimeSpan Took, string? Reasoning = null)
{
    public string Describe() =>
        (CompletionTokens is { } n ? $"{n:N0} tokens in {Took.TotalSeconds:N1} s" + (Took.TotalSeconds > 0 ? $", {n / Took.TotalSeconds:N1} tokens/s" : "") : $"{Took.TotalSeconds:N1} s") +
        (PromptTokens is { } p ? $"  ·  prompt {p:N0} tokens" : "");
}

/// <summary>
/// A quick chat with a running text server, to check it answers: OpenAI-style chat completions, not streamed.
/// </summary>
public sealed class TestChat
{
    public List<ChatMessage> Messages { get; } = new();

    /// <summary>The model a server serves (its /v1/models), or null when it doesn't answer.</summary>
    public static async Task<string?> ServedModelAsync(string baseUrl, CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var doc = JsonDocument.Parse(await http.GetStringAsync(baseUrl.TrimEnd('/') + "/models", ct).ConfigureAwait(false));
            return doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array && d.GetArrayLength() > 0 &&
                   d[0].TryGetProperty("id", out var id) ? id.GetString() : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>The reply's text, its reasoning (if the server returns it apart) and usage, from a chat completion.</summary>
    public static (string Text, string? Reasoning, int? Prompt, int? Completion) Read(JsonElement reply)
    {
        string text = "";
        string? reasoning = null;
        if (reply.TryGetProperty("choices", out var ch) && ch.ValueKind == JsonValueKind.Array && ch.GetArrayLength() > 0 &&
            ch[0].TryGetProperty("message", out var m))
        {
            if (m.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String) text = c.GetString() ?? "";
            foreach (var key in new[] { "reasoning_content", "reasoning" })
                if (m.TryGetProperty(key, out var r) && r.ValueKind == JsonValueKind.String && r.GetString() is { Length: > 0 } rs) { reasoning = rs; break; }
        }
        int? p = null, n = null;
        if (reply.TryGetProperty("usage", out var u))
        {
            if (u.TryGetProperty("prompt_tokens", out var pt) && pt.ValueKind == JsonValueKind.Number) p = pt.GetInt32();
            if (u.TryGetProperty("completion_tokens", out var ct) && ct.ValueKind == JsonValueKind.Number) n = ct.GetInt32();
        }
        return (text.Trim(), reasoning?.Trim(), p, n);
    }

    /// <summary>Sends the conversation plus <paramref name="text"/>; the reply is added to it.</summary>
    public async Task<ChatReply> SendAsync(string baseUrl, string model, string text, int maxTokens = 1024, CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        var messages = Messages.Append(new ChatMessage("user", text)).Select(m => new { role = m.Role, content = m.Content }).ToArray();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var resp = await http.PostAsJsonAsync(baseUrl.TrimEnd('/') + "/chat/completions",
            new { model, messages, max_tokens = maxTokens, stream = false }, ct).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        sw.Stop();
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"The server answered {(int)resp.StatusCode} {resp.ReasonPhrase}: {(body.Length > 300 ? body[..300] + "..." : body)}");
        using var doc = JsonDocument.Parse(body);
        var (reply, reasoning, p, n) = Read(doc.RootElement);
        Messages.Add(new ChatMessage("user", text));
        Messages.Add(new ChatMessage("assistant", reply));
        return new ChatReply(reply, p, n, sw.Elapsed, reasoning);
    }
}
