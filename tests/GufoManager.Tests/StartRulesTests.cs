using GufoManager.Core.Servers;

namespace GufoManager.Tests;

public class StartRulesTests
{
    private const long G = 1L << 30;
    private static readonly DateTime T = new(2026, 12, 22, 12, 0, 0);
    private static RunningModel M(string id, int gb, int minutesAgo, bool busy = false, bool hand = false, bool other = false) =>
        new(id, id.ToUpperInvariant(), gb * G, T.AddMinutes(-minutesAgo), busy, hand, other);
    private static string Ids(IEnumerable<RunningModel> m) => string.Join(",", m.Select(x => x.Id));

    [Theory]
    [InlineData(WhenFull.Ask)]
    [InlineData(WhenFull.StopLeastRecentlyUsed)]
    [InlineData(WhenFull.Refuse)]
    public void What_fits_starts_and_stops_nothing(WhenFull rule)
    {
        var d = StartRules.Decide("X", 10 * G, 10 * G, new[] { M("a", 30, 60) }, rule, true);
        Assert.Equal(StartVerdict.Start, d.Verdict);
        Assert.Empty(d.Stop);
    }

    [Fact]
    public void The_least_recently_used_stops_first_and_only_as_many_as_needed()
    {
        var group = new[] { M("new", 20, 1), M("old", 20, 90), M("mid", 20, 30) };
        var d = StartRules.Decide("X", 25 * G, 10 * G, group, WhenFull.StopLeastRecentlyUsed, false);
        Assert.Equal(StartVerdict.StopThenStart, d.Verdict);
        Assert.Equal("old", Ids(d.Stop));
        Assert.Equal("old,mid", Ids(StartRules.MakeRoom(35 * G, group, false)!));
    }

    [Fact]
    public void A_small_model_isnt_stopped_when_a_later_one_covers_it()
    {
        Assert.Equal("big", Ids(StartRules.MakeRoom(20 * G, new[] { M("small", 2, 90), M("big", 30, 10) }, false)!));
    }

    [Fact]
    public void Busy_shared_and_hand_started_models_are_never_stopped()
    {
        foreach (var m in new[] { M("a", 40, 90, busy: true), M("a", 40, 90, hand: true), M("a", 40, 90, other: true) })
        {
            var d = StartRules.Decide("X", 30 * G, 1 * G, new[] { m }, WhenFull.StopLeastRecentlyUsed, false);
            Assert.Equal(StartVerdict.Refuse, d.Verdict);
            Assert.Empty(d.Stop);
            Assert.NotEmpty(d.Reason);
        }
        // Allowed for hand-started ones only: the other two protections stay.
        Assert.Equal("a", Ids(StartRules.MakeRoom(30 * G, new[] { M("a", 40, 90, hand: true) }, true)!));
        Assert.Null(StartRules.MakeRoom(30 * G, new[] { M("a", 40, 90, busy: true, hand: true) }, true));
        Assert.Null(StartRules.MakeRoom(30 * G, new[] { M("a", 40, 90, hand: true, other: true) }, true));
    }

    [Fact]
    public void Nothing_stops_when_stopping_everything_allowed_wouldnt_be_enough()
    {
        var d = StartRules.Decide("X", 100 * G, 1 * G, new[] { M("a", 20, 90), M("b", 20, 10) }, WhenFull.StopLeastRecentlyUsed, true);
        Assert.Equal(StartVerdict.Refuse, d.Verdict);
        Assert.Empty(d.Stop);
    }

    [Fact]
    public void Asking_offers_the_groups_models_and_no_answer_uses_the_backup_rule()
    {
        var group = new[] { M("a", 40, 90) };
        Assert.Equal(StartVerdict.Ask, StartRules.Decide("X", 30 * G, 1 * G, group, WhenFull.Ask, false).Verdict);
        Assert.Equal(StartVerdict.StopThenStart, StartRules.Unanswered("X", 30 * G, 1 * G, group, WhenFull.StopLeastRecentlyUsed, false).Verdict);
        Assert.Equal(StartVerdict.Refuse, StartRules.Unanswered("X", 30 * G, 1 * G, group, WhenFull.Ask, false).Verdict);
        // Room appeared while waiting for the answer
        Assert.Equal(StartVerdict.Start, StartRules.Unanswered("X", 30 * G, 60 * G, group, WhenFull.Refuse, false).Verdict);
    }

    [Fact]
    public void An_unknown_size_never_stops_anything()
    {
        var group = new[] { M("a", 40, 90) };
        Assert.Equal(StartVerdict.Refuse, StartRules.Decide("X", null, 50 * G, group, WhenFull.StopLeastRecentlyUsed, true).Verdict);
        Assert.Equal(StartVerdict.Ask, StartRules.Decide("X", null, 50 * G, group, WhenFull.Ask, true).Verdict);
        Assert.Equal(StartVerdict.Start, StartRules.Decide("X", null, 50 * G, Array.Empty<RunningModel>(), WhenFull.StopLeastRecentlyUsed, true).Verdict);
    }

    [Fact]
    public async Task Two_starts_at_once_cant_both_use_the_same_free_memory()
    {
        var q = new StartQueue();
        const long free = 50 * G;
        async Task<StartVerdict> Ask(string id)
        {
            using var turn = await q.TurnAsync();
            var d = StartRules.Decide(id, 40 * G, free - q.Outstanding(_ => 0), Array.Empty<RunningModel>(), WhenFull.Refuse, false);
            await Task.Delay(20);
            if (d.Verdict == StartVerdict.Start) q.Reserve(id, 40 * G);
            return d.Verdict;
        }
        var verdicts = await Task.WhenAll(Ask("a"), Ask("b"));
        Assert.Single(verdicts, StartVerdict.Start);
        Assert.Single(verdicts, StartVerdict.Refuse);
    }

    [Fact]
    public async Task Reservations_shrink_as_a_model_loads_and_a_turn_can_be_given_up()
    {
        var q = new StartQueue();
        q.Reserve("a", 40 * G); q.Reserve("a", 30 * G);
        Assert.Equal(30 * G, q.Reserved);
        Assert.Equal(20 * G, q.Outstanding(_ => 10 * G));
        Assert.Equal(0, q.Outstanding(_ => 35 * G));
        q.Release("a");
        Assert.Equal(0, q.Reserved);
        var first = await q.TurnAsync();
        using var cts = new CancellationTokenSource(30);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => q.TurnAsync(cts.Token));
        first.Dispose(); first.Dispose();   // twice is harmless: only one waits at a time
        using (await q.TurnAsync()) Assert.False(q.TurnAsync().IsCompleted);
    }
}
