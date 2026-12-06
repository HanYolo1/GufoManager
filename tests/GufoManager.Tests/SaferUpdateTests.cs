using GufoManager.Core.Updates;

namespace GufoManager.Tests;

/// <summary>v0.7: pinning, installing tonight, breaking changes that touch the servers' options, option checks.</summary>
public class SaferUpdateTests
{
    private static GufoRelease Release(string tag) => new(tag, tag, null, false, "", "", null, null);

    [Fact]
    public void Pinned_version_holds_back_newer_releases_only()
    {
        Assert.True(UpdatePolicy.HeldBack("0.40.0", Release("v0.41.0")));
        Assert.False(UpdatePolicy.HeldBack("0.40.0", Release("v0.40.0")));
        Assert.False(UpdatePolicy.HeldBack(null, Release("v0.41.0")));
        Assert.False(UpdatePolicy.HeldBack("", Release("v0.41.0")));
    }

    [Fact]
    public void Tonight_is_the_next_3_am()
    {
        Assert.Equal(new DateTime(2026, 12, 7, 3, 0, 0), UpdatePolicy.NextNight(new DateTime(2026, 12, 6, 14, 0, 0)));
        Assert.Equal(new DateTime(2026, 12, 6, 3, 0, 0), UpdatePolicy.NextNight(new DateTime(2026, 12, 6, 1, 30, 0)));
    }

    [Fact]
    public void Scheduled_install_waits_for_its_time_and_a_quiet_moment()
    {
        var s = new ScheduledUpdate("v0.41.0", new DateTime(2026, 12, 7, 3, 0, 0));
        Assert.False(UpdatePolicy.Due(s, new DateTime(2026, 12, 7, 2, 59, 0), false, false));
        Assert.True(UpdatePolicy.Due(s, new DateTime(2026, 12, 7, 3, 1, 0), false, false));
        Assert.False(UpdatePolicy.Due(s, new DateTime(2026, 12, 7, 3, 1, 0), true, false));
        Assert.False(UpdatePolicy.Due(s, new DateTime(2026, 12, 7, 3, 1, 0), false, true));
        Assert.True(UpdatePolicy.Due(s, new DateTime(2026, 12, 7, 9, 0, 0), false, false));   // missed the night: next quiet moment
        Assert.False(UpdatePolicy.Due(null, DateTime.Now, false, false));
    }

    private static readonly string[] Args = { "serve", "--port", "8080", "llm", "--model", "qwen4", "--context=131072", "--sessions", "2", "--speculative", "mtp" };

    [Fact]
    public void Help_command_follows_the_subcommand()
    {
        Assert.Equal(new[] { "serve", "llm", "--help" }, UpdatePolicy.HelpCommandFor(Args));
        Assert.Equal(new[] { "serve", "asr", "--help" }, UpdatePolicy.HelpCommandFor(new[] { "serve", "--port", "8081", "--host", "0.0.0.0", "asr", "--model", "x" }));
    }

    [Fact]
    public void Options_missing_from_help_are_reported()
    {
        var help = """
            Model:
              -m, --model <PATH>   Path to GGUF model file (required)
              -c, --context <N>    Context tokens per session
            Server:
              -p, --port <N>       Port to listen on
              -j, --sessions <N>   Preallocated GPU request sessions
            """;
        var used = UpdatePolicy.UsedOptions(Args);
        Assert.Equal(new[] { "--port", "--model", "--context", "--sessions", "--speculative" }, used);
        Assert.Equal(new[] { "--speculative" }, UpdatePolicy.Unknown(used, UpdatePolicy.HelpOptions(help)));
        Assert.Empty(UpdatePolicy.Unknown(used, new HashSet<string>()));   // no help text: nothing to say
        Assert.Empty(UpdatePolicy.Unknown(used, UpdatePolicy.HelpOptions("fake gufo serve llm --help")));   // not real help
        Assert.Equal("Text server: --speculative, --foo\nSpeech: --bar",
            UpdatePolicy.Describe(new[] { new OptionProblem("Text server", "--speculative"), new OptionProblem("Text server", "--foo"), new OptionProblem("Speech", "--bar") }));
    }

    [Fact]
    public void Breaking_changes_that_mention_used_options_are_picked_out()
    {
        var breaking = new[]
        {
            "--speculative now defaults to off",
            "Removed the sessions-v1 cache format",
            "Renamed --ctx to --context",
            "The image server needs --vae",
            "cli: run gufo extension and model in Rust (#1582)",
            "cache-disk now needs an absolute path",
        };
        var hits = UpdatePolicy.BreakingHits(breaking, new[] { "--speculative", "--context", "--port", "--model", "--cache-disk" });
        Assert.Equal(new[] { "--speculative now defaults to off", "Renamed --ctx to --context", "cache-disk now needs an absolute path" }, hits);
    }
}
