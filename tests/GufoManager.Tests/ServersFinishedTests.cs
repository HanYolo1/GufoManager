using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>v0.3: adding servers (ports, ids) and requests in progress from Gufo's log.</summary>
public class ServersFinishedTests
{
    [Fact]
    public void New_server_gets_its_kinds_default_port_when_free()
    {
        Assert.Equal(8081, ServerPorts.Suggest(ServerKind.Asr, new[] { 8080 }));
        Assert.Equal(8083, ServerPorts.Suggest(ServerKind.Embedding, Array.Empty<int>()));
    }

    [Fact]
    public void New_server_skips_taken_and_busy_ports()
    {
        // 8081 belongs to another server; 8090 is held by some other program.
        Assert.Equal(8091, ServerPorts.Suggest(ServerKind.Asr, new[] { 8080, 8081 }, p => p == 8090));
    }

    [Fact]
    public void New_ids_are_unique_per_kind()
    {
        var existing = new[] { new ServerProfile { Id = "text" }, new ServerProfile { Id = "asr" }, new ServerProfile { Id = "asr-2" } };
        Assert.Equal("asr-3", ServerProfile.NewId(ServerKind.Asr, existing));
        Assert.Equal("tts", ServerProfile.NewId(ServerKind.Tts, existing));
    }

    private static List<GufoLogLine> Log(params string[] lines) => lines.Select(GufoLog.Parse).ToList();

    [Fact]
    public void Open_requests_are_received_without_a_later_event()
    {
        var open = GufoLog.OpenRequests(Log(
            "2026-12-05 16:41:29 [INFO] [http] request=r320 event=received method=POST path=/v1/chat/completions body_bytes=505759",
            "2026-12-05 16:41:45 [INFO] [http] request=r320 event=completed method=POST path=/v1/chat/completions status=200 outcome=completed",
            "2026-12-05 16:41:46 [INFO] [http] request=r322 event=received method=POST path=/v1/chat/completions body_bytes=511795",
            "2026-12-05 16:41:47 [INFO] [http] request=r323 event=received method=GET path=/v1/models",
            "2026-12-05 16:41:48 [WARN] [http] request=r324 event=received method=POST path=/v1/embeddings body_bytes=10",
            "2026-12-05 16:41:49 [WARN] [http] request=r324 event=completed method=POST path=/v1/embeddings status=499 outcome=disconnected"));
        var r = Assert.Single(open);
        Assert.Equal("r322", r.Id);
        Assert.Equal("/v1/chat/completions", r.Path);
        Assert.Equal("16:41:46", r.Time);
        Assert.Equal("1 request in progress (since 16:41:46)", GufoLog.Describe(open));
    }

    [Fact]
    public void A_new_start_clears_requests_of_the_previous_run()
    {
        var open = GufoLog.OpenRequests(Log(
            "2026-12-05 16:41:46 [INFO] [http] request=r322 event=received method=POST path=/v1/chat/completions",
            "==== 2026-12-05 16:50:00  gufo serve --port 8080 llm",
            "2026-12-05 16:50:30 [INFO] [http] request=r1 event=received method=POST path=/v1/chat/completions",
            "2026-12-05 16:50:31 [INFO] [http] request=r2 event=received method=POST path=/v1/chat/completions"));
        Assert.Equal(new[] { "r1", "r2" }, open.Select(o => o.Id));
        Assert.Equal("2 requests in progress (the oldest since 16:50:30)", GufoLog.Describe(open));
        Assert.Equal("", GufoLog.Describe(Array.Empty<OpenRequest>()));
    }
}
