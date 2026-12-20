using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using Xunit;

namespace GufoManager.Tests;

/// <summary>Redesign: setups made from installed models, their nicknames and ports, and the fresh start.</summary>
public class SetupsTests
{
    private static readonly RunnableModel Qwen = new("qwen4-35b-a3b", "Qwen4 35B-A3B", ServerKind.Llm, "qwen4-35b-a3b", 37_000_000_000);
    private static readonly RunnableModel Coder = new("qwen3.8-coder", "Qwen3.8 Coder", ServerKind.Llm, "qwen3.8-coder", 20_000_000_000);
    private static readonly RunnableModel Voice = new("qwen3-tts", "Qwen3 TTS", ServerKind.Tts, "qwen3-tts", 2_000_000_000);
    private static readonly RunnableModel Own = new("own-1", "My GGUF", ServerKind.Llm, @"C:\llm\my.gguf", 9_000_000_000, OwnModelId: "own-1");

    private static AppSettings Fresh() { var s = new AppSettings(); Setups.FreshStart(s, null); s.Servers.Clear(); return s; }

    [Fact]
    public void Every_installed_model_gets_one_default_setup_with_a_stable_port()
    {
        var s = Fresh();
        var added = Setups.Ensure(s, new[] { Qwen, Coder, Voice, Own });
        Assert.Equal(4, added.Count);
        Assert.All(added, p => Assert.True(p.IsDefaultSetup));
        Assert.Equal(new[] { 8080, 8090, 8082, 8091 }, added.Select(p => p.Port));
        Assert.Equal(new[] { "qwen4-35b-a3b", "qwen3.8-coder", "qwen3-tts", "own-1" }, added.Select(p => p.Nickname));
        Assert.Equal("own-1", added[3].OwnModel);
        Assert.Empty(Setups.Ensure(s, new[] { Qwen, Coder, Voice, Own }));   // stable: nothing new the second time
        Assert.Equal(8080, Setups.For(s, Qwen).Single().Port);
    }

    [Fact]
    public void Another_setup_is_a_named_copy_with_its_own_nickname_and_port()
    {
        var s = Fresh();
        Setups.Ensure(s, new[] { Qwen });
        var main = Setups.For(s, Qwen)[0];
        main.Context = 65536;
        var copy = Setups.AddCopy(s, main, Qwen, "Long context");
        Assert.Equal("qwen4-35b-a3b-long-context", copy.Nickname);
        Assert.Equal("Qwen4 35B-A3B · Long context", copy.Name);
        Assert.Equal(65536, copy.Context);
        Assert.NotEqual(main.Port, copy.Port);
        Assert.False(copy.IsDefaultSetup);
        Assert.Same(main, Setups.For(s, Qwen)[0]);
        Setups.MakeDefault(s, copy);
        Assert.Same(copy, Setups.For(s, Qwen)[0]);
        Assert.Same(copy, Setups.Resolve(s, "qwen4-35b-a3b", new[] { Qwen }));          // plain model name: the default setup
        Assert.Same(copy, Setups.Resolve(s, copy.Nickname, new[] { Qwen }));             // a nickname: that setup
        main.Nickname = "qwen4-fast";
        Assert.Same(main, Setups.Resolve(s, "qwen4-fast", new[] { Qwen }));
        Assert.Null(Setups.Resolve(s, "nope", new[] { Qwen }));
    }

    [Fact]
    public void The_fresh_starts_place_becomes_the_first_chat_models_setup()
    {
        var s = new AppSettings();
        Setups.FreshStart(s, null);
        var spot = s.Servers[0];
        Setups.Ensure(s, new[] { Voice, Qwen, Coder });
        Assert.Same(spot, s.Servers[0]);
        Assert.Equal("qwen4-35b-a3b", spot.Model);
        Assert.Equal("qwen4-35b-a3b", spot.Nickname);
        Assert.Equal(8080, spot.Port);
        Assert.Equal(4 - 1, s.Servers.Count);
    }

    [Fact]
    public void A_text_server_given_a_model_first_takes_the_models_name()
    {
        var s = new AppSettings();
        Setups.FreshStart(s, null);
        s.Servers[0].Model = "qwen4-35b-a3b";   // the old text server picked a model before the setups were made
        Setups.Ensure(s, new[] { Qwen });
        Assert.Equal(Qwen.Display, s.Servers[0].Name);
        Assert.True(s.Servers[0].IsDefaultSetup);
    }

    [Fact]
    public void Nicknames_are_plain_and_unique()
    {
        var s = Fresh();
        Setups.Ensure(s, new[] { Qwen, Coder });
        var a = Setups.For(s, Qwen)[0];
        Assert.Equal("qwen4-35b-a3b", Setups.Slug("Qwen4 35B-A3B"));
        Assert.Null(Setups.NicknameProblem(s, "fast-chat", a));
        Assert.NotNull(Setups.NicknameProblem(s, "fast/chat", a));
        Assert.NotNull(Setups.NicknameProblem(s, "", a));
        Assert.Contains("already", Setups.NicknameProblem(s, "qwen3.8-coder", a));
        Assert.Equal("qwen3.8-coder-2", Setups.UniqueNickname(s, "qwen3.8-coder"));
    }

    [Fact]
    public void Fresh_start_backs_up_once_and_forgets_servers_and_profiles_only()
    {
        var dir = Directory.CreateTempSubdirectory("gm-redesign").FullName;
        try
        {
            var file = Path.Combine(dir, "settings.json");
            File.WriteAllText(file, "{\"old\":true}");
            var s = new AppSettings { GatewayEnabled = true, ModelsDir = @"C:\llm\gufo", LastProfileId = "p" };
            s.Servers.Add(new ServerProfile { Id = "old", Port = 9000 });
            s.Profiles.Add(new TaskProfile { Id = "p", Name = "Old" });
            var backup = Setups.FreshStart(s, file, now: new DateTime(2026, 12, 20, 9, 5, 0));
            Assert.Equal(Path.Combine(dir, "settings.before-redesign-20261220-090500.json"), backup);
            Assert.Equal("{\"old\":true}", File.ReadAllText(backup!));
            Assert.Single(s.Servers);
            Assert.Empty(s.Profiles);
            Assert.Null(s.LastProfileId);
            Assert.True(s.GatewayEnabled);
            Assert.Equal(@"C:\llm\gufo", s.ModelsDir);
            Assert.Null(Setups.FreshStart(s, file));   // once only
            File.WriteAllText(file, "{\"new\":true}");
            s.Layout = 0;
            var second = Setups.FreshStart(s, file, now: new DateTime(2026, 12, 20, 9, 5, 0));   // same second: its own name
            Assert.NotEqual(backup, second);
            Assert.Equal("{\"old\":true}", File.ReadAllText(backup!));   // no earlier copy is overwritten
            Assert.Equal("{\"new\":true}", File.ReadAllText(second!));
            for (int i = 0; i < 6; i++) { s.Layout = 0; Setups.FreshStart(s, file, now: new DateTime(2026, 12, 21, 10, i, 0)); }
            Assert.Equal(Setups.KeepBackups + 1, Directory.GetFiles(dir, "settings.before-redesign-*.json").Length);
            Assert.True(File.Exists(backup));                    // the first copy is kept for good
            Assert.False(File.Exists(second));                   // later ones rotate, oldest first
            s.Layout = 0;
            Assert.Equal("", Setups.FreshStart(s, file, corrupt: true));   // a file that didn't parse isn't copied as the backup
        }
        finally { Directory.Delete(dir, true); }
    }
    [Fact]
    public void Unused_text_after_four_weeks_only()
    {
        var now = new DateTime(2026, 12, 20);
        Assert.Equal("", Setups.UnusedText(null, now));
        Assert.Equal("", Setups.UnusedText(now.AddDays(-20), now));
        Assert.Equal("Last used 5 weeks ago", Setups.UnusedText(now.AddDays(-36), now));
        Assert.Equal("Last used 3 months ago", Setups.UnusedText(now.AddDays(-95), now));
    }
    [Fact]
    public void A_model_name_means_its_default_setup_even_when_the_first_setup_has_that_nickname()
    {
        var s = Fresh();
        Setups.Ensure(s, new[] { Qwen });
        var first = Setups.For(s, Qwen).Single();
        var longer = Setups.AddCopy(s, first, Qwen, "long");
        Setups.MakeDefault(s, longer);
        Assert.Same(longer, Setups.Resolve(s, "qwen4-35b-a3b", new[] { Qwen }));       // MCP
        Assert.Same(longer, Setups.Resolve(s, longer.Nickname, new[] { Qwen }));
        // The Gateway, by the same rule
        GufoManager.Core.Gateway.GatewayServer G(ServerProfile p) => new(p.Id, p.Name, "llm", "http://127.0.0.1/v1", "qwen4-35b-a3b", p.Model, true, false, p.Nickname, p.IsDefaultSetup);
        var now = new GufoManager.Core.Gateway.GatewaySnapshot(new[] { G(first), G(longer) }, null, Array.Empty<TaskProfile>());
        Assert.Equal(longer.Id, GufoManager.Core.Gateway.GatewayRouter.Resolve("qwen4-35b-a3b", now).Server!.Id);
    }

    [Fact]
    public void A_nickname_may_not_take_another_models_name_an_alias_or_a_reserved_name()
    {
        var s = Fresh();
        Setups.Ensure(s, new[] { Qwen, Coder });
        var q = Setups.For(s, Qwen).Single();
        var others = Setups.OtherModelNames(new[] { Qwen, Coder }, Qwen).ToList();
        Setups.For(s, Coder).Single().Nickname = "coder-main";
        Assert.Contains("another model", Setups.NicknameProblem(s, "QWEN3.8-coder", q, others));
        Assert.NotNull(Setups.NicknameProblem(s, "default", q, others));
        Assert.NotNull(Setups.NicknameProblem(s, "bad/name", q, others));
        s.Profiles.Add(new TaskProfile { Id = "p", Name = "Code", Aliases = { ["coder"] = q.Id } });
        Assert.Contains("alias", Setups.NicknameProblem(s, "coder", q, others));
        Assert.Null(Setups.NicknameProblem(s, "Qwen 27 Main_2", q, others));          // spaces and _ as in aliases
        Assert.Null(Setups.NicknameProblem(s, "qwen4-35b-a3b", q, others));           // its own model's name
        Assert.Equal("qwen3.8-coder-2", Setups.UniqueNickname(s, "qwen3.8-coder", null, others));
    }
    [Fact]
    public void A_loaded_settings_file_keeps_this_pcs_layout_and_startup_and_tidies_setups()
    {
        var here = Fresh();
        Setups.Ensure(here, new[] { Qwen });
        var old = new AppSettings { GufoDir = @"D:\Gufo", StartupProfileId = "p", Layout = 0 };
        old.Servers.Add(new ServerProfile { Id = "x", Model = "m", Port = 9000 });
        old.Profiles.Add(new TaskProfile { Id = "p", Name = "Old" });
        Assert.Contains(SettingsTransfer.KeptHere(here, old), l => l.Contains("before the new Server", StringComparison.Ordinal));
        SettingsTransfer.ApplyInto(here, old);
        Assert.Equal(Setups.Layout, here.Layout);
        Assert.Null(here.StartupProfileId);
        Assert.Empty(here.Profiles);
        Assert.Single(here.Servers);                                   // an old file's servers aren't loaded
        Assert.Equal(@"D:\Gufo", here.GufoDir);

        var now = new AppSettings { Layout = Setups.Layout, StartupProfileId = "p" };
        var mine = Setups.For(here, Qwen).Single();
        now.Servers.Add(new ServerProfile { Id = "dup", Model = "qwen3.8-coder", Nickname = mine.Nickname, Port = mine.Port });
        SettingsTransfer.ApplyInto(here, now);
        Assert.Null(here.StartupProfileId);
        Assert.Equal(2, here.Servers.Select(p => p.Nickname.ToLowerInvariant()).Distinct().Count());
        Assert.Equal(2, here.Servers.Select(p => p.Port).Distinct().Count());
    }

    [Fact]
    public void Aliases_ignore_case_after_loading()
    {
        var t = System.Text.Json.JsonSerializer.Deserialize<TaskProfile>("{\"Aliases\":{\"Code\":\"a\"}}", SettingsStore.Json)!;
        Assert.True(t.Aliases.ContainsKey("code"));
    }
    [Fact]
    public void A_deleted_setups_port_isnt_handed_out_again_soon()
    {
        var s = Fresh();
        Setups.Ensure(s, new[] { Qwen });
        var p = Setups.For(s, Qwen).Single();
        s.Servers.Remove(p);
        Setups.Retire(s, p.Port);
        Assert.NotEqual(p.Port, Setups.AutoPort(s, ServerKind.Llm));
        for (int i = 0; i < 25; i++) Setups.Retire(s, 20000 + i);
        Assert.Equal(20, s.RetiredPorts.Count);
    }
}
