using GufoManager.Core.Servers;

namespace GufoManager.Tests;

/// <summary>Ideas: load times, measured or estimated from the setups that loaded on this PC.</summary>
public class LoadTimesTests
{
    private const long GiB = 1L << 30;

    [Fact]
    public void Unmeasured_setups_get_an_estimate_from_the_measured_ones()
    {
        var rate = LoadTimes.SecondsPerGb(new[] { (10 * GiB, 20), (30 * GiB, 60), (0L, 99), (5 * GiB, 0) });
        Assert.Equal(2.0, rate!.Value, 3);
        Assert.Equal((40, false), LoadTimes.One(20 * GiB, 40, rate));
        Assert.Equal((36, true), LoadTimes.One(18 * GiB, 0, rate));
        Assert.Equal((0, false), LoadTimes.One(18 * GiB, 0, null));
        Assert.Null(LoadTimes.SecondsPerGb(Array.Empty<(long, int)>()));
    }

    [Fact]
    public void A_profile_sums_its_setups_and_says_when_it_guessed()
    {
        Assert.Equal((70, true), LoadTimes.Sum(new[] { (10 * GiB, 30), (20 * GiB, 0) }, 2.0));
        Assert.Equal((30, false), LoadTimes.Sum(new[] { (10 * GiB, 30) }, null));
        Assert.Equal((0, false), LoadTimes.Sum(new[] { (10 * GiB, 30), (20 * GiB, 0) }, null));
        Assert.Equal("Loads in roughly 70 s", LoadTimes.Text(70, true));
        Assert.Equal("Loads in about 2 min", LoadTimes.Text(130));
        Assert.Equal("", LoadTimes.Text(0));
    }

    [Fact]
    public void Spans_read_as_words()
    {
        Assert.Equal("less than a minute", GufoManager.Core.Util.Format.Span(TimeSpan.FromSeconds(40)));
        Assert.Equal("12 min", GufoManager.Core.Util.Format.Span(TimeSpan.FromMinutes(12.5)));
        Assert.Equal("2 h 5 min", GufoManager.Core.Util.Format.Span(TimeSpan.FromMinutes(125)));
        Assert.Equal("3 h", GufoManager.Core.Util.Format.Span(TimeSpan.FromHours(3)));
        Assert.Equal("1 day", GufoManager.Core.Util.Format.Span(TimeSpan.FromHours(30)));
        Assert.Equal("3 days", GufoManager.Core.Util.Format.Span(TimeSpan.FromDays(3.2)));
    }
}
