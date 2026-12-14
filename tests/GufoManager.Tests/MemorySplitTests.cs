using GufoManager.Core.Util;
using Xunit;

namespace GufoManager.Tests;

/// <summary>0.40.0: the memory split advisor.</summary>
public class MemorySplitTests
{
    private const long GB = 1L << 30;
    private static readonly long Windows = (long)(31.6 * GB);

    [Fact]
    public void Says_the_current_split()
    {
        var a = MemorySplit.Advise(96 * GB, Windows, new[] { ("Text", 45 * GB) }, 0);
        Assert.Contains("96.0 GB to itself", a.Current);
        Assert.Contains("borrow up to 15.8 GB", a.Current);
    }

    [Fact]
    public void Suggests_a_smaller_share_when_the_servers_need_much_less()
    {
        var a = MemorySplit.Advise(96 * GB, Windows, new[] { ("Text", 40 * GB), ("Speech", 5 * GB) }, 0);
        Assert.Equal(64 * GB, a.SuggestBytes);
        Assert.Contains("A 64.0 GB GPU share would still fit them", a.Verdict);
        Assert.Contains("63.6 GB instead of 31.6 GB", a.Verdict);
    }

    [Fact]
    public void Says_it_suits_when_there_is_nothing_to_gain()
    {
        var a = MemorySplit.Advise(96 * GB, Windows, new[] { ("Text", 70 * GB) }, 0);
        Assert.Null(a.SuggestBytes);
        Assert.Contains("suits your servers", a.Verdict);
    }

    [Fact]
    public void Suggests_a_larger_share_when_servers_spill_into_windows()
    {
        var a = MemorySplit.Advise(32 * GB, 96 * GB, new[] { ("Text", 57 * GB) }, 1);
        Assert.Equal(96 * GB, a.SuggestBytes);   // 57 + 15% = 65.6, so 96 (64 is too small)
        Assert.Contains("A 96.0 GB GPU share fits them", a.Verdict);
        Assert.Contains("1 server hasn't run here yet, so it's left out", a.Verdict);
    }

    [Fact]
    public void Says_servers_not_yet_measured_in_plain_words()
    {
        var a = MemorySplit.Advise(32 * GB, 96 * GB, new[] { ("Text", 57 * GB) }, 3);
        Assert.Contains("3 servers haven't run here yet, so they're left out", a.Verdict);
    }

    [Fact]
    public void Never_suggests_leaving_windows_too_little()
    {
        var a = MemorySplit.Advise(96 * GB, Windows, new[] { ("Text", 100 * GB) }, 0);
        Assert.Null(a.SuggestBytes);
        Assert.Contains("No larger GPU share leaves Windows enough", a.Verdict);
    }

    [Fact]
    public void Waits_for_measurements_and_for_a_known_split()
    {
        Assert.Contains("Once your servers have run", MemorySplit.Advise(96 * GB, Windows, Array.Empty<(string, long)>(), 2).Verdict);
        Assert.Equal("", MemorySplit.Advise(0, Windows, new[] { ("Text", 40 * GB) }, 0).Verdict);
    }
}
