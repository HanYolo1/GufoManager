using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Updates;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>
/// 0.13.1: contract tests against output recorded from a real gufo.exe (Fixtures/gufo-VERSION: --version, --help,
/// serve and serve KIND --help, model --help, model list --json, and log lines from a text server), with personal
/// paths replaced. When Gufo changes its options, JSON or log format, these break, instead of the app. To add a
/// version, record the same commands into a new folder (read-only: no server is started) and add it to Versions.
/// </summary>
public class GufoContractTests
{
    public static readonly TheoryData<string> Versions = new() { "0.40.0", "0.41.0", "0.42.0", "0.43.0", "0.44.0", "0.46.0" };
    /// <summary>
    /// The versions also recorded with a running server: its log (text-log.txt) and a gufo eval run (eval-*). 0.43.0's
    /// help and catalog were recorded on 18 Dec, 0.44.0's on 21 Dec, 0.46.0's on 1 Jan; these follow once a server has run on it (its release notes change no
    /// log or eval line Gufo Manager reads).
    /// </summary>
    public static readonly TheoryData<string> RunVersions = new() { "0.40.0", "0.41.0", "0.42.0" };

    private static string Dir(string version) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "gufo-" + version);
    private static string Read(string version, string file) => File.ReadAllText(Path.Combine(Dir(version), file)).ReplaceLineEndings("\n");

    /// <summary>The kinds a version has: audio-generation came with 0.42.0.</summary>
    private static IEnumerable<ServerKind> KindsOf(string version) =>
        Enum.GetValues<ServerKind>().Where(k => k != ServerKind.AudioGeneration || new Version(version) >= new Version(0, 42, 0));

    [Theory, MemberData(nameof(Versions))]
    public void The_version_line_parses(string version)
    {
        var v = GufoCli.ParseVersion(Read(version, "version.txt"));
        Assert.NotNull(v);
        Assert.Equal(version, v!.Version);
        Assert.Equal(new Version(version), GufoCli.ParseVersionNumber(v.Version));
    }

    [Theory, MemberData(nameof(Versions))]
    public void Every_server_kind_is_a_serve_subcommand(string version)
    {
        var serve = Read(version, "serve-help.txt");
        foreach (var k in KindsOf(version))
        {
            Assert.Matches(@"(?m)^\s+" + k.Subcommand() + @"\s", serve);
            Assert.True(File.Exists(Path.Combine(Dir(version), $"serve-{k.Subcommand()}-help.txt")), $"no recorded help for serve {k.Subcommand()}");
        }
    }

    /// <summary>A profile that sets every option the app's own fields can set.</summary>
    private static ServerProfile Everything(ServerKind kind) => new()
    {
        Kind = kind, Port = 8080, Host = "127.0.0.1", Model = "some-model", Sessions = 2, Context = 65536,
        StallTimeout = true, StallTimeoutSeconds = 120, DiskCache = true, DiskCacheGb = 8, Mtp = true,
    };

    [Theory, MemberData(nameof(Versions))]
    public void Every_option_the_app_sends_is_one_gufo_lists(string version)
    {
        foreach (var kind in KindsOf(version))
        {
            var listed = UpdatePolicy.HelpOptions(Read(version, $"serve-{kind.Subcommand()}-help.txt"));
            Assert.True(UpdatePolicy.IsServeHelp(listed), $"serve {kind.Subcommand()} --help doesn't look like serve help");
            var args = ServerArgs.Build(Everything(kind), ServerArgs.Draft.Mtp(@"C:\models\mtp.gguf"), @"C:\cache");
            // serve's own --port and --host come before the subcommand; Gufo lists them in each subcommand's help too.
            var unknown = UpdatePolicy.Unknown(UpdatePolicy.UsedOptions(args), listed);
            Assert.True(unknown.Count == 0, $"serve {kind.Subcommand()} doesn't take {string.Join(", ", unknown)}");
        }
    }

    [Theory, MemberData(nameof(Versions))]
    public void Sessions_go_only_to_kinds_that_take_them(string version)
    {
        foreach (var kind in KindsOf(version))
        {
            bool listed = UpdatePolicy.HelpOptions(Read(version, $"serve-{kind.Subcommand()}-help.txt")).Contains("--sessions");
            Assert.Equal(listed, ServerArgs.TakesSessions(kind));
        }
    }

    [Theory, MemberData(nameof(Versions))]
    public void The_draft_model_options_exist(string version)
    {
        var listed = UpdatePolicy.HelpOptions(Read(version, "serve-llm-help.txt"));
        foreach (var o in ServerArgs.DraftOptions) Assert.Contains(o, listed);
        foreach (var o in new[] { "--speculative", "--context", "--sessions", "--stall-timeout-ms", "--cache-disk", "--cache-disk-bytes" })
            Assert.Contains(o, listed);
        // The speculative modes the app passes are the ones Gufo names.
        var help = Read(version, "serve-llm-help.txt");
        foreach (var mode in new[] { "mtp", "dflash2", "dspark" }) Assert.Contains(mode, help);
    }

    [Theory, MemberData(nameof(Versions))]
    public void The_model_list_parses_and_every_model_is_known(string version)
    {
        var catalog = ModelCatalog.Parse(Read(version, "model-list.json"));
        Assert.NotNull(catalog);
        Assert.NotEmpty(catalog!.Models);
        Assert.DoesNotContain(catalog.Models, m => string.IsNullOrEmpty(m.Id) || string.IsNullOrEmpty(m.Extension) || string.IsNullOrEmpty(m.Status));
        foreach (var m in catalog.Models)
        {
            // A new extension needs a kind (Models page, which server runs it) and, if built in, a quality report folder.
            Assert.True(ModelKinds.Describe(m.Extension) != m.Extension, $"{m.Id}: extension {m.Extension} has no kind in ModelKinds");
            if (m.ExtensionStatus == "built-in" && ModelKinds.ServerKindOf(m.Extension) is not null)
                Assert.True(QualityReports.Url(m) is not null, $"{m.Id}: built-in extension {m.Extension} has no quality report folder");
            Assert.All(m.Components, c => Assert.False(string.IsNullOrEmpty(c.Role)));
        }
    }

    [Fact]
    public void A_model_with_newer_pinned_files_still_counts_as_installed()
    {
        // Gufo 0.41.0 pins a new revision of Qwen4 35B-A3B Q4 and adds a DFlash2 drafter: "update available".
        var catalog = ModelCatalog.Parse(Read("0.41.0", "model-list.json"))!;
        var q4 = catalog.Find("qwen4-35b-a3b-q4")!;
        Assert.Equal("update available", q4.Status);
        Assert.True(q4.IsInstalled);
        Assert.True(q4.HasUpdate);
        var tts = catalog.Find("qwen3-tts")!;
        Assert.True(tts.IsInstalled);
        Assert.False(tts.HasUpdate);
        Assert.False(catalog.Find("qwen4-35b-a3b-q8")!.IsInstalled);
    }

    [Theory, MemberData(nameof(Versions))]
    public void Model_parts_use_options_their_server_takes(string version)
    {
        var catalog = ModelCatalog.Parse(Read(version, "model-list.json"))!;
        foreach (var m in catalog.Models)
        {
            if (ModelKinds.ServerKindOf(m.Extension) is not { } kind) continue;
            var listed = UpdatePolicy.HelpOptions(Read(version, $"serve-{kind.Subcommand()}-help.txt"));
            foreach (var c in m.Components.Where(c => c.Option.StartsWith("--", StringComparison.Ordinal)))
                Assert.True(listed.Contains(c.Option), $"{m.Id}: part {c.Role} uses {c.Option}, which serve {kind.Subcommand()} doesn't list");
        }
    }

    [Theory, MemberData(nameof(Versions))]
    public void Every_model_type_in_the_catalog_has_a_name(string version)
    {
        // A type Gufo Manager doesn't know shows as "New type: <extension>": give it a name (ModelKinds) when a Gufo adds one.
        var catalog = ModelCatalog.Parse(Read(version, "model-list.json"))!;
        Assert.Empty(catalog.Models.Select(m => m.Extension).Where(e => e.Length > 0 && !ModelKinds.IsKnown(e)).Distinct());
    }

    [Theory, MemberData(nameof(Versions))]
    public void Deepseek_is_the_model_gufo_streams_from_the_ssd(string version)
    {
        var catalog = ModelCatalog.Parse(Read(version, "model-list.json"))!;
        var streamed = catalog.Models.Where(m => m.StreamsExperts).Select(m => m.Id).ToList();
        Assert.All(streamed, id => Assert.StartsWith("deepseek41", id));
        // 0.40.0 had no DeepSeek; from 0.41.0 its help offers --stream-experts for it.
        if (version != "0.40.0")
        {
            Assert.NotEmpty(streamed);
            Assert.Contains("--stream-experts", Read(version, "serve-llm-help.txt"));
        }
    }

    [Theory, MemberData(nameof(Versions))]
    public void The_model_list_holds_no_personal_paths(string version)
    {
        foreach (var f in Directory.GetFiles(Dir(version)))
            Assert.DoesNotMatch(@"(?i)C:\\{1,2}Users\\{1,2}(?!user\\)[^\\""]+", File.ReadAllText(f));
    }

    [Theory, MemberData(nameof(RunVersions))]
    public void Log_lines_parse(string version)
    {
        var lines = Read(version, "text-log.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(GufoLog.Parse).ToList();
        Assert.True(lines[0].IsStartMarker);
        Assert.Contains(lines, l => l.Level == LogLevel.Warn);
        Assert.All(lines.Skip(1), l => Assert.NotNull(l.Category));   // every Gufo line has its [category]

        var load = GufoLog.LastLoad(lines);
        Assert.NotNull(load);
        Assert.Equal((131072, 2, "mtp"), (load!.Context, load.Sessions, load.Speculative));
        Assert.True(load.GpuUsedMiB > 0 && load.GpuTotalMiB > load.GpuUsedMiB);

        var finished = GufoLog.Finished(lines);
        Assert.Equal(2, finished.Count);   // the 404 doesn't count
        Assert.All(finished, f => Assert.Equal("/v1/chat/completions", f.Path));
        Assert.All(finished, f => Assert.True(f.GeneratedTokens > 0 && f.PromptTokens > 0 && f.DurationMs > 0));

        var open = GufoLog.OpenRequests(lines);
        Assert.Single(open);
        Assert.Matches(@"^r\d+$", open[0].Id);
        Assert.Equal("/v1/chat/completions", open[0].Path);
    }

    [Theory, MemberData(nameof(RunVersions))]
    public void Status_checks_are_recognised(string version)
    {
        // Gufo Manager's own status checks: GET /v1/models, hidden from activity and the log's request view.
        var check = GufoLog.Parse("2026-12-06 19:02:07 [INFO] [http] request=r1804 event=completed method=GET path=/v1/models status=200 duration_ms=0.2 outcome=completed rss_mib=0 host_available_mib=0");
        Assert.True(check.IsHealthCheck);
        Assert.Contains("[http] request=", Read(version, "text-log.txt"));
    }
}
