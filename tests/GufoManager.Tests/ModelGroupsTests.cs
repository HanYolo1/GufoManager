using GufoManager.Core.Servers;

namespace GufoManager.Tests;

public class ModelGroupsTests
{
    private static ServerNow S(string id, bool running, long gpu = 0) =>
        new(id, id.ToUpperInvariant(), running, null, gpu, null);
    private static ModelGroup G(string name, params string[] models) => new() { Id = name.ToLowerInvariant(), Name = name, Models = models.ToList() };
    private static string Ids(IEnumerable<ServerNow> s) => string.Join(",", s.Select(x => x.Id));

    [Fact]
    public void Start_leaves_everything_else_running()
    {
        var plan = ModelGroups.Start(G("Coding", "a", "b"), new[] { S("a", true), S("b", false), S("other", true) });
        Assert.Empty(plan.Stop);
        Assert.Equal("b", Ids(plan.Start));
        Assert.Equal("a", Ids(plan.Keep));
    }

    [Fact]
    public void Switch_stops_what_isnt_in_the_group()
    {
        var plan = ModelGroups.Switch(G("Coding", "a", "b"), new[] { S("a", true), S("b", false), S("other", true), S("idle", false) });
        Assert.Equal("other", Ids(plan.Stop));
        Assert.Equal("b", Ids(plan.Start));
        Assert.Equal("a", Ids(plan.Keep));
    }

    [Fact]
    public void Stop_keeps_a_model_another_running_group_uses()
    {
        var coding = G("Coding", "a", "b"); var voice = G("Voice", "b", "c");
        var servers = new[] { S("a", true), S("b", true), S("c", true) };
        var plan = ModelGroups.Stop(coding, servers, new[] { coding, voice });
        Assert.Equal("a", Ids(plan.Stop));
        Assert.Equal("b", Ids(plan.Keep));
        Assert.Equal("Voice", Assert.Single(ModelGroups.SharedWith("b", coding, servers, new[] { coding, voice })).Name);
    }

    [Fact]
    public void Stop_isnt_held_back_by_a_group_that_doesnt_fully_run_or_only_repeats_its_models()
    {
        var coding = G("Coding", "a", "b"); var voice = G("Voice", "b", "c"); var small = G("Small", "b");
        var plan = ModelGroups.Stop(coding, new[] { S("a", true), S("b", true), S("c", false) }, new[] { coding, voice, small });
        Assert.Equal("a,b", Ids(plan.Stop));
        Assert.Empty(plan.Keep);
    }

    [Theory]
    [InlineData(false, false, GroupState.Stopped, "Stopped")]
    [InlineData(true, false, GroupState.Partly, "1 of 2 running")]
    [InlineData(true, true, GroupState.Running, "Running")]
    public void State_says_how_much_runs(bool a, bool b, GroupState state, string text)
    {
        var servers = new[] { S("a", a), S("b", b), S("other", true) };
        Assert.Equal(state, ModelGroups.State(G("Coding", "a", "b", "deleted"), servers));
        Assert.Equal(text, ModelGroups.StateText(G("Coding", "a", "b", "deleted"), servers));
    }

    [Fact]
    public void A_group_with_no_models_left_starts_and_stops_nothing()
    {
        var g = G("Old", "deleted"); var servers = new[] { S("a", true) };
        Assert.Equal(GroupState.Empty, ModelGroups.State(g, servers));
        Assert.True(ModelGroups.Start(g, servers).NothingToDo);
        Assert.True(ModelGroups.Stop(g, servers, new[] { g }).NothingToDo);
    }

    [Fact]
    public void Names_are_unique_and_ids_survive()
    {
        var groups = new List<ModelGroup> { G("Coding") };
        Assert.NotNull(ModelGroups.NameProblem(" coding ", groups));
        Assert.Null(ModelGroups.NameProblem("coding", groups, groups[0]));
        Assert.NotNull(ModelGroups.NameProblem(" ", groups));
        Assert.NotNull(ModelGroups.NameProblem("a\nb", groups));
        Assert.NotNull(ModelGroups.NameProblem(new string('x', ModelGroups.MaxName + 1), groups));
        Assert.Equal("coding-2", ModelGroups.NewId("Coding", groups));
        Assert.Equal("group", ModelGroups.NewId("!!", groups));
    }

    [Fact]
    public void Deleted_settings_leave_every_group_and_say_where_they_were()
    {
        var a = G("A", "x", "y"); var b = G("B", "z"); var c = G("C", "y");
        var had = ModelGroups.Forget(new[] { a, b, c }, "y");
        Assert.Equal(new[] { (a, 1), (c, 0) }, had);
        Assert.Equal(new[] { "x" }, a.Models);
        Assert.Empty(c.Models);
    }

    [Fact]
    public void Undo_puts_a_model_back_where_it_was_and_leaves_later_edits_alone()
    {
        var a = G("A", "x", "y", "z"); var c = G("C", "y");
        var had = ModelGroups.Forget(new[] { a, c }, "y");
        a.Models.Add("new");
        c.Models.Add("y");   // added again meanwhile
        ModelGroups.PutBack(had, "y");
        Assert.Equal(new[] { "x", "y", "z", "new" }, a.Models);
        Assert.Equal(new[] { "y" }, c.Models);
    }

    [Fact]
    public void The_start_question_names_what_starts_and_the_stop_question_what_it_cuts_off()
    {
        var servers = new[] { S("a", true) with { Busy = "1 request in progress" }, S("b", false) };
        var g = G("Coding", "a", "b");
        Assert.StartsWith("Start \"Coding\"?", GroupSwitch.StartPreview("Coding", ModelGroups.Start(g, servers), null));
        Assert.Contains("A: 1 request in progress.", GroupSwitch.StopPreview("Coding", ModelGroups.Stop(g, servers, new[] { g })));
    }

    [Fact]
    public void Stop_keeps_what_a_started_group_needs_even_while_its_other_model_loads()
    {
        var coding = G("Coding", "a", "b"); var voice = G("Voice", "a", "c"); var small = G("Small", "a");
        var servers = new[] { S("a", true), S("b", true), S("c", false) };
        var all = new[] { coding, voice, small };
        Assert.Equal("a,b", string.Join(",", ModelGroups.Stop(coding, servers, all).Stop.Select(x => x.Id)));
        Assert.Equal("b", string.Join(",", ModelGroups.Stop(coding, servers, all, new HashSet<string> { voice.Id }).Stop.Select(x => x.Id)));
        Assert.Equal("b", string.Join(",", ModelGroups.Stop(coding, servers, all, new HashSet<string> { small.Id }).Stop.Select(x => x.Id)));
    }

    [Fact]
    public void A_connections_start_follows_only_its_own_groups()
    {
        var mine = G("Mine", "m", "x"); var other = G("Other", "m", "y");
        var all = new[] { other, mine };
        Assert.Same(other, ModelGroups.ForStart("m", new[] { other }, all));
        // Its model is also in a group in use that it can't see: that group's other models are never up for stopping.
        Assert.Same(mine, ModelGroups.ForStart("m", new[] { other }, new[] { mine }));
        Assert.Null(ModelGroups.ForStart("y", new[] { other }, new[] { mine }));
    }

    [Fact]
    public void Old_profiles_in_a_settings_file_dont_become_groups()
    {
        var s = System.Text.Json.JsonSerializer.Deserialize<GufoManager.Core.Settings.AppSettings>(
            "{\"Profiles\":[{\"Id\":\"coding\",\"Name\":\"Coding\",\"Servers\":[\"text\"]}]}", GufoManager.Core.Settings.SettingsStore.Json)!;
        Assert.Empty(s.Groups);
    }

    [Fact]
    public void A_group_is_in_use_while_all_of_it_runs_or_while_some_of_a_started_one_does()
    {
        var servers = new[] { S("a", true), S("b", false), S("c", false) };
        var full = G("Full", "a"); var part = G("Part", "a", "b"); var off = G("Off", "c");
        var all = new[] { full, part, off };
        string Use(string? last, params string[] started) => string.Join(",", ModelGroups.InUse(all, servers, started.ToHashSet(), last).Select(g => g.Name));
        Assert.Equal("Full", Use(null));
        Assert.Equal("Full,Part", Use(null, part.Id, off.Id));   // Off was started, but nothing of it runs now
        Assert.Equal("Full", Use(off.Id));
        // Nothing runs: the last one started, so its models can start again when an app asks.
        Assert.Equal("Off", string.Join(",", ModelGroups.InUse(all, new[] { S("a", false), S("b", false), S("c", false) }, new HashSet<string>(), off.Id).Select(g => g.Name)));
    }

    [Fact]
    public void A_groups_rules_survive_saving_and_show_in_the_history()
    {
        var json = GufoManager.Core.Settings.SettingsStore.Json;
        var before = new GufoManager.Core.Settings.AppSettings { Groups = { G("Coding", "a") } };
        var after = System.Text.Json.JsonSerializer.Deserialize<GufoManager.Core.Settings.AppSettings>(System.Text.Json.JsonSerializer.Serialize(before, json), json)!;
        Assert.True(after.Groups[0].Rules.Same(before.Groups[0].Rules));
        after.Groups[0].Rules = new GroupRules { OnDemand = OnDemand.AskFirst, WhenFull = WhenFull.Refuse, NoAnswer = WhenFull.Refuse };
        after = System.Text.Json.JsonSerializer.Deserialize<GufoManager.Core.Settings.AppSettings>(System.Text.Json.JsonSerializer.Serialize(after, json), json)!;
        Assert.Equal(OnDemand.AskFirst, after.Groups[0].Rules.OnDemand);
        Assert.Contains("group Coding: asks you before starting for an app; when it doesn't fit, refuses", GufoManager.Core.Settings.SettingsHistory.Changes(before, after));
    }

    [Fact]
    public void Loading_a_settings_file_never_lets_apps_stop_models_started_by_hand()
    {
        var here = new GufoManager.Core.Settings.AppSettings { Layout = Setups.Layout };
        GufoManager.Core.Settings.SettingsTransfer.ApplyInto(here, new GufoManager.Core.Settings.AppSettings { Layout = Setups.Layout, MayStopHandStarted = true, StartAnswerSeconds = 120 });
        Assert.False(here.MayStopHandStarted);
        Assert.Equal(120, here.StartAnswerSeconds);
    }
}
