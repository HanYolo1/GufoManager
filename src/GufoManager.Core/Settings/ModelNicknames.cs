namespace GufoManager.Core.Settings;

/// <summary>
/// 0.59.2: short names people give models ("TBrill 2.0 Q8" for a long GGUF file name). Shown on server cards, in the
/// sidebar, in Usage and in notifications; the Models page shows the full name with the nickname beside it. Kept in
/// settings (so the backup and move-to-a-new-PC file carry them), never by renaming a file. Apps and the API still
/// use the name the server answers to.
/// </summary>
public static class ModelNicknames
{
    /// <summary>The longest nickname kept; longer ones are cut.</summary>
    public const int MaxLength = 48;

    /// <summary>The key for a model: its install id, Hugging Face repository or GGUF path, case and spacing aside.</summary>
    public static string Key(string model) => model.Trim().Replace('/', '\\').ToLowerInvariant();

    public static string? For(AppSettings s, string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return null;
        return s.ModelNicknames.TryGetValue(Key(model), out var n) && !string.IsNullOrWhiteSpace(n) ? n : null;
    }

    /// <summary>Sets the nickname; empty or whitespace removes it (the model shows its own name again).</summary>
    public static void Set(AppSettings s, string model, string? nickname)
    {
        var n = (nickname ?? "").Trim();
        if (n.Length > MaxLength) n = n[..MaxLength].TrimEnd();
        if (n.Length == 0) s.ModelNicknames.Remove(Key(model));
        else s.ModelNicknames[Key(model)] = n;
    }
}
