using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using Xunit;

namespace GufoManager.Tests;

public class OutsideServerTests
{
    private static readonly GufoProcess[] Running =
    {
        new(19504, 1, @"C:\Gufo\gufo.exe  serve --port 8080 llm --model qwen4-35b-a3b-q4 --sessions 2 --context 131072", @"C:\Gufo\gufo.exe"),
        new(7048, 2, @"""C:\Gufo\gufo.exe"" serve tts --port 8082 --model qwen3-tts --voice tester=C:\llm\voices\tester.wav", @"C:\Gufo\gufo.exe"),
        new(3024, 3, @"""C:\Gufo\gufo.exe"" serve asr --port 8081 --model qwen3-asr", @"C:\Gufo\gufo.exe"),
        new(5, 4, @"C:\Gufo\gufo.exe model install qwen27-q8", @"C:\Gufo\gufo.exe"),     // a download, not a server
        new(6, 5, "", null),                                                               // elevated: can't read
    };

    private static AppSettings Settings() => new()
    {
        GufoDir = @"C:\Gufo", ModelsDir = @"C:\llm\gufo", LogDir = @"C:\llm\logs",
        Servers = { new ServerProfile { Id = "text", Port = 8080, Model = "qwen4-35b-a3b-q4" } },
    };

    [Fact]
    public void Servers_not_in_the_settings_are_found_in_port_order()
    {
        var outside = OutsideServers.Find(Running, Settings().Servers);
        Assert.Equal(new[] { 8081, 8082 }, outside.Select(o => o.Port));
        Assert.Equal(ServerKind.Tts, outside[1].Kind);
        Assert.Equal("qwen3-tts", outside[1].Model);
    }

    [Theory]
    [InlineData(@"""C:\Gufo\gufo.exe"" serve asr --port 8081 --model qwen3-asr", "serve asr --port 8081 --model qwen3-asr")]
    [InlineData(@"C:\Gufo\gufo.exe  serve --port 8080 llm", "serve --port 8080 llm")]
    [InlineData(@"""C:\Program Files\Gufo\gufo.exe"" serve rerank --port 8084", "serve rerank --port 8084")]
    [InlineData(@"gufo serve embedding --port 8083", "serve embedding --port 8083")]
    public void Arguments_are_what_follows_the_program(string commandLine, string expected) =>
        Assert.Equal(expected, OutsideServers.ArgumentsOf(commandLine));

    [Fact]
    public void The_restart_keeps_the_arguments_and_logs_beside_the_others()
    {
        var s = Settings();
        var tts = OutsideServers.Find(Running, s.Servers).Single(o => o.Port == 8082);
        Assert.Equal(@"/d /s /c ""C:\Gufo\gufo.exe serve tts --port 8082 --model qwen3-tts --voice tester=C:\llm\voices\tester.wav < nul >> C:\llm\logs\outside-8082.log 2>&1""",
            OutsideServers.RestartCommand(s, tts));
    }

    [Fact]
    public void Arguments_cmd_would_misread_are_not_restarted()
    {
        var odd = new OutsideServer(1, 0, 8090, ServerKind.Llm, "m", @"C:\Gufo\gufo.exe serve --port 8090 llm --model m & calc");
        Assert.Null(OutsideServers.RestartCommand(Settings(), odd));
    }

    [Fact]
    public void The_warning_names_each_server()
    {
        var s = Settings();
        var w = OutsideServers.Warning(OutsideServers.Find(Running, s.Servers), s);
        Assert.Contains("This also stops 2 servers started by other apps", w);
        Assert.Contains("asr on port 8081 (qwen3-asr)", w);
        Assert.Contains(@"C:\llm\logs\outside-<port>.log", w);
        Assert.Null(OutsideServers.Warning(Array.Empty<OutsideServer>(), s));
    }
}
