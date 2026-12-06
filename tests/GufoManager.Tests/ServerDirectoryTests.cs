using System.Text.Json;
using GufoManager.Core.Servers;

namespace GufoManager.Tests;

/// <summary>0.10.0: servers.json, the read-only server list for agent harnesses.</summary>
public class ServerDirectoryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 18, 0, 0, TimeSpan.FromHours(-5));

    private static string Sample(DateTimeOffset when, bool asrRunning = true) => ServerDirectory.Build(
        new[]
        {
            new DirectoryServer("asr", "Speech to text", "asr", "Speech to text", 8081, ServerDirectory.BaseUrl(8081), "qwen3-asr", asrRunning, false),
            new DirectoryServer("text", "Text model", "llm", "Text (LLM)", 8080, ServerDirectory.BaseUrl(8080), "qwen4-35b-a3b", true, false),
            new DirectoryServer(null, "Text to speech (started elsewhere)", "tts", "Text to speech", 8082, ServerDirectory.BaseUrl(8082), "qwen3-tts", true, true),
        },
        new[] { new DirectoryProfile("coding", "Coding", new[] { "text" }), new DirectoryProfile("voice", "Voice", new[] { "text", "asr" }) },
        "voice", true, "Gufo Manager 0.10.0", when);

    [Fact]
    public void The_file_lists_servers_by_port_with_the_active_profile_and_a_format_number()
    {
        using var doc = JsonDocument.Parse(Sample(T0));
        var root = doc.RootElement;
        Assert.Equal(ServerDirectory.FormatVersion, root.GetProperty("format").GetInt32());
        Assert.Equal("2026-12-06T18:00:00-05:00", root.GetProperty("updated").GetString());
        Assert.True(root.GetProperty("managerRunning").GetBoolean());
        Assert.Equal("voice", root.GetProperty("activeProfile").GetProperty("id").GetString());
        var servers = root.GetProperty("servers").EnumerateArray().ToList();
        Assert.Equal(new[] { 8080, 8081, 8082 }, servers.Select(s => s.GetProperty("port").GetInt32()));
        Assert.Equal("http://127.0.0.1:8080/v1", servers[0].GetProperty("baseUrl").GetString());
        Assert.Equal("qwen4-35b-a3b", servers[0].GetProperty("model").GetString());
        Assert.Equal("llm", servers[0].GetProperty("kind").GetString());
        Assert.True(servers[2].GetProperty("outside").GetBoolean());
        Assert.Equal(JsonValueKind.Null, servers[2].GetProperty("id").ValueKind);
        Assert.Equal(2, root.GetProperty("profiles").GetArrayLength());
    }

    [Fact]
    public void No_active_profile_is_null()
    {
        var json = ServerDirectory.Build(Array.Empty<DirectoryServer>(), Array.Empty<DirectoryProfile>(), null, false, "x", T0);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("activeProfile").ValueKind);
        Assert.False(doc.RootElement.GetProperty("managerRunning").GetBoolean());
    }

    [Fact]
    public void Only_the_time_changing_doesnt_count_as_a_change()
    {
        Assert.True(ServerDirectory.SameExceptTime(Sample(T0), Sample(T0.AddMinutes(5))));
        Assert.False(ServerDirectory.SameExceptTime(Sample(T0), Sample(T0, asrRunning: false)));
        Assert.False(ServerDirectory.SameExceptTime(Sample(T0), null));
    }

    [Fact]
    public void It_never_holds_keys_or_tokens()
    {
        var json = Sample(T0).ToLowerInvariant();
        foreach (var word in new[] { "token", "apikey", "api_key", "hf_", "secret", "password" })
            Assert.DoesNotContain(word, json);
    }

    [Fact]
    public void Writing_replaces_the_file_whole()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gm-dir-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(dir, ServerDirectory.FileName);
            ServerDirectory.Write(path, Sample(T0));
            ServerDirectory.Write(path, Sample(T0, asrRunning: false));
            Assert.Equal(Sample(T0, asrRunning: false), File.ReadAllText(path));
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
