using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Updates;

namespace GufoManager.Tests;

/// <summary>0.67.0: YuE 2 runs on `gufo serve audio-generation`, the first kind whose subcommand isn't its enum name.</summary>
public class MusicServerTests
{
    [Fact]
    public void Every_kind_reads_back_from_its_subcommand()
    {
        foreach (var k in Enum.GetValues<ServerKind>()) Assert.Equal(k, ServerKinds.Parse(k.Subcommand()));
        Assert.Equal(ServerKind.AudioGeneration, ServerKinds.Parse("Audio-Generation"));
        Assert.Null(ServerKinds.Parse("object-generation"));
        Assert.Null(ServerKinds.Parse("8"));
        Assert.Null(ServerKinds.Parse(null));
    }

    [Theory]
    [InlineData("0.43.0")]
    [InlineData("0.44.0")]
    public void Every_music_model_in_the_catalog_gets_a_music_server(string version)
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "gufo-" + version, "model-list.json"));
        var music = ModelCatalog.Parse(json)!.Models.Where(m => m.Extension == "yue2").ToList();
        Assert.NotEmpty(music);
        Assert.All(music, m => Assert.Equal(ServerKind.AudioGeneration, m.ServerKind));
    }

    [Fact]
    public void It_starts_with_only_the_options_gufo_takes()
    {
        var p = new ServerProfile { Kind = ServerKind.AudioGeneration, Model = "yue2-3b", Port = 8088, Sessions = 2, Context = 65536, Mtp = true };
        var args = ServerArgs.Build(p, null, null);
        Assert.Equal(new[] { "serve", "--port", "8088", "audio-generation", "--model", "yue2-3b" }, args);
        // and the running process is recognised as this server
        var serve = ServerArgs.ParseServe("gufo.exe " + ServerArgs.Join(args))!;
        Assert.Equal((8088, ServerKind.AudioGeneration, "yue2-3b"), (serve.Port, serve.Kind, serve.Model));
        Assert.Equal(new[] { "serve", "audio-generation", "--help" }, UpdatePolicy.HelpCommandFor(args));
    }

    [Fact]
    public void A_new_one_gets_its_own_port_and_id()
    {
        Assert.Equal(8088, ServerPorts.Suggest(ServerKind.AudioGeneration, Array.Empty<int>()));
        Assert.Equal("audio-generation", ServerProfile.NewId(ServerKind.AudioGeneration, Array.Empty<ServerProfile>()));
    }

    [Fact]
    public void An_installed_music_model_is_offered_to_music_servers_only()
    {
        var man = new InstalledManifest { Models = { new InstalledModel { Id = "yue2-3b", Extension = "yue2" } } };
        Assert.Single(man.ServableBy(ServerKind.AudioGeneration));
        Assert.Empty(man.ServableBy(ServerKind.Llm));
    }
}
