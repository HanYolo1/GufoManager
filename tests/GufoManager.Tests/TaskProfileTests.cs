using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>v0.6: task profiles, named sets of servers switched in one go.</summary>
public class TaskProfileTests
{
    private const long GiB = 1L << 30;

    private static List<ServerNow> Now() => new()
    {
        new("text", "Text server (Qwen4)", true, "1 request in progress (since 12:26:58)", 39 * GiB, new MemoryEstimate(39 * GiB, true)),
        new("asr", "Speech to text (whisper, port 8081)", false, null, 0, new MemoryEstimate(2 * GiB, false)),
        new("image", "Image (flux, port 8085)", false, null, 0, new MemoryEstimate(30 * GiB, true)),
        new("embedding", "Embeddings (gemma, port 8083)", true, null, 1 * GiB, null),
    };

    private static TaskProfile Art => new() { Id = "art", Name = "Art", Servers = { "image", "embedding" } };

    [Fact]
    public void Plan_stops_what_isnt_in_the_profile_and_starts_what_is()
    {
        var plan = ProfileSwitch.Plan(Art, Now());
        Assert.Equal(new[] { "text" }, plan.Stop.Select(s => s.Id));
        Assert.Equal(new[] { "image" }, plan.Start.Select(s => s.Id));
        Assert.Equal(new[] { "embedding" }, plan.Keep.Select(s => s.Id));
        Assert.True(plan.CutsSomethingOff);
        Assert.False(plan.NothingToDo);
    }

    [Fact]
    public void Matches_when_exactly_its_servers_run()
    {
        var coding = new TaskProfile { Name = "Coding", Servers = { "text", "embedding", "gone-server" } };
        Assert.True(ProfileSwitch.Matches(coding, Now()));   // a removed server doesn't count
        Assert.False(ProfileSwitch.Matches(Art, Now()));
    }

    [Fact]
    public void Memory_after_counts_stops_and_starts()
    {
        var plan = ProfileSwitch.Plan(Art, Now());
        Assert.Equal(43 * GiB - 39 * GiB + 30 * GiB, ProfileSwitch.UsedAfter(plan, 43 * GiB));
    }

    [Fact]
    public void Preview_says_what_stops_starts_and_the_memory_after()
    {
        var mem = new MemoryPlan(115 * GiB, 43 * GiB, new[] { new MemoryUse("Text server", 39 * GiB) }, 90);
        var text = ProfileSwitch.Preview("Art", ProfileSwitch.Plan(Art, Now()), mem);
        Assert.StartsWith("Switch to \"Art\"?", text);
        Assert.Contains("Stops Text server (Qwen4), starts Image (flux, port 8085).", text);
        Assert.Contains("Text server (Qwen4): 1 request in progress (since 12:26:58).", text);
        Assert.Contains("GPU memory afterwards: about 34.0 GB of 115.0 GB (30%).", text);
        Assert.Contains("Stopping now cuts that off.", text);
        Assert.DoesNotContain("Embeddings", text);   // what keeps running isn't listed
    }

    [Fact]
    public void Preview_says_how_long_the_starts_take()
    {
        var plan = new SwitchPlan(Array.Empty<ServerNow>(), new[] { new ServerNow("a", "Voice", false, LoadSeconds: 25), new ServerNow("b", "Chat", false, LoadSeconds: 50) }, Array.Empty<ServerNow>());
        Assert.Equal("about 1 minute", ProfileSwitch.TimeText(plan));
        Assert.Contains("Starts Voice and Chat, about 1 minute.", ProfileSwitch.Preview("X", plan, null));
        Assert.Equal("", ProfileSwitch.TimeText(plan with { Start = new[] { new ServerNow("a", "Voice", false) } }));
    }

    [Fact]
    public void Preview_warns_past_the_threshold_and_about_unknown_sizes()
    {
        var all = new TaskProfile { Name = "Everything", Servers = { "text", "asr", "image", "embedding" } };
        var mem = new MemoryPlan(80 * GiB, 43 * GiB, Array.Empty<MemoryUse>(), 90);
        var now = Now();
        now[1] = now[1] with { Estimate = null };
        var text = ProfileSwitch.Preview("Everything", ProfileSwitch.Plan(all, now), mem);
        Assert.Contains("about 73.0 GB of 80.0 GB (91%), past your 90% warning", text);
        Assert.Contains("not counting servers whose size isn't known", text);
    }

    [Fact]
    public void Saving_takes_whats_running_and_ids_are_unique()
    {
        var existing = new List<TaskProfile> { new() { Id = "coding" } };
        var p = ProfileSwitch.FromRunning(" Coding ", Now(), existing);
        Assert.Equal("coding-2", p.Id);
        Assert.Equal("Coding", p.Name);
        Assert.Equal(new[] { "text", "embedding" }, p.Servers);
        Assert.Equal("profile", ProfileSwitch.NewId("!!", existing));
        Assert.Equal("voice-chat", ProfileSwitch.NewId("Voice chat", existing));
    }

    [Fact]
    public void Removing_a_server_drops_it_from_profiles()
    {
        var profiles = new List<TaskProfile> { Art, new() { Servers = { "image" } } };
        ProfileSwitch.Forget(profiles, "image");
        Assert.DoesNotContain(profiles, p => p.Servers.Contains("image"));
    }

    [Fact]
    public void Profiles_travel_with_exported_settings()
    {
        var s = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\m" };
        s.Profiles.Add(Art);
        var back = SettingsTransfer.Read(SettingsTransfer.Export(s));
        Assert.Equal("Art", Assert.Single(back.Profiles).Name);
        var empty = new AppSettings { GufoDir = @"C:\Gufo", ModelsDir = @"C:\m" };
        Assert.Contains("Task profiles: (none) → Art [image embedding]", SettingsTransfer.Differences(empty, back));
    }

    [Fact]
    public void A_kept_setup_with_another_context_restarts_and_the_preview_says_so()
    {
        var profile = new TaskProfile { Name = "Long", Servers = { "a", "b" }, Context = { ["a"] = 131072 } };
        var now = new[]
        {
            new ServerNow("a", "Qwen4 35B", true, Context: 32768, OwnContext: 32768),    // runs with its own: restarts
            new ServerNow("b", "Qwen4 4B", true, Context: 16384, OwnContext: 16384),     // the profile asks for its own: kept
        };
        var plan = ProfileSwitch.Plan(profile, now);
        Assert.Equal(new[] { "a" }, plan.Stop.Select(s => s.Id));
        Assert.Equal(new[] { "a" }, plan.Start.Select(s => s.Id));
        Assert.Equal(new[] { "b" }, plan.Keep.Select(s => s.Id));
        Assert.False(ProfileSwitch.Matches(profile, now));
        Assert.Contains("Restarts Qwen4 35B with the profile's context", ProfileSwitch.Preview("Long", plan, null));
        Assert.DoesNotContain("stops", ProfileSwitch.Preview("Long", plan, null));
        // Already running with the profile's context: nothing to do. Unknown context (0): never restarted for it.
        Assert.True(ProfileSwitch.Matches(profile, new[] { now[0] with { Context = 131072 }, now[1] }));
        Assert.True(ProfileSwitch.Matches(profile, new[] { now[0] with { Context = 0 }, now[1] }));
    }

    [Fact]
    public void Only_a_profile_start_keeps_the_profile_context()
    {
        var p = new ServerProfile { Context = 32768, RunContext = 131072 };
        Assert.Equal(131072, p.StartContext);
        var s = new AppSettings { GufoDir = @"C:\nowhere-gufo-test" };
        var m = new ServerManager(() => s, new GufoCli(() => s));
        m.Start(p);   // by hand (fails here: no gufo), so its own context
        Assert.Equal(32768, p.StartContext);
        p.RunContext = 131072; p.ProfileStart = true;
        m.Start(p);
        Assert.Equal(131072, p.StartContext);
        Assert.False(p.ProfileStart);
    }
}
