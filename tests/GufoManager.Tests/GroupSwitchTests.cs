using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>v0.6: groups, named sets of servers switched in one go.</summary>
public class GroupSwitchTests
{
    private const long GiB = 1L << 30;

    private static List<ServerNow> Now() => new()
    {
        new("text", "Text server (Qwen4)", true, "1 request in progress (since 12:26:58)", 39 * GiB, new MemoryEstimate(39 * GiB, true)),
        new("asr", "Speech to text (whisper, port 8081)", false, null, 0, new MemoryEstimate(2 * GiB, false)),
        new("image", "Image (flux, port 8085)", false, null, 0, new MemoryEstimate(30 * GiB, true)),
        new("embedding", "Embeddings (gemma, port 8083)", true, null, 1 * GiB, null),
    };

    private static ModelGroup Art => new() { Id = "art", Name = "Art", Models = { "image", "embedding" } };

    [Fact]
    public void Plan_stops_what_isnt_in_the_group_and_starts_what_is()
    {
        var plan = ModelGroups.Switch(Art, Now());
        Assert.Equal(new[] { "text" }, plan.Stop.Select(s => s.Id));
        Assert.Equal(new[] { "image" }, plan.Start.Select(s => s.Id));
        Assert.Equal(new[] { "embedding" }, plan.Keep.Select(s => s.Id));
        Assert.True(plan.CutsSomethingOff);
        Assert.False(plan.NothingToDo);
    }

    [Fact]
    public void Memory_after_counts_stops_and_starts()
    {
        var plan = ModelGroups.Switch(Art, Now());
        Assert.Equal(43 * GiB - 39 * GiB + 30 * GiB, GroupSwitch.UsedAfter(plan, 43 * GiB));
    }

    [Fact]
    public void Preview_says_what_stops_starts_and_the_memory_after()
    {
        var mem = new MemoryPlan(115 * GiB, 43 * GiB, new[] { new MemoryUse("Text server", 39 * GiB) }, 90);
        var text = GroupSwitch.Preview("Art", ModelGroups.Switch(Art, Now()), mem);
        Assert.StartsWith("Switch to \"Art\"?", text);
        Assert.Contains("Stops Text server (Qwen4), starts Image (flux, port 8085).", text);
        Assert.Contains("Text server (Qwen4): 1 request in progress (since 12:26:58).", text);
        Assert.Contains("GPU memory afterwards: about 34.0 GB of 115.0 GB (30%).", text);
        Assert.Contains("Stopping now cuts that off.", text);
        Assert.DoesNotContain("Embeddings", text);   // what keeps running isn't listed
    }

    [Fact]
    public void Preview_says_how_long_the_starts_take()
    {
        var plan = new SwitchPlan(Array.Empty<ServerNow>(), new[] { new ServerNow("a", "Voice", false, LoadSeconds: 25), new ServerNow("b", "Chat", false, LoadSeconds: 50) }, Array.Empty<ServerNow>());
        Assert.Equal("about 1 minute", GroupSwitch.TimeText(plan));
        Assert.Contains("Starts Voice and Chat, about 1 minute.", GroupSwitch.Preview("X", plan, null));
        Assert.Equal("", GroupSwitch.TimeText(plan with { Start = new[] { new ServerNow("a", "Voice", false) } }));
    }

    [Fact]
    public void Preview_warns_past_the_threshold_and_about_unknown_sizes()
    {
        var all = new ModelGroup { Name = "Everything", Models = { "text", "asr", "image", "embedding" } };
        var mem = new MemoryPlan(80 * GiB, 43 * GiB, Array.Empty<MemoryUse>(), 90);
        var now = Now();
        now[1] = now[1] with { Estimate = null };
        var text = GroupSwitch.Preview("Everything", ModelGroups.Switch(all, now), mem);
        Assert.Contains("about 73.0 GB of 80.0 GB (91%), past your 90% warning", text);
        Assert.Contains("not counting servers whose size isn't known", text);
    }

    [Fact]
    public void Groups_travel_with_exported_settings()
    {
        var s = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\m" };
        s.Groups.Add(Art);
        var back = SettingsTransfer.Read(SettingsTransfer.Export(s));
        Assert.Equal("Art", Assert.Single(back.Groups).Name);
        var empty = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\m" };
        Assert.Contains("groups: (none) → Art [image embedding]", SettingsTransfer.Differences(empty, back));
    }

    private static ServerNow Now(string id, bool running = false, string? busy = null) => new(id, id, running, busy);
    private static SwitchPlan Plan(ServerNow[] stop, ServerNow[] start) => new(stop, start, Array.Empty<ServerNow>());

    [Fact]
    public void A_plan_stays_within_what_was_agreed()
    {
        var agreed = Plan(new[] { Now("a", true), Now("b", true, "1 request") }, new[] { Now("c") });
        Assert.True(agreed.StaysWithin(agreed));
        Assert.True(Plan(new[] { Now("b", true) }, Array.Empty<ServerNow>()).StaysWithin(agreed));   // less is fine
        Assert.False(Plan(new[] { Now("a", true, "1 request") }, Array.Empty<ServerNow>()).StaysWithin(agreed));   // it got busy
        Assert.False(Plan(new[] { Now("d", true) }, Array.Empty<ServerNow>()).StaysWithin(agreed));
        Assert.False(Plan(Array.Empty<ServerNow>(), new[] { Now("d") }).StaysWithin(agreed));
    }

    [Fact]
    public async Task No_start_is_decided_while_a_switch_runs()
    {
        var q = new StartQueue();
        var plan = Plan(new[] { Now("a", true) }, new[] { Now("b") });
        var go = await GroupSwitch.TurnForAsync(q, plan, false, () => Task.FromResult((plan, false)), _ => throw new InvalidOperationException("asked again"));
        var app = q.TurnAsync();
        Assert.False(app.IsCompleted);
        go!.Value.Turn.Dispose();
        using (await app.WaitAsync(TimeSpan.FromSeconds(5))) { }
    }

    [Fact]
    public async Task A_switch_waits_for_a_start_and_asks_again_only_when_it_would_do_more()
    {
        var q = new StartQueue();
        var plan = Plan(new[] { Now("a", true) }, new[] { Now("b") });
        var more = Plan(new[] { Now("a", true), Now("phone", true) }, new[] { Now("b") });
        foreach (var yes in new[] { true, false })
        {
            var start = await q.TurnAsync();
            int asked = 0;
            var waiting = GroupSwitch.TurnForAsync(q, plan, false, () => Task.FromResult((more, false)), p =>
            {
                asked++;
                Assert.Same(more, p);
                using var free = q.TurnAsync();   // an open question doesn't hold others up
                Assert.True(free.IsCompleted);
                free.Result.Dispose();
                return yes;
            });
            Assert.False(waiting.IsCompleted);
            Assert.Equal(0, asked);
            start.Dispose();
            var go = await waiting.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal((1, yes), (asked, go is not null));
            go?.Turn.Dispose();
            using (await q.TurnAsync().WaitAsync(TimeSpan.FromSeconds(5))) { }   // a no gives the turn back
        }
        // Past the memory warning only now: asked too, but not when that was agreed to.
        int warned = 0;
        (await GroupSwitch.TurnForAsync(q, plan, false, () => Task.FromResult((plan, true)), _ => ++warned > 0))!.Value.Turn.Dispose();
        (await GroupSwitch.TurnForAsync(q, plan, true, () => Task.FromResult((plan, true)), _ => ++warned > 0))!.Value.Turn.Dispose();
        Assert.Equal(1, warned);
        // Cancelled while it waits: nothing was asked, and its place in the line is free.
        var busy = await q.TurnAsync();
        using (var cancel = new CancellationTokenSource())
        {
            var gone = GroupSwitch.TurnForAsync(q, plan, false, () => throw new InvalidOperationException("planned"), _ => throw new InvalidOperationException("asked"), cancel.Token);
            cancel.Cancel();
            Assert.Null(await gone.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        busy.Dispose();
        // Cancelled just as its turn came, while it reads what runs: that counts too, and the turn is free again.
        using (var late = new CancellationTokenSource())
            Assert.Null(await GroupSwitch.TurnForAsync(q, plan, false, () => { late.Cancel(); return Task.FromResult((plan, false)); }, _ => true, late.Token));
        using (await q.TurnAsync().WaitAsync(TimeSpan.FromSeconds(5))) { }
        // Reading what runs failed: nobody is left waiting.
        await Assert.ThrowsAsync<IOException>(() => GroupSwitch.TurnForAsync(q, plan, false, () => throw new IOException(), _ => true));
        using (await q.TurnAsync().WaitAsync(TimeSpan.FromSeconds(5))) { }
    }
}
