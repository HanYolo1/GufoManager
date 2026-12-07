namespace GufoManager.Core.Util;

/// <summary>
/// Ctrl+K command search: which titles match what's typed. Every word typed must start a word of the title (any
/// case), so "st al" finds "Stop all servers..." and "mod" finds "Go to Models". Titles whose first word matches come
/// first, then the rest in their given order.
/// </summary>
public static class CommandSearch
{
    public static IReadOnlyList<int> Rank(IReadOnlyList<string> titles, string query)
    {
        var words = Words(query);
        if (words.Length == 0) return Enumerable.Range(0, titles.Count).ToList();
        return titles.Select((t, i) => (i, w: Words(t)))
            .Where(x => words.All(q => x.w.Any(w => w.StartsWith(q, StringComparison.OrdinalIgnoreCase))))
            .OrderBy(x => x.w.Length > 0 && x.w[0].StartsWith(words[0], StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .Select(x => x.i).ToList();
    }

    private static string[] Words(string s) =>
        s.Split(new[] { ' ', '.', ',', ':', '(', ')', '/', '-', '·' }, StringSplitOptions.RemoveEmptyEntries);
}
