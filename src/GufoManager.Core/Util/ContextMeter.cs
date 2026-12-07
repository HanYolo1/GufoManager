namespace GufoManager.Core.Util;

/// <summary>
/// The context meter on a text server's card: how much of the context window the last request filled (its prompt
/// plus its answer), from Gufo's log. Near the limit, longer conversations get cut or refused.
/// </summary>
public static class ContextMeter
{
    /// <summary>From this share of the context on, the meter warns.</summary>
    public const double WarnAt = 0.85;

    /// <summary>"Last request: 41k of 128k context (32%)", or null when there's nothing to show.</summary>
    public static (string Text, bool NearLimit)? Describe(FinishedRequest? last, int? context)
    {
        if (last?.PromptTokens is not { } prompt || context is not > 0) return null;
        var used = prompt + (last.GeneratedTokens ?? 0);
        var share = (double)used / context.Value;
        bool near = share >= WarnAt;
        var text = $"Last request: {Display.ContextShort(Round(used))} of {Display.ContextShort(context.Value)} context ({Math.Min(share, 1):P0})" +
                   (near ? ". Close to the limit: longer conversations get cut or refused; a larger context needs more GPU memory" : "");
        return (text, near);
    }

    // Shown like the context setting ("41k"), so round to a whole k above 10k.
    private static int Round(int tokens) => tokens >= 10_240 ? (tokens + 512) / 1024 * 1024 : tokens;
}
