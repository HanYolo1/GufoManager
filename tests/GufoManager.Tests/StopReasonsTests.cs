using GufoManager.Core.Servers;

namespace GufoManager.Tests;

/// <summary>
/// 0.32.0: why a server stopped. The healthy lines are copied from a real Gufo 0.41.0 log; the failure lines use the
/// messages and events in gufo.exe 0.41.0 (event=memory_exhausted, event=device_lost, "is not installed; run gufo
/// model install", "SHA-256 mismatch", "panicked at"), so a renamed message fails here first.
/// </summary>
public class StopReasonsTests
{
    private const string Header = "==== 2026-12-08 22:31:10  gufo serve --port 8080 llm --model qwen4-35b-a3b-q4 --sessions 2 --context 131072";
    private const string Started = "2026-12-08 22:31:10 [INFO] [loader] event=load_started kind=text artifact=C:\\llm\\gufo\\qwen4-35b-a3b-q4 rss_mib=0 host_available_mib=0";
    private const string Listening = "2026-12-08 22:31:26 [INFO] [server] event=listening monotonic_us=13242504267 address=http://127.0.0.1:8080 max_connections=16 max_body_bytes=8388608";

    private static StopReason Run(params string[] lines) => StopReasons.Explain(new[] { Header, Started }.Concat(lines).ToList());

    [Fact]
    public void Gpu_out_of_memory()
    {
        var r = Run(Listening, "2026-12-08 22:40:01 [ERROR] [gpu] event=memory_exhausted requested_bytes=8589934592 free_bytes=1048576");
        Assert.Equal("The GPU ran out of memory.", r.Cause);
        Assert.Contains("Stop another server", r.Fix);
        Assert.StartsWith("[gpu] event=memory_exhausted", r.Evidence);
        Assert.Equal(StopFix.None, r.Action);
    }

    [Fact]
    public void Driver_reset()
    {
        var r = Run(Listening, "2026-12-08 22:40:01 [ERROR] [gpu] event=device_lost reason=hipErrorLaunchFailure", "2026-12-08 22:40:01 [ERROR] [gpu] event=device_lost_shutdown");
        Assert.Equal("The graphics driver reset the GPU while it was working.", r.Cause);
    }

    [Fact]
    public void Model_not_installed() =>
        Assert.Equal("Its model isn't installed.", Run("Error: model qwen4-35b-a3b-q8 is not installed; run gufo model install qwen4-35b-a3b-q8").Cause);

    [Fact]
    public void Damaged_files_offer_the_file_check()
    {
        var r = Run("2026-12-08 22:31:12 [ERROR] [loader] event=load_failed reason=\"SHA-256 mismatch\" file=Qwen4-35B-A3B-UD-Q4_K_XL-00002-of-00002.gguf");
        Assert.Contains("missing or damaged", r.Cause);
        Assert.Equal(StopFix.CheckFiles, r.Action);
    }

    [Fact]
    public void Port_in_use_beats_a_later_generic_error()
    {
        var r = Run("2026-12-08 22:31:26 [ERROR] [server] bind 127.0.0.1:8080 failed: address in use", "Error: server failed");
        Assert.Equal("Another program is using its port.", r.Cause);
    }

    [Fact]
    public void Bad_option() =>
        Assert.Equal("Gufo didn't accept one of its options.", Run("error: unexpected argument '--contxt' found").Cause);

    [Fact]
    public void Internal_crash() =>
        Assert.Equal("Gufo itself stopped with an internal error.", Run(Listening, "thread 'main' panicked at src\\server.rs:42:9:").Cause);

    [Fact]
    public void Unknown_error_shows_the_last_error_line()
    {
        var r = Run(Listening, "2026-12-08 22:40:01 [ERROR] [cache] event=something_new detail=x");
        Assert.Equal("Gufo logged an error before it stopped.", r.Cause);
        Assert.Equal("[cache] event=something_new detail=x", r.Evidence);
        Assert.Equal(StopFix.CheckFiles, r.Action);
    }

    [Fact]
    public void Silent_stop_says_so()
    {
        var r = Run(Listening);
        Assert.Equal("It ended without writing a reason to its log.", r.Cause);
        Assert.Equal("", r.Evidence);
    }

    [Fact]
    public void An_older_runs_error_is_not_blamed()
    {
        var lines = new List<string>
        {
            "==== 2026-12-07 01:38:10  gufo serve --port 8080 llm --model qwen4-35b-a3b-q4",
            "2026-12-07 01:40:00 [ERROR] [gpu] event=memory_exhausted",
            Header, Started, Listening,
        };
        Assert.Equal("It ended without writing a reason to its log.", StopReasons.Explain(lines).Cause);
    }

    [Fact]
    public void Healthy_requests_are_not_mistaken_for_errors()
    {
        // Real 0.41.0 lines: 404s on probes are [WARN] with error_code=not_found, not a reason to stop.
        var r = Run(Listening,
            "2026-12-06 23:24:18 [WARN] [http] request=r2085 event=completed method=GET path=/v1/props status=404 duration_ms=0.0 outcome=completed  error_code=not_found rss_mib=0 host_available_mib=0");
        Assert.Equal("It ended without writing a reason to its log.", r.Cause);
    }

    [Fact]
    public void Describe_joins_cause_and_fix() =>
        Assert.Equal("Its model isn't installed. Download the model on the Models page, or choose another one in this server's settings.",
            StopReasons.Describe(Run("model x is not installed; run gufo model install x")));

    [Fact]
    public void Recent_errors_skip_probe_404s_and_older_runs()
    {
        var lines = new List<string>
        {
            "==== 2026-12-07 01:38:10  gufo serve --port 8080 llm",
            "2026-12-07 01:40:00 [ERROR] [gpu] event=memory_exhausted",
            Header, Started, Listening,
            "2026-12-06 23:24:18 [WARN] [http] request=r2085 event=completed method=GET path=/v1/props status=404 error_code=not_found",
            "2026-12-08 22:40:01 [WARN] [cache] event=ram_cache_refused requested_bytes=1",
            "2026-12-08 22:41:01 [ERROR] [http] request=r9 event=backend_failed",
        };
        Assert.Equal(new[] { "2026-12-08 22:40:01 [WARN] [cache] event=ram_cache_refused requested_bytes=1", "2026-12-08 22:41:01 [ERROR] [http] request=r9 event=backend_failed" },
            StopReasons.RecentErrors(lines));
    }
}
