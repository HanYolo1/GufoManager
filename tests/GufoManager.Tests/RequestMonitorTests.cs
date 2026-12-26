using GufoManager.Core.Servers;
using GufoManager.Core.Util;
using Xunit;

namespace GufoManager.Tests;

/// <summary>Redesign: what Monitor says about requests and speed.</summary>
public class RequestMonitorTests
{
    private static readonly DateTime Now = new(2026, 12, 22, 15, 0, 0);

    private static GufoLogLine Line(string rest, string time = "14:59:58", string level = "INFO") => GufoLog.Parse($"2026-12-22 {time} [{level}] [http] {rest}");
    private const string Done = "request=r7 event=completed method=POST path=/v1/chat/completions status=200 duration_ms=23927.8 outcome=completed prompt_tokens=37699 " +
        "generated_tokens=716 cached_tokens=6144 queue_ms=63.3 ttft_ms=14258.4 prefill_tps=2228.1 decode_tps=74.2 acceptance_pct=73.9";

    private static MonitoredRequest Req(double endedAgo, double ms, double tps = 50, string server = "a", FinishedRequest? r = null) =>
        new(Now.AddSeconds(-endedAgo), server, "Model", "App", "r1", r ?? new FinishedRequest("14:00:00", "/v1/chat/completions", 200, tps, ms));

    [Fact]
    public void A_finished_request_splits_into_waiting_reading_and_writing()
    {
        var f = Assert.Single(GufoLog.Ended(new[] { Line("request=r7 event=received method=POST path=/v1/chat/completions"), Line(Done) }));
        Assert.Equal((true, 200, 6144, 73.9), (f.Ok, f.Status, f.CachedTokens, f.Acceptance));
        var p = Req(1, 0, r: f).Parts!.Value;
        Assert.Equal((63.3, 14195.1, 9669.4), (Math.Round(p.Waiting, 1), Math.Round(p.Reading, 1), Math.Round(p.Writing, 1)));
        Assert.Null(Req(1, 1000).Parts);   // an engine that logs only the total
    }

    [Fact]
    public void Failures_are_kept_and_programs_looking_around_are_not()
    {
        var ended = GufoLog.Ended(new[]
        {
            Line("request=r1 event=completed method=GET path=/api/tags status=404 duration_ms=0.1 outcome=completed error_code=not_found"),
            Line("request=r2 event=started method=POST path=/v1/chat/completions"),
            Line("request=r3 event=completed method=POST path=/v1/chat/completions status=400 duration_ms=2 outcome=completed error_code=context_length_exceeded", level: "WARN"),
            Line("request=r4 event=completed method=POST path=/v1/chat/completions duration_ms=900 outcome=disconnected", level: "WARN"),
        });
        Assert.Equal(new[] { "r3", "r4" }, ended.Select(e => e.Id));
        Assert.Contains("longer than the model's context", RequestMonitor.Explain(Req(1, 0, r: ended[0])));
        Assert.Contains("stopped waiting", RequestMonitor.Explain(Req(1, 0, r: ended[1])));
        Assert.Empty(GufoLog.Finished(new[] { Line("request=r4 event=completed method=POST path=/v1/x status=500 duration_ms=9") }));
    }

    [Fact]
    public void Usage_counts_only_the_answered_ones_as_before()
    {
        var t = new UsageTracker();
        t.CheckAll(1, Array.Empty<GufoLogLine>(), new[] { "Hermes" }, Now);
        var lines = new[] { Line(Done), Line("request=r8 event=completed method=POST path=/v1/chat/completions status=500 duration_ms=5 error_code=x") };
        Assert.Equal(2, t.CheckAll(1, lines, new[] { "Hermes" }, Now).Count);
        Assert.Empty(t.CheckAll(1, lines, new[] { "Hermes" }, Now));   // each once
        var u = new UsageTracker();
        u.Check(1, Array.Empty<GufoLogLine>(), new[] { "Hermes" }, Now);
        Assert.Equal("r7", Assert.Single(u.Check(1, lines, new[] { "Hermes" }, Now)).Request.Id);
    }

    [Fact]
    public void A_request_through_the_gateway_gets_its_app_once()
    {
        var m = new RequestMonitor();
        m.Note(new GatewayAnswer(Now, "a", "My phone", 1010));
        m.Note(new GatewayAnswer(Now, "a", "Hermes", 5005));
        Assert.Null(m.GatewayAnswerFor("b", Now, 1000)?.App);
        Assert.Equal("Hermes", m.GatewayAnswerFor("a", Now.AddSeconds(-1), 5000)?.App);
        Assert.Null(m.GatewayAnswerFor("a", Now, 5000)?.App);
        Assert.Null(m.GatewayAnswerFor("a", Now.AddMinutes(-1), 1000)?.App);
        Assert.Equal("My phone", m.GatewayAnswerFor("a", Now, 1000)?.App);
    }

    [Fact]
    public void Newest_first_and_never_more_than_it_keeps()
    {
        var m = new RequestMonitor();
        for (int i = 0; i < RequestMonitor.Keep + 20; i++) m.Add(Req(1000 - i, 10));
        m.Add(Req(999.5, 10));   // an older one, read late from another log
        Assert.Equal(RequestMonitor.Keep, m.All.Count);
        Assert.Equal(m.All.OrderByDescending(r => r.Ended), m.All);
    }

    [Fact]
    public void Sharing_is_named_only_when_it_is_clearly_slower()
    {
        var m = new RequestMonitor();
        for (int i = 0; i < 6; i++) m.Add(Req(1000 + i * 20, 5000, 60));
        Assert.Null(m.SlowerWhenShared("a"));   // never shared
        for (int i = 0; i < 3; i++) { m.Add(Req(100 + i * 20, 5000, 40)); m.Add(Req(100.5 + i * 20, 5000, 44)); }
        Assert.Equal(0.3, m.SlowerWhenShared("a")!.Value, 2);
        Assert.Null(m.SlowerWhenShared("b"));
    }

    private static UsageRow Day(int ago, double tps, string? gufo) =>
        new(UsageBook.DayOf(Now.AddDays(-ago)), "Text: q", "App", 5, 0, 1000, 100, (long)(tps * 100)) { Gufo = gufo };

    [Fact]
    public void The_trend_names_the_gufo_version_when_that_is_when_it_changed()
    {
        var t = Assert.Single(SpeedTrend.Build(new[] { Day(5, 50, "0.43.0"), Day(4, 50, "0.43.0"), Day(1, 54, "0.44.0"), Day(0, 54, "0.44.0") }, Now));
        Assert.Equal("up 8% since Gufo 0.44.0", t.Text);
        Assert.Equal(4, t.Days.Count);
        Assert.Equal("down 10% in the last 7 days", SpeedTrend.Build(new[] { Day(12, 50, null), Day(9, 50, null), Day(1, 45, null), Day(0, 45, null) }, Now)[0].Text);
        Assert.Equal("steady in the last 7 days", SpeedTrend.Build(new[] { Day(12, 50, null), Day(9, 50, null), Day(1, 51, null), Day(0, 50, null) }, Now)[0].Text);
        Assert.Equal("", SpeedTrend.Build(new[] { Day(1, 50, null), Day(0, 90, null) }, Now)[0].Text);
        Assert.Empty(SpeedTrend.Build(new[] { Day(1, 50, null) with { DecodeSeconds = 1 }, Day(60, 50, null) }, Now));
    }

    [Fact]
    public void Two_apps_that_answered_at_the_same_time_for_as_long_get_no_name()
    {
        var m = new RequestMonitor();
        m.Note(new GatewayAnswer(Now, "a", "Hermes", 5000));
        m.Note(new GatewayAnswer(Now, "a", "My phone", 5040));
        Assert.Null(m.GatewayAnswerFor("a", Now, 5010)?.App);
        m.Clear();
        m.Note(new GatewayAnswer(Now, "a", "Hermes", 5000));
        m.Note(new GatewayAnswer(Now, "a", "My phone", 5400));
        Assert.Equal("My phone", m.GatewayAnswerFor("a", Now, 5390)?.App);
        Assert.Equal("Hermes", m.GatewayAnswerFor("a", Now, 4990)?.App);
    }
}
