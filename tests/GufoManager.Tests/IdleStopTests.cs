using GufoManager.Core.Servers;
using Xunit;

namespace GufoManager.Tests;

public class IdleStopTests
{
    private static readonly DateTime Start = new(2026, 12, 5, 16, 0, 0);

    [Fact]
    public void Off_never_stops() =>
        Assert.False(IdleStop.Due(0, Start.AddDays(1), false, Start));

    [Fact]
    public void Stops_after_the_time_with_no_use_since_start() =>
        Assert.True(IdleStop.Due(30, Start.AddMinutes(30), false, Start, null, null));

    [Fact]
    public void A_connection_or_a_log_line_restarts_the_clock()
    {
        Assert.False(IdleStop.Due(30, Start.AddMinutes(40), false, Start, Start.AddMinutes(20), null));
        Assert.False(IdleStop.Due(30, Start.AddMinutes(40), false, Start, null, Start.AddMinutes(15)));
        Assert.True(IdleStop.Due(30, Start.AddMinutes(50), false, Start, Start.AddMinutes(20), Start.AddMinutes(15)));
    }

    [Fact]
    public void Never_while_connected() =>
        Assert.False(IdleStop.Due(15, Start.AddHours(3), true, Start));

    [Fact]
    public void Nothing_known_means_no_stop() =>
        Assert.False(IdleStop.Due(15, Start.AddHours(3), false, null, null, null));

    [Fact]
    public void An_old_log_from_an_earlier_run_does_not_count_against_a_new_start() =>
        Assert.False(IdleStop.Due(30, Start.AddMinutes(10), false, Start, null, Start.AddDays(-1)));

    [Fact]
    public void Choices_read_well()
    {
        Assert.Equal(new[] { "Never", "After 15 min unused", "After 30 min unused", "After 1 hour unused", "After 2 hours unused" },
            IdleStop.Choices.Select(IdleStop.Describe));
    }

    [Fact]
    public void Last_use_is_kept_per_port()
    {
        var u = new ServerUsers();
        u.Record(8081, new ServerUse(new Dictionary<int, int> { [5] = 1 }, 0), _ => "Hermes", Start);
        u.Record(8081, ServerUse.None, _ => "Hermes", Start.AddMinutes(1));
        Assert.Equal(Start, u.LastUsedAt(8081));
        Assert.Null(u.LastUsedAt(8082));
    }
}
