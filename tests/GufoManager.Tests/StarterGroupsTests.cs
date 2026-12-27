using GufoManager.Core.Servers;
using GufoManager.Core.Settings;

namespace GufoManager.Tests;

/// <summary>Starter groups: Help me pick's planning, with a model to download where none of the user's can do it.</summary>
public class StarterGroupsTests
{
    private const long Gb = 1L << 30;
    private static RunnableModel M(string id, ServerKind kind, double gb) => new(id, id.ToUpperInvariant(), kind, id, (long)(gb * Gb));

    private static readonly RunnableModel Big = M(StarterGroups.BigText, ServerKind.Llm, 35), Small = M(StarterGroups.SmallText, ServerKind.Llm, 18),
        Asr = M("qwen3-asr", ServerKind.Asr, 4.4), Tts = M("qwen3-tts", ServerKind.Tts, 4.2), Embed = M("embeddinggemma-2", ServerKind.Embedding, 1.4),
        Rerank = M("qwen3-reranker-0.6b", ServerKind.Rerank, 1.1), Image = M("qwen-image-2.1-turbo", ServerKind.Image, 30), Huge = M("deepseek41", ServerKind.Llm, 285);
    private static readonly RunnableModel[] Catalog = { Huge, Big, Small, Asr, Tts, Embed, Rerank, Image };
    private static readonly RunnableModel[] None = Array.Empty<RunnableModel>();

    private static List<BuilderNeed> Needs(GroupUse use, IReadOnlyList<RunnableModel> installed, long room, IReadOnlyList<RunnableModel>? catalog = null) =>
        StarterGroups.Needs(StarterGroups.UsesOf(use), installed, (catalog ?? Catalog).Except(installed).ToList(), room);
    private static IEnumerable<string?> Suggested(IEnumerable<BuilderNeed> needs) => needs.Select(n => n.Suggested?.Model);

    [Fact]
    public void Every_use_has_a_starter_on_a_PC_with_no_models()
    {
        Assert.Equal(new[] { Big.Model }, Suggested(Needs(GroupUse.Chatting, None, 96 * Gb)));
        Assert.Equal(new[] { Big.Model }, Suggested(Needs(GroupUse.Coding, None, 96 * Gb)));
        Assert.Equal(new[] { Big.Model, Asr.Model, Tts.Model }, Suggested(Needs(GroupUse.Voice, None, 96 * Gb)));
        Assert.Equal(new[] { Big.Model, Embed.Model, Rerank.Model }, Suggested(Needs(GroupUse.Documents, None, 96 * Gb)));
        Assert.Equal(new[] { Image.Model }, Suggested(Needs(GroupUse.Images, None, 96 * Gb)));
        Assert.All(Needs(GroupUse.Documents, None, 96 * Gb), n => Assert.Contains("no model of this type", n.Why));
    }

    [Fact]
    public void The_larger_text_model_only_when_the_whole_group_surely_fits()
    {
        Assert.Equal(Small.Model, Needs(GroupUse.Chatting, None, 0)[0].Suggested!.Model);           // GPU memory not known
        Assert.Equal(Small.Model, Needs(GroupUse.Chatting, None, 30 * Gb)[0].Suggested!.Model);
        Assert.Equal(Big.Model, Needs(GroupUse.Chatting, None, 36 * Gb)[0].Suggested!.Model);
        Assert.Equal(Small.Model, Needs(GroupUse.Documents, None, 36 * Gb)[0].Suggested!.Model);    // 35 fits alone, not beside the others
        // A catalog without sizes: the larger one needs at least 24 GB.
        var unsized = new[] { Big with { Bytes = 0 }, Small with { Bytes = 0 } };
        Assert.Equal(Small.Model, Needs(GroupUse.Chatting, None, 20 * Gb, unsized)[0].Suggested!.Model);
        Assert.Equal(Big.Model, Needs(GroupUse.Chatting, None, 24 * Gb, unsized)[0].Suggested!.Model);
    }

    [Fact]
    public void Your_own_models_come_first_and_only_whats_missing_is_a_download()
    {
        var mine = M("my-chat", ServerKind.Llm, 10);
        var needs = Needs(GroupUse.Documents, new[] { mine, Embed }, 96 * Gb);
        Assert.Equal(new[] { mine.Model, Embed.Model, Rerank.Model }, Suggested(needs));
        Assert.Equal(new[] { mine }, needs[0].Choices);   // no download beside a model that does it
        // With everything there, it's exactly what Help me pick says.
        var all = new[] { mine, Embed, Rerank };
        Assert.Equal(Suggested(GroupPicker.Needs(new[] { GroupUse.Documents }, all, 96 * Gb)), Suggested(Needs(GroupUse.Documents, all, 96 * Gb)));
    }

    [Fact]
    public void A_model_too_big_for_the_GPU_gets_one_that_fits_beside_it()
    {
        var chat = Needs(GroupUse.Chatting, new[] { Huge }, 32 * Gb)[0];
        Assert.Equal(Small.Model, chat.Suggested!.Model);
        Assert.Contains("fits the GPU memory", chat.Why);
        Assert.Contains(Huge, chat.Choices);
        // When the download wouldn't fit either, nothing is offered.
        Assert.Equal(new[] { Huge }, Needs(GroupUse.Chatting, new[] { Huge }, 8 * Gb)[0].Choices);
    }

    [Fact]
    public void Another_Gufos_catalog_gives_the_smallest_of_the_type_or_nothing()
    {
        var needs = Needs(GroupUse.Voice, None, 96 * Gb, new[] { M("tts-large", ServerKind.Tts, 9), M("tts-small", ServerKind.Tts, 2) });
        Assert.Null(needs.Single(n => n.Kind == ServerKind.Asr).Suggested);
        Assert.Equal("tts-small", needs.Single(n => n.Kind == ServerKind.Tts).Suggested!.Model);
        Assert.Equal(Huge.Model, Needs(GroupUse.Chatting, None, 96 * Gb, new[] { Huge })[0].Suggested!.Model);
        Assert.Null(Needs(GroupUse.Images, None, 0, None)[0].Suggested);
    }

    [Fact]
    public void Chatting_and_coding_share_one_download()
    {
        var needs = StarterGroups.Needs(new[] { GroupUse.Chatting, GroupUse.Coding }, None, Catalog, 96 * Gb);
        Assert.Equal(new[] { Big.Model, null }, Suggested(needs));
        Assert.True(needs[1].Shares);
    }

    [Fact]
    public void GPU_memory_is_measured_or_worked_out_from_Windows_or_unknown()
    {
        Assert.Equal(20 * Gb, StarterGroups.ReachableGpuBytes(20 * Gb, 96 * Gb, 32 * Gb));
        Assert.Equal(40 * Gb, StarterGroups.ReachableGpuBytes(0, 16 * Gb, 48 * Gb));
        Assert.Equal(0, StarterGroups.ReachableGpuBytes(0, null, 64 * Gb));
    }

    [Fact]
    public void Creating_leaves_groups_and_settings_that_exist_untouched()
    {
        var s = new AppSettings();
        s.Servers.Clear();
        s.Servers.Add(new ServerProfile { Id = "mine", Name = "Mine", Nickname = "mine", NicknameChosen = true, Kind = ServerKind.Llm, Model = "my-chat", Context = 4096, Port = 8080, IsDefaultSetup = true });
        s.Groups.Add(new ModelGroup { Id = "voice", Name = "Voice", Models = { "mine" } });
        s.LastGroupId = "voice";
        string Existing() => System.Text.Json.JsonSerializer.Serialize(new { Server = s.Servers[0], Group = s.Groups[0], s.LastGroupId, s.StartupGroupId });
        var before = Existing();

        var made = StarterGroups.Create(s, "Voice 2", new[] { M("my-chat", ServerKind.Llm, 10), Asr, Tts });
        Assert.Equal(before, Existing());
        Assert.Equal("Voice 2", made.Group.Name);
        Assert.NotEqual("voice", made.Group.Id);
        Assert.Equal(new[] { "mine" }.Concat(made.Added.Select(p => p.Id)), made.Group.Models);
        Assert.Equal(new[] { Asr.Model, Tts.Model }, made.Added.Select(p => p.Model));
        Assert.All(made.Added, p => { Assert.True(p.IsDefaultSetup); Assert.False(p.StartAutomatically); });
        Assert.Equal(3, s.Servers.Select(p => p.Port).Distinct().Count());

        // Once downloaded, the models keep these settings: no second ones are made.
        Assert.Empty(Setups.Ensure(s, new[] { M("my-chat", ServerKind.Llm, 10), Asr, Tts }));

        Assert.Equal(2, StarterGroups.Undo(s, made, _ => false).Count);
        Assert.Equal(before, Existing());
        Assert.Single(s.Servers);
        Assert.Single(s.Groups);
    }

    [Fact]
    public void On_a_fresh_start_the_first_chat_models_place_is_used_and_undo_empties_it()
    {
        var s = new AppSettings();
        s.Servers.Clear();
        var spot = SettingsStore.DefaultTextServer();
        s.Servers.Add(spot);
        var made = StarterGroups.Create(s, "Chatting", new[] { Small });
        Assert.Same(spot, Assert.Single(s.Servers));
        Assert.Equal(Small.Model, spot.Model);
        Assert.Equal(new[] { spot.Id }, made.Group.Models);

        StarterGroups.Undo(s, made, _ => false);
        Assert.Same(spot, Assert.Single(s.Servers));   // the app keeps its first server
        Assert.Equal(("", "", SettingsStore.DefaultTextServer().Name), (spot.Model, spot.Nickname, spot.Name));
        Assert.Empty(s.Groups);
    }

    [Fact]
    public void Undo_keeps_settings_in_use_elsewhere_or_still_wanted()
    {
        var s = new AppSettings();
        s.Servers.Clear();
        var made = StarterGroups.Create(s, "Voice", new[] { Asr, Tts, Image });
        s.Groups.Add(new ModelGroup { Id = "other", Name = "Other", Models = { made.Added[0].Id } });
        s.StartupGroupId = made.Group.Id;
        var removed = StarterGroups.Undo(s, made, p => p.Model == Tts.Model);
        Assert.Equal(new[] { Image.Model }, removed.Select(p => p.Model));
        Assert.Equal(new[] { Asr.Model, Tts.Model }, s.Servers.Select(p => p.Model));
        Assert.Null(s.StartupGroupId);
        Assert.Equal("other", Assert.Single(s.Groups).Id);
    }

    /// <summary>The suggestions are real: the newest recorded Gufo catalog has each of them, as the type expected.</summary>
    [Fact]
    public void The_suggested_models_are_in_Gufos_catalog()
    {
        var cat = GufoManager.Core.Gufo.ModelCatalog.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "gufo-0.44.0", "model-list.json")))!;
        foreach (var m in Catalog.Where(m => m != Huge))
            Assert.Equal(m.Kind, cat.Find(m.Model)?.ServerKind);
    }
}
