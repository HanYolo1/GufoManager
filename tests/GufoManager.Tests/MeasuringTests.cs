using System.Text.Json;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>v0.8: requests and tokens per program, the speed chart, the test chat's reply reading, the setup summary.</summary>
public class MeasuringTests
{
    private static List<GufoLogLine> Log(params string[] lines) => lines.Select(GufoLog.Parse).ToList();

    private const string Recv1 = "2026-12-06 10:00:00 [INFO] [http] request=r1 event=received method=POST path=/v1/chat/completions body_bytes=900";
    private const string Done1 = "2026-12-06 10:00:20 [INFO] [http] request=r1 event=completed method=POST path=/v1/chat/completions status=200 duration_ms=20000 outcome=completed prompt_tokens=1200 generated_tokens=300 decode_tps=60.1";
    private const string Recv2 = "2026-12-06 10:01:00 [INFO] [http] request=r2 event=received method=POST path=/v1/chat/completions body_bytes=900";
    private const string Done2 = "2026-12-06 10:01:01 [INFO] [http] request=r2 event=completed method=POST path=/v1/chat/completions status=200 duration_ms=900 outcome=completed prompt_tokens=50 generated_tokens=5";
    private const string Models = "2026-12-06 10:01:02 [INFO] [http] request=r3 event=completed method=GET path=/v1/models status=200 outcome=completed";

    private static readonly DateTime T = new(2026, 12, 6, 10, 0, 0);

    [Fact]
    public void Finished_requests_carry_their_id_and_tokens()
    {
        var f = GufoLog.Finished(Log(Recv1, Done1, Models));
        var r = Assert.Single(f);
        Assert.Equal("r1", r.Id);
        Assert.Equal(1200, r.PromptTokens);
        Assert.Equal(300, r.GeneratedTokens);
        Assert.Equal("10:00:20", r.Time);
    }

    [Fact]
    public void A_request_is_credited_to_the_program_connected_while_it_ran()
    {
        var t = new UsageTracker();
        var hermes = new[] { "Hermes" };
        Assert.Empty(t.Check(8080, Log(), hermes, T));                       // first look: nothing to count
        Assert.Empty(t.Check(8080, Log(Recv1), hermes, T.AddSeconds(2)));    // running, Hermes connected
        var got = t.Check(8080, Log(Recv1, Done1), Array.Empty<string>(), T.AddSeconds(22));
        var c = Assert.Single(got);
        Assert.Equal("Hermes", c.Client);
        Assert.Empty(t.Check(8080, Log(Recv1, Done1), Array.Empty<string>(), T.AddSeconds(24)));   // not counted twice
    }

    [Fact]
    public void Two_programs_at_once_share_and_a_request_nobody_was_seen_for_is_not_seen()
    {
        var t = new UsageTracker();
        t.Check(8080, Log(), Array.Empty<string>(), T);
        t.Check(8080, Log(Recv1), new[] { "Hermes" }, T.AddSeconds(2));
        t.Check(8080, Log(Recv1), new[] { "Hermes", "Code" }, T.AddSeconds(4));
        Assert.Equal(UsageTracker.Shared, Assert.Single(t.Check(8080, Log(Recv1, Done1), Array.Empty<string>(), T.AddSeconds(22))).Client);
        // r2 came and went between two checks, with nothing connected before or after.
        Assert.Equal(UsageTracker.NotSeen, Assert.Single(t.Check(8080, Log(Recv1, Done1, Recv2, Done2), Array.Empty<string>(), T.AddSeconds(64))).Client);
    }

    [Fact]
    public void A_quick_request_goes_to_who_was_connected_just_before()
    {
        var t = new UsageTracker();
        t.Check(8080, Log(Recv1, Done1), new[] { "Code" }, T);                       // already finished: not counted
        var c = Assert.Single(t.Check(8080, Log(Recv1, Done1, Recv2, Done2), Array.Empty<string>(), T.AddSeconds(62)));
        Assert.Equal("Code", c.Client);
    }

    [Fact]
    public void Gufo_Managers_own_requests_count_as_its_own()
    {
        var t = new UsageTracker();
        t.Check(8080, Log(), Array.Empty<string>(), T);
        t.OwnBusy(8080);
        t.Check(8080, Log(Recv1), Array.Empty<string>(), T.AddSeconds(2));
        t.OwnDone(8080);
        Assert.Equal(UsageTracker.Self, Assert.Single(t.Check(8080, Log(Recv1, Done1), Array.Empty<string>(), T.AddSeconds(22))).Client);
    }

    [Fact]
    public void Usage_book_adds_up_per_day_and_program()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gm-usage-{Guid.NewGuid():N}.json");
        try
        {
            var book = new UsageBook(path);
            var r = new FinishedRequest("10:00:20", "/v1/chat/completions", 300, 60, 20000, "r1", 1200);
            book.Add(T, "Text server", new CreditedRequest("Hermes", r));
            book.Add(T, "Text server", new CreditedRequest("hermes", r));
            book.Add(T.AddDays(-3), "Text server", new CreditedRequest("Code", r with { GeneratedTokens = 10, PromptTokens = 10 }));
            book.Add(T.AddDays(-200), "Text server", new CreditedRequest("Old", r));
            book.Save(T);

            var again = new UsageBook(path);
            Assert.Equal(2, again.Rows.Count);   // Hermes and hermes are one row; the 200-day-old row is dropped
            var today = Assert.Single(again.Totals(T.Date));
            Assert.Equal(("Hermes", 2, 2400L, 600L), (today.Client, today.Requests, today.PromptTokens, today.GeneratedTokens));
            Assert.Equal(new[] { "Hermes", "Code" }, again.Totals(T.Date.AddDays(-6)).Select(x => x.Client));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Speed_chart_bars_are_relative_to_the_fastest()
    {
        var h = new[]
        {
            new SpeedResult(T, "Qwen4", "MTP part of the main weights", "0.40.0", 131072, 2, 100, 400, 388, 254, "plugged in, best performance"),
            new SpeedResult(T.AddHours(-1), "Qwen4", "speed-up off", "0.39.0", 131072, 2, 50, 400, null, null),
            new SpeedResult(T.AddHours(-2), "Other", "DFlash2 draft model", "0.40.0", 32768, 1, 13, 400, 600, 300),
        };
        Assert.Equal(new[] { "Qwen4", "Other" }, SpeedChart.Models(h));
        var bars = SpeedChart.Bars(h, "qwen4");
        Assert.Equal(2, bars.Count);
        Assert.Equal((0.5, SpeedUpKind.Off), (bars[0].Fraction, bars[0].Kind));      // oldest first
        Assert.Equal((1.0, SpeedUpKind.Mtp), (bars[1].Fraction, bars[1].Kind));
        Assert.Contains("128k context, 2 sessions", bars[1].Detail);
        Assert.Contains("plugged in, best performance", bars[1].Detail);
        Assert.Equal(SpeedUpKind.Draft, SpeedChart.Bars(h, "Other")[0].Kind);
    }

    [Fact]
    public void Old_speed_lines_without_power_still_read()
    {
        var r = JsonSerializer.Deserialize<SpeedResult>("""{"Time":"2026-12-05T12:41:30","Model":"Q","MtpSource":"speed-up off","GufoVersion":"0.40.0","Context":131072,"Sessions":2,"TokensPerSecond":7.2,"Tokens":400,"DraftTokens":null,"DraftAccepted":null}""");
        Assert.NotNull(r);
        Assert.Null(r!.Power);
        Assert.Equal("plugged in, best performance", PowerState.Describe(false, new Guid("ded574b5-45a0-4f42-8737-46345c09c238")));
        Assert.Equal("on battery, balanced", PowerState.Describe(true, Guid.Empty));
        Assert.Equal("", PowerState.Describe(null, null));
    }

    [Fact]
    public void Chat_reply_text_reasoning_and_usage_are_read()
    {
        using var doc = JsonDocument.Parse("""{"choices":[{"message":{"role":"assistant","content":" Hello! ","reasoning_content":"think"}}],"usage":{"prompt_tokens":12,"completion_tokens":3}}""");
        Assert.Equal(("Hello!", "think", 12, 3), TestChat.Read(doc.RootElement));
        var reply = new ChatReply("Hello!", 12, 30, TimeSpan.FromSeconds(2));
        Assert.Equal("30 tokens in 2.0 s, 15.0 tokens/s  ·  prompt 12 tokens", reply.Describe());
    }

    [Fact]
    public void Setup_summary_says_what_was_found()
    {
        var s = SetupSummary.Sections(new SummaryFacts("0.40.0", @"C:\Gufo", 0, 0, 0, @"C:\models",
            new[] { "Text server, port 8080: Qwen4 (started by Hermes)" }, "Qwen4, 128k context, MTP", true, @"C:\s.json", @"C:\logs"));
        Assert.Equal(@"Gufo 0.40.0, in C:\Gufo.", s[0].Text);
        Assert.StartsWith("Known once", s[1].Text);
        Assert.StartsWith("None installed yet", s[2].Text);
        Assert.Contains("started by Hermes", s[3].Text);
        Assert.DoesNotContain("isn't running", s[4].Text);
    }
}
