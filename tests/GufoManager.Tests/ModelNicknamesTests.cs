using System.Text.Json;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using Xunit;

namespace GufoManager.Tests;

/// <summary>Redesign: one name per setup. A model's name is its default setup's name; the old list moves onto the setups.</summary>
public class ModelNicknamesTests
{
    private static readonly RunnableModel Qwen = new("qwen4-35b-a3b-q8", "Qwen4 35B-A3B Q8", ServerKind.Llm, "qwen4-35b-a3b-q8", 37_000_000_000);
    private static readonly RunnableModel Small = new("qwen4-4b-q4", "Qwen4 4B", ServerKind.Llm, "qwen4-4b-q4", 3_000_000_000);

    private static AppSettings With(params RunnableModel[] models)
    {
        var s = new AppSettings(); Setups.FreshStart(s, null); s.Servers.Clear();
        Setups.Ensure(s, models);
        return s;
    }

    [Fact]
    public void Old_nicknames_become_the_default_setups_names_once()
    {
        var s = With(Qwen, Small);
        s.ModelNicknames[ModelNicknames.Key("QWEN4-35B-A3B-Q8")] = "Main Q8";
        s.ModelNicknames[ModelNicknames.Key("qwen4-4b-q4")] = "qwen4-35b-a3b-q8";   // another model's name: not taken
        var moved = ModelNicknames.Migrate(s, new[] { Qwen, Small });
        Assert.Single(moved);
        Assert.Equal("Main Q8", Setups.For(s, Qwen).Single().Nickname);
        Assert.Equal("Main Q8", ModelNicknames.For(s, "qwen4-35b-a3b-q8"));
        Assert.Equal("Main Q8", Setups.For(s, Qwen).Single().DisplayName);
        Assert.Null(ModelNicknames.For(s, "qwen4-4b-q4"));
        Assert.Empty(s.ModelNicknames);
        Assert.Empty(ModelNicknames.Migrate(s, new[] { Qwen, Small }));
        Assert.Same(Setups.For(s, Qwen).Single(), Setups.Resolve(s, "Main Q8", new[] { Qwen, Small }));   // apps use the same name
    }

    [Fact]
    public void A_nickname_for_a_model_without_a_setup_waits()
    {
        var s = With(Qwen);
        s.ModelNicknames[ModelNicknames.Key(@"D:\Models\My.gguf")] = "Mine";
        Assert.Empty(ModelNicknames.Migrate(s, new[] { Qwen }));
        Assert.Single(s.ModelNicknames);
    }

    [Fact]
    public void The_setup_name_travels_in_the_move_to_a_new_PC_file()
    {
        var s = With(Qwen);
        var p = Setups.For(s, Qwen).Single();
        p.Nickname = "Main Q8"; p.NicknameChosen = true;
        var back = JsonSerializer.Deserialize<AppSettings>(SettingsTransfer.Export(s), SettingsStore.Json)!;
        Assert.Equal("Main Q8", ModelNicknames.For(back, "qwen4-35b-a3b-q8"));
    }
}
