using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>0.54.0: the blind A/B tally.</summary>
public sealed class BlindTallyTests
{
    [Fact]
    public void Votes_count_for_who_gave_the_answer_not_its_letter()
    {
        var t = new BlindTally();
        Assert.Equal("", t.Summary());
        t.Vote("A", "Coding", "Chat");
        t.Vote("B", "Chat", "Coding");
        t.Vote("same", "Coding", "Chat");
        Assert.Equal("Blind votes so far: Coding 2, Chat 0, about the same 1.", t.Summary());
    }

    [Fact]
    public void The_order_is_random()
    {
        var r = new Random(7);
        var firsts = Enumerable.Range(0, 200).Select(_ => BlindTally.FirstIsA(r)).ToList();
        Assert.Contains(true, firsts);
        Assert.Contains(false, firsts);
    }
}
