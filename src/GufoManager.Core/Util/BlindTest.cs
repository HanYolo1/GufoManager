namespace GufoManager.Core.Util;

/// <summary>
/// 0.54.0: a blind A/B test in Test chat. Two answers are shown as "A" and "B" in a random order, without who
/// answered or how fast; after a vote, both are revealed and the vote is counted. Votes live only in this session.
/// </summary>
public sealed class BlindTally
{
    private readonly Dictionary<string, int> _wins = new(StringComparer.Ordinal);
    public int Ties { get; private set; }
    public int Votes { get; private set; }

    /// <summary>Whether the first answer shown (A) is the first one given; random unless a test fixes it.</summary>
    public static bool FirstIsA(Random? random = null) => (random ?? Random.Shared).Next(2) == 0;

    /// <param name="choice">"A", "B" or "same".</param>
    /// <param name="a">Who answer A was.</param>
    /// <param name="b">Who answer B was.</param>
    public void Vote(string choice, string a, string b)
    {
        Votes++;
        _wins.TryAdd(a, 0);
        _wins.TryAdd(b, 0);
        switch (choice)
        {
            case "A": _wins[a]++; break;
            case "B": _wins[b]++; break;
            default: Ties++; break;
        }
    }

    /// <summary>"Blind votes so far: Qwen4 3, Other 1, about the same 1."</summary>
    public string Summary() =>
        Votes == 0 ? "" : "Blind votes so far: " + string.Join(", ", _wins.OrderByDescending(w => w.Value).Select(w => $"{w.Key} {w.Value}"))
                          + (Ties > 0 ? $", about the same {Ties}" : "") + ".";
}
