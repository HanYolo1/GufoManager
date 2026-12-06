using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>v0.4: the activity line on server cards, from Gufo's request log lines.</summary>
public class ActivityTests
{
    private static List<GufoLogLine> Log(params string[] lines) => lines.Select(GufoLog.Parse).ToList();
    private static readonly DateTime Now = new(2026, 12, 5, 16, 50, 0);

    [Fact]
    public void Last_finished_request_reads_tokens_and_speed()
    {
        var last = GufoLog.LastFinished(Log(
            "2026-12-05 16:49:06 [INFO] [http] request=r334 event=completed method=POST path=/v1/chat/completions status=200 duration_ms=38329.9 outcome=completed prompt_tokens=45679 generated_tokens=530 decode_tps=68.4",
            "2026-12-05 16:49:09 [INFO] [http] request=r335 event=completed method=GET path=/v1/models status=200 duration_ms=0.1 outcome=completed"));
        Assert.NotNull(last);
        Assert.Equal(530, last!.GeneratedTokens);
        Assert.Equal(68.4, last.DecodeTps);
        Assert.Equal("Last answer at 16:49: 530 tokens, 68 tokens/s", GufoLog.Activity(Array.Empty<OpenRequest>(), last, Now));
    }

    [Fact]
    public void Failed_requests_and_earlier_runs_dont_count()
    {
        Assert.Null(GufoLog.LastFinished(Log(
            "2026-12-05 16:40:00 [INFO] [http] request=r1 event=completed method=POST path=/v1/chat/completions status=200 generated_tokens=5",
            "==== 2026-12-05 16:45:00  gufo serve --port 8080 llm",
            "2026-12-05 16:46:00 [WARN] [http] request=r2 event=completed method=POST path=/v1/chat/completions status=499 outcome=disconnected")));
    }

    [Fact]
    public void Requests_without_tokens_show_how_long_they_took()
    {
        var last = GufoLog.LastFinished(Log(
            "2026-12-05 16:49:06 [INFO] [http] request=r9 event=completed method=POST path=/v1/embeddings status=200 duration_ms=420.0"));
        Assert.Equal("Last request at 16:49 took 0.4 s", GufoLog.Activity(Array.Empty<OpenRequest>(), last, Now));
    }

    [Fact]
    public void Open_requests_show_how_long_they_run()
    {
        var one = new[] { new OpenRequest("r1", "/v1/chat/completions", "16:49:15") };
        Assert.Equal("Working on 1 request  ·  45 s", GufoLog.Activity(one, null, Now));
        var two = new[] { new OpenRequest("r1", "/x", "16:47:00"), new OpenRequest("r2", "/x", "16:49:30") };
        Assert.Equal("Working on 2 requests  ·  the oldest 3 min", GufoLog.Activity(two, null, Now));
    }

    [Fact]
    public void A_time_after_now_is_from_yesterday()
    {
        var justAfterMidnight = new DateTime(2026, 12, 6, 0, 1, 0);
        Assert.Equal(TimeSpan.FromMinutes(3), GufoLog.Since("23:58:00", justAfterMidnight));
        Assert.Null(GufoLog.Since(null, justAfterMidnight));
        Assert.Equal("1 h 5 min", GufoLog.Elapsed(TimeSpan.FromMinutes(65)));
    }
}
