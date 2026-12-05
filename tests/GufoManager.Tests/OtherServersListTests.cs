using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;
using Xunit;

namespace GufoManager.Tests;

public class OtherServersListTests
{
    private static OutsideServer Tts() => OutsideServers.Find(new[]
    {
        new GufoProcess(7048, 2, @"""C:\Gufo\gufo.exe"" serve tts --port 8082 --model qwen3-tts --voice tester=C:\llm\voices\tester.wav", @"C:\Gufo\gufo.exe"),
    }, Array.Empty<ServerProfile>()).Single();

    [Fact]
    public void Managing_keeps_kind_port_model_and_other_options()
    {
        var existing = new List<ServerProfile> { new() { Id = "text", Port = 8080 }, new() { Id = "tts", Port = 9999, Kind = ServerKind.Tts } };
        var p = OutsideServers.ToProfile(Tts(), existing);
        Assert.Equal(("tts-2", ServerKind.Tts, 8082, "qwen3-tts"), (p.Id, p.Kind, p.Port, p.Model));
        Assert.Equal(@"--voice tester=C:\llm\voices\tester.wav", p.ExtraArgs);
        Assert.Equal(@"serve --port 8082 tts --model qwen3-tts --voice tester=C:\llm\voices\tester.wav",
            ServerArgs.Join(ServerArgs.Build(p, null, null)));
    }

    [Fact]
    public void Gpu_memory_is_added_up_per_process()
    {
        var d = GpuMemory.Sum(new[]
        {
            ("pid_7048_luid_0x00000000_0x0000D1A2_phys_0", 6_901_000_000L, 278_000_000L),
            ("pid_7048_luid_0x00000000_0x0000D1A2_phys_1", 100L, 0L),
            ("pid_3024_luid_0x00000000_0x0000D1A2_phys_0", 5L, 1L),
            ("_Total", 1L, 1L),
        });
        Assert.Equal(7_179_000_100L, d[7048]);
        Assert.Equal(6L, d[3024]);
        Assert.Equal(2, d.Count);
    }

    [Fact]
    public void The_newest_non_empty_log_is_found()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gm-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "tts.log"), "");                 // empty: gufo logs to stderr
            File.WriteAllText(Path.Combine(dir, "tts.err.log"), "INFO ready");
            Assert.Equal(Path.Combine(dir, "tts.err.log"), OutsideServers.FindLog(dir, 8082, ServerKind.Tts));
            File.WriteAllText(Path.Combine(dir, "outside-8082.log"), "restarted");
            File.SetLastWriteTimeUtc(Path.Combine(dir, "outside-8082.log"), DateTime.UtcNow.AddMinutes(1));
            Assert.Equal(Path.Combine(dir, "outside-8082.log"), OutsideServers.FindLog(dir, 8082, ServerKind.Tts));
            Assert.Null(OutsideServers.FindLog(dir, 8081, ServerKind.Asr));
        }
        finally { Directory.Delete(dir, true); }
    }
}
