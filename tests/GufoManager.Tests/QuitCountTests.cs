using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using Xunit;

namespace GufoManager.Tests;

/// <summary>0.64.0: Quit's "n servers are running" counts what the stop on Quit will actually stop.</summary>
public class QuitCountTests
{
    [Fact]
    public void The_text_server_counts_and_stopped_ones_do_not()
    {
        var text = new ServerProfile { Model = "qwen4", Port = 8080 };
        var tts = new ServerProfile { Kind = ServerKind.Tts, Model = "qwen3-tts", Port = 8082 };
        var embed = new ServerProfile { Kind = ServerKind.Embedding, Model = "e", Port = 8083 };
        var procs = new List<GufoProcess>
        {
            new(1, 0, @"C:\Gufo\gufo.exe serve qwen4 --port 8080", @"C:\Gufo\gufo.exe"),
            new(2, 0, @"C:\Gufo\gufo.exe serve tts --port 8082 --model qwen3-tts", @"C:\Gufo\gufo.exe"),
            new(3, 0, @"C:\Gufo\gufo.exe model install x", @"C:\Gufo\gufo.exe"),
        };
        var stop = ServerManager.WouldStop(new[] { text, tts, embed }, procs);
        Assert.Equal(new[] { 8080, 8082 }, stop.Select(p => p.Port));
        Assert.Single(ServerManager.WouldStop(new[] { text }, procs));   // only the text server runs: still asked
        Assert.Empty(ServerManager.WouldStop(new[] { embed }, procs));
    }
}
