using GufoManager.Core.Util;
using GufoManager.Core.Gufo;
using GufoManager.Core.Models;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using GufoManager.Core.Updates;

namespace GufoManager.Tests;

public class ServerArgsTests
{
    [Fact]
    public void Builds_text_server_with_mtp_like_the_working_command()
    {
        var p = SettingsStore.DefaultTextServer(); p.Model = "qwen4-35b-a3b-q4";
        p.Context = 131072; p.Sessions = 2; p.Mtp = true;   // the user's own changes are passed
        var args = ServerArgs.Build(p, @"C:\llm\gufo\qwen4\UD\shard-00001-of-00002.gguf");
        Assert.Equal(
            @"serve --port 8080 llm --model qwen4-35b-a3b-q4 --speculative mtp --mtp-model C:\llm\gufo\qwen4\UD\shard-00001-of-00002.gguf --sessions 2 --context 131072",
            ServerArgs.Join(args));
    }

    [Fact]
    public void Default_profile_passes_only_what_Gufo_needs()
    {
        // Gufo's recommended setup: no context, sessions or speed-up options, so Gufo's own defaults apply.
        var p = SettingsStore.DefaultTextServer(); p.Model = "qwen4-35b-a3b-q4";
        Assert.Equal("serve --port 8080 llm --model qwen4-35b-a3b-q4", ServerArgs.Join(ServerArgs.Build(p, null)));
        Assert.Empty(p.ChangesFromGufoDefaults());
    }

    [Fact]
    public void Changes_are_listed_and_reset_clears_them()
    {
        var p = new ServerProfile { Model = "m", Port = 9000, Context = 131072, Sessions = 2, Mtp = true, UseSeparateMtpFile = true,
                                    StallTimeout = true, DiskCache = true, ExtraArgs = "--think off", StartAutomatically = true };
        Assert.Equal(new[] { "128k context", "2 sessions", "speed-up on", "separate MTP file", "stop if it hangs 120 s", "prompt cache on disk", "extra options" },
            p.ChangesFromGufoDefaults());
        p.ResetGufoOptions();
        Assert.Empty(p.ChangesFromGufoDefaults());
        Assert.Equal(("m", 9000, true), (p.Model, p.Port, p.StartAutomatically));   // what it serves, and app behaviour, stay
        Assert.Equal("serve --port 9000 llm --model m", ServerArgs.Join(ServerArgs.Build(p, null, @"C:\c")));
    }

    [Fact]
    public void Leaves_out_mtp_without_a_file_and_adds_extra_args()
    {
        var p = SettingsStore.DefaultTextServer(); p.Model = "qwen4-35b-a3b-q4";
        p.ExtraArgs = "--think off --trace \"C:\\my logs\\t.jsonl\"";
        var args = ServerArgs.Build(p, null);
        Assert.DoesNotContain("--speculative", args);
        Assert.Equal(new[] { "--think", "off", "--trace", @"C:\my logs\t.jsonl" }, args.TakeLast(4));
    }

    [Fact]
    public void Non_text_servers_get_no_context_or_mtp()
    {
        var p = new ServerProfile { Kind = ServerKind.Tts, Model = "qwen3-tts", Port = 8082, Sessions = 0, Mtp = true };
        Assert.Equal("serve --port 8082 tts --model qwen3-tts", ServerArgs.Join(ServerArgs.Build(p, "x.gguf")));
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData(@"C:\a b\c", "\"C:\\a b\\c\"")]
    [InlineData(@"C:\a b\", "\"C:\\a b\\\\\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData("", "\"\"")]
    public void Quotes_like_windows_parses(string input, string expected) => Assert.Equal(expected, ServerArgs.Quote(input));

    [Fact]
    public void Reads_a_running_servers_command_line()
    {
        var cl = "\"C:\\Gufo\\gufo.exe\"  serve --port 8080 llm --model qwen4-35b-a3b-q4 --speculative mtp --mtp-model C:\\x.gguf --sessions 2 --context 131072  ";
        var info = ServerArgs.ParseServe(cl);
        Assert.NotNull(info);
        Assert.Equal(8080, info!.Port);
        Assert.Equal(ServerKind.Llm, info.Kind);
        Assert.Equal("qwen4-35b-a3b-q4", info.Model);
        Assert.Null(ServerArgs.ParseServe("\"C:\\Gufo\\gufo.exe\" model install qwen27-q8"));
    }

    [Theory]
    [InlineData("\"C:\\Gufo\\gufo.exe\" serve llm --help")]
    [InlineData("\"C:\\Gufo\\gufo.exe\" serve embedding --help")]
    [InlineData("gufo.exe serve -h")]
    [InlineData("gufo.exe serve --port 8080 llm --version")]
    public void A_help_command_is_not_a_server(string commandLine) =>
        // Gufo Manager runs these at start; read as a server on 8080, they made the Text model "crash" on every launch.
        Assert.Null(ServerArgs.ParseServe(commandLine));

    [Fact]
    public void Mtp_follows_the_catalog_components_not_the_model_name()
    {
        // Shapes as `gufo model list --json` reports them (0.40.0).
        var cat = ModelCatalog.Parse("""
            {"models":[
              {"id":"qwen4-35b-a3b-q4","components":[{"role":"weights","option":"--model"},{"role":"mtp","option":"--mtp-model","install":"optional"},{"role":"mmproj","option":"--mmproj"}]},
              {"id":"qwen27-q8","components":[{"role":"weights","option":"--model"},{"role":"dflash","option":"--dflash-model"}]},
              {"id":"some-new-model","components":[{"role":"weights","option":"--model"},{"role":"mtp","option":"--mtp-model"}]}
            ]}
            """);
        Assert.True(ServerArgs.SupportsMtp("qwen4-35b-a3b-q4", cat, null));
        Assert.False(ServerArgs.SupportsMtp("qwen27-q8", cat, null));
        Assert.True(ServerArgs.SupportsMtp("some-new-model", cat, null));       // no name rule needed
        Assert.False(ServerArgs.SupportsMtp("qwen4-35b-a3b-q4", null, null));   // unknown until the catalog is read
        Assert.True(ServerArgs.SupportsMtp(@"C:\llm\gguf\Any-00001-of-00002.gguf", null, null)); // hand-picked file: user's call
        Assert.True(ServerArgs.SupportsDraft("qwen27-q8", cat, null));          // DFlash2 counts as a speed-up
        Assert.False(ServerArgs.SupportsDraft("unknown", cat, null));
    }

    [Theory]
    [InlineData("mtp", "mtp")]
    [InlineData("dflash", "dflash2")]
    [InlineData("DFlash2", "dflash2")]
    [InlineData("dspark", "dspark")]
    [InlineData("mmproj", null)]
    [InlineData("weights", null)]
    public void Speculative_mode_follows_the_part_role(string role, string? mode) => Assert.Equal(mode, ServerArgs.SpeculativeMode(role));

    [Fact]
    public void Builds_a_dflash2_server_like_gufo_help_describes()
    {
        var p = new ServerProfile { Model = "qwen27-q8", Port = 8090, Context = 65536, Sessions = 1, Mtp = true };
        var args = ServerArgs.Build(p, new ServerArgs.Draft("dflash2", "--dflash-model", @"C:\llm\gufo\qwen27-q8\Qwen3.8-27B-DFlash2-Q4_K_M.gguf"), null);
        Assert.Equal(@"serve --port 8090 llm --model qwen27-q8 --speculative dflash2 --dflash-model C:\llm\gufo\qwen27-q8\Qwen3.8-27B-DFlash2-Q4_K_M.gguf --sessions 1 --context 65536",
            ServerArgs.Join(args));
        p.Mtp = false;   // speed-up off: no draft options at all
        Assert.DoesNotContain("--speculative", ServerArgs.Build(p, new ServerArgs.Draft("dflash2", "--dflash-model", "x.gguf"), null));
    }

    [Fact]
    public void Adds_stall_timeout_and_disk_cache_when_ticked()
    {
        var p = new ServerProfile { Model = "m", Mtp = false, Sessions = 0, Context = 0 };
        Assert.Equal("serve --port 8080 llm --model m", ServerArgs.Join(ServerArgs.Build(p, null, @"C:\llm\cache")));
        p.StallTimeout = true; p.StallTimeoutSeconds = 30;   // below Gufo's minimum: raised to 60 s
        p.DiskCache = true; p.DiskCacheGb = 8;
        Assert.Equal(@"serve --port 8080 llm --model m --stall-timeout-ms 60000 --cache-disk C:\llm\cache --cache-disk-bytes 8589934592",
            ServerArgs.Join(ServerArgs.Build(p, null, @"C:\llm\cache")));
        p.StallTimeoutSeconds = 120;
        Assert.Contains("120000", ServerArgs.Build(p, null, @"C:\llm\cache"));
    }

    [Fact]
    public void Options_typed_under_extra_options_win()
    {
        var p = new ServerProfile { Model = "m", Mtp = true, Sessions = 0, Context = 0, StallTimeout = true, DiskCache = true,
                                    ExtraArgs = "--speculative off --stall-timeout-ms=0 --cache-disk D:\\c" };
        var args = ServerArgs.Build(p, ServerArgs.Draft.Mtp("x.gguf"), @"C:\llm\cache");
        Assert.Equal("serve --port 8080 llm --model m --speculative off --stall-timeout-ms=0 --cache-disk D:\\c", ServerArgs.Join(args));
    }

    [Fact]
    public void Reads_any_draft_file_from_a_running_command_line()
    {
        Assert.Equal(@"C:\d.gguf", ServerArgs.DraftFileIn(@"gufo.exe serve llm --model m --speculative dflash2 --dflash-model C:\d.gguf"));
        Assert.Equal(@"C:\x.gguf", ServerArgs.DraftFileIn(@"gufo.exe serve llm --model m --speculative mtp --mtp-model C:\x.gguf"));
        Assert.Null(ServerArgs.DraftFileIn("gufo.exe serve llm --model m"));
    }
}

public class DraftChoiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-draft-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private ServerManager Manager(string catalogJson)
    {
        var s = new AppSettings { ModelsDir = Path.Combine(_dir, "gufo") };
        return new ServerManager(() => s, new GufoCli(() => s)) { Catalog = ModelCatalog.Parse(catalogJson) };
    }

    [Fact]
    public void Qwen27_gets_its_installed_dflash2_part()
    {
        var models = Path.Combine(_dir, "gufo");
        Directory.CreateDirectory(Path.Combine(models, "qwen27-q8"));
        File.WriteAllText(Path.Combine(models, "qwen27-q8", "w.gguf"), "x");
        File.WriteAllText(Path.Combine(models, "installed.json"), """
            {"schema":1,"models":[{"id":"qwen27-q8","extension":"qwen3_8_27b","components":[
              {"role":"weights","option":"--model","entry":"w.gguf"},
              {"role":"dflash","option":"--dflash-model","entry":"Qwen3.8-27B-DFlash2-Q4_K_M.gguf"}]}]}
            """);
        var m = Manager("""{"models":[{"id":"qwen27-q8","components":[{"role":"weights","option":"--model"},{"role":"dflash","option":"--dflash-model","install":"default","bytes":100}]}]}""");
        var p = new ServerProfile { Model = "qwen27-q8", Mtp = true };

        // Listed but not on disk yet: no draft, and the part is offered.
        Assert.Null(m.DraftFor(p));
        var src = m.DescribeMtp(p);
        Assert.Equal(MtpSourceKind.None, src.Kind);
        Assert.Equal("dflash", src.Offered?.Role);

        File.WriteAllText(Path.Combine(models, "qwen27-q8", "Qwen3.8-27B-DFlash2-Q4_K_M.gguf"), "x");
        var d = m.DraftFor(p)!;
        Assert.Equal(("dflash2", "--dflash-model"), (d.Mode, d.Option));
        Assert.EndsWith("Qwen3.8-27B-DFlash2-Q4_K_M.gguf", d.File);
        Assert.Equal(MtpSourceKind.DFlash2, m.DescribeMtp(p).Kind);
        Assert.Contains("--speculative", m.ArgumentsFor(p));

        p.Mtp = false;
        Assert.Null(m.DraftFor(p));
    }

    [Fact]
    public void Gufo_default_turns_on_a_default_draft_part_but_not_an_optional_one()
    {
        var models = Path.Combine(_dir, "gufo");
        Directory.CreateDirectory(Path.Combine(models, "qwen27-q8"));
        Directory.CreateDirectory(Path.Combine(models, "qwen4", "UD"));
        Directory.CreateDirectory(Path.Combine(models, "qwen4", "MTP"));
        foreach (var f in new[] { @"qwen27-q8\w.gguf", @"qwen27-q8\d.gguf", @"qwen4\UD\w-00001-of-00002.gguf", @"qwen4\MTP\mtp.gguf" })
            File.WriteAllText(Path.Combine(models, f), "x");
        File.WriteAllText(Path.Combine(models, "installed.json"), """
            {"schema":1,"models":[
              {"id":"qwen27-q8","extension":"x","components":[{"role":"weights","option":"--model","entry":"w.gguf"},{"role":"dflash","option":"--dflash-model","entry":"d.gguf"}]},
              {"id":"qwen4","extension":"y","components":[{"role":"weights","option":"--model","entry":"UD/w-00001-of-00002.gguf"},{"role":"mtp","option":"--mtp-model","entry":"MTP/mtp.gguf"}]}]}
            """);
        var m = Manager("""
            {"models":[
              {"id":"qwen27-q8","components":[{"role":"weights","install":"required"},{"role":"dflash","option":"--dflash-model","install":"default"}]},
              {"id":"qwen4","components":[{"role":"weights","install":"required"},{"role":"mtp","option":"--mtp-model","install":"optional"}]}]}
            """);

        // Qwen3.8 27B: DFlash2 is a default download, so Gufo's recommended setup uses it.
        var q27 = new ServerProfile { Model = "qwen27-q8" };
        Assert.True(m.RecommendsDraft("qwen27-q8"));
        Assert.Equal("dflash2", m.DraftFor(q27)?.Mode);

        // Qwen4: MTP is only an optional download, so the default is no speed-up (as Gufo does with no option).
        var q4 = new ServerProfile { Model = "qwen4" };
        Assert.False(m.RecommendsDraft("qwen4"));
        Assert.Null(m.DraftFor(q4));
        Assert.DoesNotContain("--speculative", m.ArgumentsFor(q4));

        // Turned on by the user: the main weights' MTP part, unless the separate file is chosen.
        q4.Mtp = true;
        Assert.EndsWith("w-00001-of-00002.gguf", m.DraftFor(q4)!.File);
        Assert.Equal(MtpSourceKind.MainWeights, m.DescribeMtp(q4).Kind);
        q4.UseSeparateMtpFile = true;
        Assert.EndsWith("mtp.gguf", m.DraftFor(q4)!.File);
        Assert.Equal(MtpSourceKind.SeparateFile, m.DescribeMtp(q4).Kind);

        // Turned off by the user even where Gufo would use it.
        q27.Mtp = false;
        Assert.Null(m.DraftFor(q27));
    }

    [Fact]
    public void Disk_cache_folder_defaults_beside_the_models_folder()
    {
        var m = Manager("""{"models":[]}""");
        Assert.Equal(Path.Combine(_dir, "cache"), m.DiskCacheDirFor(new ServerProfile()));
        Assert.Equal(@"D:\c", m.DiskCacheDirFor(new ServerProfile { DiskCacheDir = @" D:\c " }));
    }
}

public class ConsoleBufferTests
{
    [Fact]
    public void Keeps_only_the_latest_state_of_a_progress_line()
    {
        var b = new ConsoleBuffer();
        b.Append("Installing x\r\n1 GB / 9 GB\r2 GB / 9 GB\r3 GB");
        b.Append(" / 9 GB\r\ndone\n");
        Assert.Equal("Installing x\r\n3 GB / 9 GB\r\ndone\r\n", b.Text);
    }

    [Fact]
    public void Drops_old_lines_past_the_limit()
    {
        var b = new ConsoleBuffer(maxLines: 3);
        for (int i = 0; i < 10; i++) b.AppendLine($"line {i}");
        Assert.Equal("line 7\r\nline 8\r\nline 9\r\n", b.Text);
    }
}

public class GufoCliTests
{
    [Fact]
    public void Parses_version_output()
    {
        var v = GufoCli.ParseVersion("gufo version 0.40.0 (37f2000f4a46aea9a63e481c1fa26c7b014d4f21)\nExtension API: 0.3.67");
        Assert.Equal("0.40.0", v!.Version);
        Assert.Equal("37f2000f4a46aea9a63e481c1fa26c7b014d4f21", v.Commit);
        Assert.Equal(new Version(0, 40, 0), v.Parsed);
    }

    [Theory]
    [InlineData("v0.40.0", "0.40.0")]
    [InlineData("0.41.0-rc.1", "0.41.0")]
    [InlineData("v1.2", "1.2")]
    public void Parses_version_numbers(string s, string expected) => Assert.Equal(Version.Parse(expected), GufoCli.ParseVersionNumber(s));

    [Fact]
    public void Finds_json_among_warnings() =>
        Assert.Equal("{\"a\":{\"b\":1}}", GufoCli.ExtractJson("warning: x\n{\"a\":{\"b\":1}}\n"));

    [Fact]
    public void Parses_the_model_catalog()
    {
        const string json = """
        {"store":"C:\\llm\\gufo","problems":[],"models":[
          {"id":"qwen4-35b-a3b-q4","extension":"qwen4_35b_a3b","description":"Qwen4","status":"installed","downloadable":true,"extensionStatus":"built-in","defaultBytes":37142186528,"components":[{"role":"weights","option":"--model","install":"required","source":"x","bytes":1,"installed":true}]},
          {"id":"lfm3-1.7b","extension":"lfm3","description":"LFM","status":"extension not installed","downloadable":true,"extensionStatus":"not installed","defaultBytes":1846238496,"components":[]}
        ]}
        """;
        var c = ModelCatalog.Parse(json)!;
        Assert.True(c.Find("qwen4-35b-a3b-q4")!.IsInstalled);
        Assert.Equal(ServerKind.Llm, c.Find("qwen4-35b-a3b-q4")!.ServerKind);
        var lfm = c.Find("lfm3-1.7b")!;
        Assert.True(lfm.NeedsExtension);
        Assert.False(lfm.CanDownload);
    }
}

public class DownloadMonitorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-dl-" + Guid.NewGuid().ToString("N"));
    public DownloadMonitorTests() => Directory.CreateDirectory(Path.Combine(_dir, "downloads"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private void Part(string name, long size, int chunksDone, long chunk = 64L << 20)
    {
        var dl = Path.Combine(_dir, "downloads");
        using (var f = File.Create(Path.Combine(dl, name + ".part"))) f.SetLength(size);
        if (chunksDone >= 0)
            File.WriteAllText(Path.Combine(dl, name + ".progress"),
                $"{{\"size\":{size},\"chunk\":{chunk},\"done\":[{string.Join(',', Enumerable.Range(0, chunksDone))}]}}");
    }

    [Fact]
    public void Counts_finished_chunks_and_unstarted_files()
    {
        Part("a", 1000L << 20, 5);          // 320 MB of 1000 MB done
        Part("b", 500L << 20, -1);          // not started
        var (left, parts) = DownloadMonitor.ReadFolder(Path.Combine(_dir, "downloads"));
        Assert.Equal((1500L << 20), parts);
        Assert.Equal((1500L << 20) - (320L << 20), left);
    }

    [Fact]
    public void Reports_against_the_catalog_size_once_files_have_left_the_folder()
    {
        Part("a", 1000L << 20, 10);  // 640 MB done, 360 MB left; 4000 MB already finished and moved away
        var m = new DownloadMonitor();
        var procs = new[] { new GufoProcess(42, 1, "\"C:\\Gufo\\gufo.exe\" model install qwen27-q8", null) };
        var s = m.Poll(_dir, procs, new Dictionary<string, long> { ["qwen27-q8"] = 5000L << 20 })!;
        Assert.Equal("qwen27-q8", s.What);
        Assert.Equal(5000L << 20, s.TotalBytes);
        Assert.Equal((5000L << 20) - (360L << 20), s.DoneBytes);
    }

    [Fact]
    public void Measures_speed_over_the_window()
    {
        var m = new DownloadMonitor();
        var procs = new[] { new GufoProcess(42, 1, "gufo.exe model install x", null) };
        var t0 = new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc);
        Part("a", 6400L << 20, 10);
        m.Poll(_dir, procs, new Dictionary<string, long>(), t0);
        Part("a", 6400L << 20, 20); // +640 MB in 10 s
        var s = m.Poll(_dir, procs, new Dictionary<string, long>(), t0.AddSeconds(10))!;
        Assert.Equal(64.0 * (1 << 20), s.BytesPerSecond, 1);
        Assert.NotNull(s.Remaining);
    }

    [Theory]
    [InlineData("\"C:\\Gufo\\gufo.exe\"  model install qwen27-q8 ", "qwen27-q8")]
    [InlineData("gufo.exe model update", "models")]
    [InlineData("gufo.exe model update --connections 8", "models")]
    [InlineData("gufo.exe serve --port 8080 llm", null)]
    public void Reads_install_targets(string cl, string? expected) => Assert.Equal(expected, DownloadMonitor.ParseInstallTarget(cl));
}

public class GitHubReleasesTests
{
    private const string Json = """
    [
     {"tag_name":"v0.41.0-rc.1","name":"rc","prerelease":true,"draft":false,"published_at":"2026-12-06T00:00:00Z","body":"","html_url":"u",
      "assets":[{"name":"gufo-v0.41.0-rc.1-windows-x86_64.zip","browser_download_url":"https://x/rc.zip","size":5,"digest":"sha256:AA"}]},
     {"tag_name":"v0.40.0","name":"v0.40.0","prerelease":false,"draft":false,"published_at":"2026-12-04T13:18:05Z",
      "body":"## [0.40.0](https://x) (2026-12-04)\n\n### ⚠ BREAKING CHANGES\n\n* **cli:** parse every gufo command line in Rust with clap ([#1590](https://x))\n\n### Features\n\n* **loom:** run Loom",
      "html_url":"https://github.com/gufo-org/gufo/releases/tag/v0.40.0",
      "assets":[
        {"name":"gufo-v0.40.0-windows-x86_64.zip","browser_download_url":"https://x/a.zip","size":359842382,"digest":"sha256:0bd8fb79a800366dbce4d7bce344d02d9eacaa06fe29e2a97b9c742e4aab523e"},
        {"name":"gufo-v0.40.0-windows-x86_64.zip.sha256","browser_download_url":"https://x/a.zip.sha256","size":99,"digest":"sha256:f1"},
        {"name":"gufo_0.40.0-1_amd64.deb","browser_download_url":"https://x/a.deb","size":1,"digest":null}]},
     {"tag_name":"v0.39.0","name":"v0.39.0","prerelease":false,"draft":false,"published_at":"2026-12-02T16:38:29Z","body":"","html_url":"u",
      "assets":[{"name":"gufo-v0.39.0-windows-x86_64.zip","browser_download_url":"https://x/b.zip","size":1,"digest":"sha256:bb"}]}
    ]
    """;

    [Fact]
    public void Finds_the_windows_zip_and_its_checksums()
    {
        var r = GitHubReleases.Parse(Json);
        var v40 = r.Single(x => x.Tag == "v0.40.0");
        Assert.Equal("gufo-v0.40.0-windows-x86_64.zip", v40.Zip!.Name);
        Assert.Equal("0bd8fb79a800366dbce4d7bce344d02d9eacaa06fe29e2a97b9c742e4aab523e", v40.Zip.Sha256);
        Assert.Equal("gufo-v0.40.0-windows-x86_64.zip.sha256", v40.ZipChecksumFile!.Name);
    }

    [Fact]
    public void Latest_skips_prereleases_unless_asked()
    {
        var r = GitHubReleases.Parse(Json);
        Assert.Equal("v0.40.0", GitHubReleases.Latest(r, false)!.Tag);
        Assert.Equal("v0.41.0-rc.1", GitHubReleases.Latest(r, true)!.Tag);
    }

    [Fact]
    public void Extracts_breaking_changes_as_plain_text()
    {
        var v40 = GitHubReleases.Parse(Json).Single(x => x.Tag == "v0.40.0");
        Assert.Equal(new[] { "cli: parse every gufo command line in Rust with clap (#1590)" }, v40.BreakingChanges);
    }

    [Fact]
    public void Reads_checksum_files()
    {
        const string h = "0bd8fb79a800366dbce4d7bce344d02d9eacaa06fe29e2a97b9c742e4aab523e";
        Assert.Equal(h, ReleaseDownloader.ParseChecksumFile($"{h}  gufo-v0.40.0-windows-x86_64.zip\r\n", "gufo-v0.40.0-windows-x86_64.zip"));
        Assert.Equal(h, ReleaseDownloader.ParseChecksumFile($"{h.ToUpperInvariant()} *gufo.zip\n", "gufo.zip"));
        Assert.Equal(h, ReleaseDownloader.ParseChecksumFile(h, "anything.zip"));
        Assert.Null(ReleaseDownloader.ParseChecksumFile("not a hash", "x.zip"));
    }
}

public class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-set-" + Guid.NewGuid().ToString("N"));
    public SettingsStoreTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void Imports_the_powershell_launchers_settings_on_first_run()
    {
        var legacy = Path.Combine(_dir, "config.json");
        File.WriteAllText(legacy, """{"GufoExe":"D:\\Gufo\\gufo.exe","ModelsDir":"D:\\m","GgufDir":"D:\\g","Model":"qwen27-q8","Port":8090,"Context":65536,"Sessions":1,"Mtp":false,"ExtraArgs":"--think off","LogFile":"x"}""");
        var store = new SettingsStore(Path.Combine(_dir, "settings.json")) { LegacyLauncherConfig = legacy };
        var s = store.Load();
        Assert.Equal(@"D:\Gufo", s.GufoDir);
        Assert.Equal(@"D:\m", s.ModelsDir);
        var p = Assert.Single(s.Servers);
        Assert.Equal(("qwen27-q8", 8090, 65536, 1, false, "--think off"), (p.Model, p.Port, p.Context, p.Sessions, p.Mtp == true, p.ExtraArgs));
    }

    [Fact]
    public void Round_trips_settings()
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json")) { LegacyLauncherConfig = null };
        var s = store.Load();
        s.Servers.Add(new ServerProfile { Id = "voice", Kind = ServerKind.Tts, Model = "qwen3-tts", Port = 8082 });
        s.KeepBackups = 3;
        store.Save(s);
        var back = store.Load();
        Assert.Equal(3, back.KeepBackups);
        Assert.Equal(ServerKind.Tts, back.FindServer("voice")!.Kind);
    }
}

public class GufoProcessesTests
{
    [Fact]
    public void InFolder_keeps_only_processes_from_that_gufo_folder()
    {
        var procs = new[]
        {
            new GufoProcess(1, 0, "", @"C:\Gufo\gufo.exe"),
            new GufoProcess(2, 0, "", @"C:\Gufo2\gufo.exe"),
            new GufoProcess(3, 0, "", @"C:\Temp\sandbox\gufo.exe"),
            new GufoProcess(4, 0, "", null),
            new GufoProcess(5, 0, "", @"c:\gufo\sub\gufo.exe"),
        };
        Assert.Equal(new[] { 1, 4, 5 }, GufoProcesses.InFolder(procs, @"C:\Gufo\").Select(p => p.Pid));
        Assert.Equal(new[] { 3, 4 }, GufoProcesses.InFolder(procs, @"C:\Temp\sandbox").Select(p => p.Pid));
    }
}

public class CrashGuardTests
{
    [Fact]
    public void Allows_three_restarts_in_five_minutes_then_stops_until_they_age_out()
    {
        var g = new CrashGuard();
        var t0 = new DateTime(2026, 12, 5, 12, 0, 0);
        Assert.True(g.TryRestart(t0));
        Assert.True(g.TryRestart(t0.AddMinutes(1)));
        Assert.True(g.TryRestart(t0.AddMinutes(2)));
        Assert.False(g.TryRestart(t0.AddMinutes(3)));
        Assert.True(g.TryRestart(t0.AddMinutes(5.5)));   // the first one is now over 5 minutes old
        g.Reset();
        Assert.True(g.TryRestart(t0.AddMinutes(5.6)));
    }

    [Fact]
    public void A_stop_during_a_gufo_update_is_left_to_the_update_and_not_counted()
    {
        var g = new CrashGuard();
        var t = new DateTime(2026, 12, 21, 12, 0, 0);
        for (int i = 0; i < 10; i++) Assert.Equal(CrashGuard.Action.Nothing, g.OnStopped(paused: true, restartOnCrash: true, t));
        // Once it's done, a real crash still gets all its restarts.
        for (int i = 0; i < CrashGuard.MaxRestarts; i++) Assert.Equal(CrashGuard.Action.Restart, g.OnStopped(false, true, t));
        Assert.Equal(CrashGuard.Action.TooMany, g.OnStopped(false, true, t));
        Assert.Equal(CrashGuard.Action.Tell, g.OnStopped(false, restartOnCrash: false, t));
    }
}

public class LogRotationTests
{
    [Fact]
    public void Rolls_over_large_logs_and_keeps_three_old_ones()
    {
        var dir = Directory.CreateTempSubdirectory("gm-log-").FullName;
        try
        {
            var log = Path.Combine(dir, "text.log");
            File.WriteAllText(log, "small");
            Assert.False(GufoManager.Core.Util.LogRotation.RollIfLarge(log, maxBytes: 10));
            for (int i = 1; i <= 5; i++)
            {
                File.WriteAllText(log, $"run {i} " + new string('x', 20));
                Assert.True(GufoManager.Core.Util.LogRotation.RollIfLarge(log, maxBytes: 10, keep: 3));
            }
            Assert.False(File.Exists(log));
            Assert.StartsWith("run 5", File.ReadAllText(Path.Combine(dir, "text.1.log")));
            Assert.StartsWith("run 4", File.ReadAllText(Path.Combine(dir, "text.2.log")));
            Assert.StartsWith("run 3", File.ReadAllText(Path.Combine(dir, "text.3.log")));
            Assert.False(File.Exists(Path.Combine(dir, "text.4.log")));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class ServerProfileDefaultsTests
{
    [Fact]
    public void Crash_restart_is_off_unless_chosen() => Assert.False(new ServerProfile().RestartOnCrash);
}

public class ServeKindTests
{
    [Theory]
    [InlineData("\"C:\\Gufo\\gufo.exe\"  serve --port 8080 llm --model qwen4-35b-a3b-q4", ServerKind.Llm)]
    [InlineData("gufo.exe serve --port 8082 tts --model qwen3-tts", ServerKind.Tts)]
    [InlineData("gufo.exe serve --host 127.0.0.1 --port=8090 image --model qwen-image-2.1-turbo", ServerKind.Image)]
    // The kind is the word after serve, not any matching word: these are text servers.
    [InlineData("gufo.exe serve --port 8080 llm --model \"C:\\my models\\ image \\x.gguf\"", ServerKind.Llm)]
    [InlineData("gufo.exe serve llm --model C:\\llm\\gguf\\tts\\model.gguf", ServerKind.Llm)]
    public void Reads_the_kind_after_serve(string commandLine, ServerKind expected) =>
        Assert.Equal(expected, ServerArgs.ParseServe(commandLine)!.Kind);
}
public class GufoLogTests
{
    [Fact]
    public void Reads_what_the_current_run_loaded_with()
    {
        // As Gufo 0.40.0 logged it with no options: its own defaults for Qwen4 35B-A3B.
        var lines = new[]
        {
            "==== 2026-12-05 12:30:00  gufo serve --port 8080 llm --model qwen27-q8",
            "2026-12-05 12:30:10 [INFO] [loader] event=load_completed kind=text model=Qwen3.8-27B sessions=2 context_tokens=131072 speculative=dflash2 gpu_device_used_mib=63109",
            "==== 2026-12-05 12:46:35  gufo serve --port 8080 llm --model qwen4-35b-a3b-q4",
            "2026-12-05 12:46:50 [INFO] [loader] event=load_completed kind=text elapsed_ms=15150 model=Qwen4-35B-A3B sessions=1 context_tokens=1048576 speculative=off draft_limit=7 disk_cache=off gpu_device_used_mib=54163 gpu_device_total_mib=118513",
            "2026-12-05 12:46:51 [INFO] [server] event=listening address=http://127.0.0.1:8080",
        }.Select(GufoLog.Parse).ToList();
        Assert.Equal(new LoadSummary(1048576, 1, "off", 54163, 118513), GufoLog.LastLoad(lines));
        // A run that's still loading has no summary yet (the earlier run's doesn't count).
        Assert.Null(GufoLog.LastLoad(lines.Take(3).ToList()));
    }

    [Fact]
    public void Reads_levels_categories_and_health_checks()
    {
        var load = GufoLog.Parse("2026-12-05 03:15:36 [INFO] [loader] event=load_completed kind=text model=Qwen4-35B-A3B");
        Assert.Equal((LogLevel.Info, "loader", false, false), (load.Level, load.Category, load.IsRequest, load.IsHealthCheck));

        var check = GufoLog.Parse("2026-12-05 03:21:32 [INFO] [http] request=r169 event=received method=GET path=/v1/models body_bytes=0");
        Assert.True(check.IsRequest); Assert.True(check.IsHealthCheck);

        var chat = GufoLog.Parse("2026-12-05 03:22:00 [INFO] [http] request=r170 event=received method=POST path=/v1/chat/completions body_bytes=900");
        Assert.True(chat.IsRequest); Assert.False(chat.IsHealthCheck);

        // A check that timed out while the model loaded is still a status check.
        Assert.True(GufoLog.Parse("2026-12-05 03:19:14 [WARN] [http] request=r102 event=completed method=GET path=/v1/models status=200 duration_ms=6491.6 outcome=disconnected").IsHealthCheck);
        Assert.False(GufoLog.Parse("2026-12-05 03:19:14 [WARN] [http] request=r9 event=completed method=GET path=/v1/models status=503").IsHealthCheck);

        Assert.Equal(LogLevel.Warn, GufoLog.Parse("2026-12-05 03:22:01 [WARN] [http] request=r171 event=client_closed").Level);
        Assert.Equal(LogLevel.Error, GufoLog.Parse("thread 'main' panicked at src/x.rs:1:1").Level);
        Assert.True(GufoLog.Parse("==== 2026-12-05 03:15:20  gufo serve --port 8080 llm").IsStartMarker);
    }

    [Fact]
    public void Filters_hide_health_checks_but_keep_start_markers()
    {
        var lines = new[]
        {
            "==== 2026-12-05 03:15:20  gufo serve --port 8080 llm",
            "2026-12-05 03:15:36 [INFO] [loader] event=load_completed",
            "2026-12-05 03:21:32 [INFO] [http] request=r1 event=received method=GET path=/v1/models",
            "2026-12-05 03:22:00 [INFO] [http] request=r2 event=received method=POST path=/v1/chat/completions",
            "2026-12-05 03:22:01 [WARN] [http] request=r2 event=client_closed",
        }.Select(GufoLog.Parse).ToList();
        int Count(LogFilter f, bool hide) => lines.Count(l => GufoLog.Shows(l, f, hide));
        Assert.Equal(4, Count(LogFilter.All, true));
        Assert.Equal(5, Count(LogFilter.All, false));
        Assert.Equal(3, Count(LogFilter.Requests, true));   // marker, POST, WARN
        Assert.Equal(2, Count(LogFilter.Errors, true));     // marker, WARN
    }
}

public class ReleaseNoteLinesTests
{
    [Fact]
    public void Marks_the_breaking_changes_section()
    {
        var lines = GitHubReleases.NoteLines("## [0.40.0](https://x) (2026-12-04)\n\n### ⚠ BREAKING CHANGES\n\n* **cli:** parse with clap ([#1590](https://x))\n\n### Features\n\n* **loom:** run Loom");
        Assert.Equal(new[] { "0.40.0 (2026-12-04)", "", "⚠ BREAKING CHANGES", "\u2022 cli: parse with clap (#1590)", "", "Features", "\u2022 loom: run Loom" },
                     lines.Select(l => l.Text));
        Assert.Equal(new[] { false, false, true, true, false, false, false }, lines.Select(l => l.IsBreaking));
        Assert.Equal(new[] { true, false, true, false, false, true, false }, lines.Select(l => l.IsHeading));
    }
}
public class WindowFitTests
{
    // The ROG Flow Z13 at 200%: 1280 x 800 DIPs, taskbar 48 high.
    private static readonly WindowBounds Z13 = new(0, 0, 1280, 752);

    [Fact]
    public void First_start_fits_the_work_area_and_centres()
    {
        var b = WindowFit.Place(null, new[] { Z13 }, 1100, 820, 820, 600);
        Assert.True(b.Top >= 0 && b.Bottom <= 752 && b.Left >= 0 && b.Right <= 1280);
        Assert.Equal(728, b.Height);           // shrunk from 820 to fit with a margin
        Assert.Equal((1280 - 1100) / 2.0, b.Left);
    }

    [Fact]
    public void Saved_bounds_are_kept_on_screen()
    {
        var b = WindowFit.Place(new WindowBounds(900, -40, 1000, 900), new[] { Z13 }, 1100, 820, 820, 600);
        Assert.Equal(new WindowBounds(280, 0, 1000, 752), b);   // pulled left and down, cut to the screen's height
    }

    [Fact]
    public void Bounds_on_an_unplugged_screen_fall_back_to_the_primary()
    {
        var b = WindowFit.Place(new WindowBounds(3000, 100, 900, 700), new[] { Z13 }, 1100, 820, 820, 600);
        Assert.True(b.Left >= 0 && b.Right <= 1280);
    }

    [Fact]
    public void Keeps_a_window_on_a_second_screen()
    {
        var second = new WindowBounds(1280, 0, 1920, 1040);
        var b = WindowFit.Place(new WindowBounds(1500, 100, 1000, 700, true), new[] { Z13, second }, 1100, 820, 820, 600);
        Assert.Equal(new WindowBounds(1500, 100, 1000, 700, true), b);
    }

    // After undocking: the TV's 3840 x 2112 work area (physical pixels) becomes the Z13's 2560 x 1504.
    private static readonly WindowBounds Z13Physical = new(0, 0, 2560, 1504);

    [Fact]
    public void A_window_inside_the_screen_is_left_alone()
    {
        // Windows 11 counts about 7 px of invisible border on each side as part of the window.
        Assert.Null(WindowFit.Inside(new WindowBounds(-7, 0, 2574, 1511), Z13Physical));
        Assert.Null(WindowFit.Inside(new WindowBounds(100, 100, 1800, 1000), Z13Physical));
    }

    [Fact]
    public void A_window_too_big_after_undocking_is_shrunk_and_moved_in()
    {
        var b = WindowFit.Inside(new WindowBounds(0, 0, 3840, 2016), Z13Physical);
        Assert.Equal(new WindowBounds(0, 0, 2560, 1504), b);
    }

    [Fact]
    public void A_window_partly_off_the_screen_is_moved_back()
    {
        var b = WindowFit.Inside(new WindowBounds(2000, 900, 1800, 1000), Z13Physical);
        Assert.Equal(new WindowBounds(760, 504, 1800, 1000), b);
    }
}
public class DisplayTests
{
    [Theory]
    [InlineData(131072, "128k")]
    [InlineData(8192, "8k")]
    [InlineData(0, "model's own")]
    [InlineData(1048576, "1M")]
    [InlineData(100000, "97.7k")]
    public void Shortens_context(int tokens, string expected) => Assert.Equal(expected, Display.ContextShort(tokens));

    [Fact]
    public void Names_models_from_their_description()
    {
        Assert.Equal("Qwen4 35B-A3B", Display.ModelName("qwen4-35b-a3b-q4", "Qwen4 35B-A3B, UD-Q4_K_XL GGUF"));
        Assert.Equal("UD-Q4_K_XL GGUF", Display.ModelVariant("Qwen4 35B-A3B, UD-Q4_K_XL GGUF"));
        Assert.Equal("qwen-image-x", Display.ModelName("qwen-image-x", ""));
        Assert.Equal("Plain", Display.ModelName("p", "Plain"));
        Assert.Equal("", Display.ModelVariant("Plain"));
    }
}

public class SameArgumentsTests
{
    [Fact]
    public void Compares_a_running_command_line_with_new_arguments()
    {
        var args = new List<string> { "serve", "llm", "--model", @"C:\Models\a b.gguf", "--port", "8080" };
        Assert.True(ServerArgs.SameArguments(@"""C:\Gufo\gufo.exe"" serve llm --model ""C:\Models\a b.gguf"" --port 8080", args));
        Assert.False(ServerArgs.SameArguments(@"""C:\Gufo\gufo.exe"" serve llm --model ""C:\Models\a b.gguf"" --port 8081", args));
        Assert.False(ServerArgs.SameArguments(@"C:\Gufo\gufo.exe serve llm --port 8080", args));
        Assert.True(ServerArgs.SameArguments(null, args));
    }
}
public class AppHealthTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-health-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void RunMarker_ReportsOnlyARunThatDidNotEnd()
    {
        var m = new RunMarker(Path.Combine(_dir, "running.marker"));
        var first = new DateTime(2026, 12, 5, 9, 0, 0);
        Assert.Null(m.Begin(first));                       // first run ever
        m.End();
        Assert.Null(m.Begin(first.AddHours(1)));           // previous run closed normally
        Assert.Equal(first.AddHours(1), m.Begin(first.AddHours(2))); // previous run never ended
    }

    [Fact]
    public void WriteCheck_PassesForAWritableFolderAndLeavesNothingBehind()
    {
        var folder = Path.Combine(_dir, "logs");
        Assert.Null(WriteCheck.Probe(folder));
        Assert.Empty(Directory.GetFiles(folder));
        Assert.Null(WriteCheck.Describe(new[] { ("Logs", folder), ("Same logs", folder.ToUpperInvariant()), ("Unset", "") }));
    }

    [Fact]
    public void WriteCheck_NamesAFolderThatCannotBeCreated()
    {
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "a-file");
        File.WriteAllText(file, "x");
        var text = WriteCheck.Describe(new[] { ("Server log folder", Path.Combine(file, "logs")) });
        Assert.NotNull(text);
        Assert.Contains("Server log folder", text);
    }

    [Fact]
    public void OpenedSections_AreRememberedAcrossRuns()
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var s = store.Load();
        Assert.Empty(s.OpenSections); // every section starts as the page sets it
        s.OpenSections["server.advanced"] = true;
        s.OpenSections["connect.vscode"] = false;
        store.Save(s);

        var again = new SettingsStore(Path.Combine(_dir, "settings.json")).Load();
        Assert.True(again.OpenSections["server.advanced"]);
        Assert.False(again.OpenSections["connect.vscode"]);
    }

    [Fact]
    public void ResetAppOptions_KeepsServersAndWindow_AndBackupHasTheOldValues()
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var s = new AppSettings { GufoDir = @"D:\Elsewhere", CloseToTray = false, KeepBackups = 7, ReleaseRepo = "me/fork",
            Window = new WindowBounds(1, 2, 300, 400) };
        s.Servers.Add(new ServerProfile { Id = "text", Model = "custom-model", Port = 9000, Context = 131072, Sessions = 2, Mtp = true });

        var backup = store.Backup(s, new DateTime(2026, 12, 5, 10, 11, 12));
        SettingsStore.ResetAppOptions(s, FakePc.Make(null, @"C:\Gufo\gufo.exe"), "");

        Assert.Equal(@"C:\Gufo", s.GufoDir); // found there
        Assert.Equal(@"D:\Users\pat\AppData\Local\gufo\models", s.ModelsDir);
        Assert.True(s.CloseToTray);
        Assert.Equal(2, s.KeepBackups);
        Assert.Equal("gufo-org/gufo", s.ReleaseRepo);
        Assert.Equal("custom-model", Assert.Single(s.Servers).Model);
        Assert.Empty(s.Servers[0].ChangesFromGufoDefaults());
        Assert.Equal(300, s.Window!.Width);

        Assert.EndsWith("settings.backup-20261205-101112.json", backup);
        var old = new SettingsStore(backup).Load();
        Assert.Equal(@"D:\Elsewhere", old.GufoDir);
        Assert.Equal(7, old.KeepBackups);
    }
}
public class ModelPartsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-parts-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private const string Catalog = """
    {"models":[{"id":"qwen4-35b-a3b-q4","extension":"qwen4_35b_a3b","status":"installed","default_bytes":37142186528,
      "components":[
        {"role":"weights","option":"--model","install":"required","bytes":36239364384,"installed":false},
        {"role":"mtp","option":"--mtp-model","install":"optional","bytes":2006805984,"installed":false},
        {"role":"mmproj","option":"--mmproj","install":"default","bytes":902822144,"installed":false}]}]}
    """;

    [Fact]
    public void OptionalComponents_AreTheOnesMarkedOptional()
    {
        var m = ModelCatalog.Parse(Catalog)!.Find("qwen4-35b-a3b-q4")!;
        var opt = Assert.Single(m.OptionalComponents);
        Assert.Equal("mtp", opt.Role);
        Assert.Equal(2006805984, opt.Bytes);
        Assert.Equal("separate MTP file", ModelParts.Describe("mtp"));
        Assert.Equal("someday", ModelParts.Describe("someday"));
    }

    [Fact]
    public void InstallArgs_AddsOneComponentFlagPerRole()
    {
        Assert.Equal(new[] { "model", "install", "m" }, ModelParts.InstallArgs("m"));
        Assert.Equal(new[] { "model", "install", "m", "--component", "mtp" }, ModelParts.InstallArgs("m", new[] { "mtp", "MTP" }));
        Assert.Equal(new[] { "model", "install", "m", "--component", "mtp", "--component", "dflash" }, ModelParts.InstallArgs("m", new[] { "mtp", "dflash" }));
    }

    [Fact]
    public void IsInstalled_GoesByTheManifestAndTheFile()
    {
        var id = "qwen4-35b-a3b-q4";
        Directory.CreateDirectory(Path.Combine(_dir, id, "UD"));
        File.WriteAllText(Path.Combine(_dir, id, "UD", "w.gguf"), "x");
        File.WriteAllText(Path.Combine(_dir, "installed.json"), $$"""
        {"schema":1,"models":[{"id":"{{id}}","extension":"qwen4_35b_a3b","components":[
          {"role":"weights","option":"--model","entry":"UD/w.gguf"},
          {"role":"mtp","option":"--mtp-model","entry":"mtp.gguf"}]}]}
        """);
        var man = InstalledManifest.Load(_dir);
        Assert.True(ModelParts.IsInstalled(man, _dir, id, "weights"));
        Assert.False(ModelParts.IsInstalled(man, _dir, id, "mtp"));       // listed, but the file isn't there
        Assert.False(ModelParts.IsInstalled(man, _dir, id, "dflash"));    // not listed
        File.WriteAllText(Path.Combine(_dir, id, "mtp.gguf"), "x");
        Assert.True(ModelParts.IsInstalled(man, _dir, id, "mtp"));
    }

    [Fact]
    public void IsInstalled_CountsAFolderEntry()
    {
        // Multi-file models (safetensors, diffusers) record their entry as the model's folder.
        var id = "embeddinggemma-2";
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "installed.json"), $$"""
        {"schema":1,"models":[{"id":"{{id}}","extension":"embeddinggemma","components":[
          {"role":"weights","option":"--model","entry":"."}]}]}
        """);
        var man = InstalledManifest.Load(_dir);
        Assert.False(ModelParts.IsInstalled(man, _dir, id, "weights"));   // folder not there yet
        Directory.CreateDirectory(Path.Combine(_dir, id));
        Assert.True(ModelParts.IsInstalled(man, _dir, id, "weights"));
    }

    [Fact]
    public void DownloadSizeKey_IncludesComponents()
    {
        Assert.Equal("m", DownloadMonitor.SizeKey(@"C:\Gufo\gufo.exe model install m", "m"));
        Assert.Equal("m+mtp", DownloadMonitor.SizeKey(@"C:\Gufo\gufo.exe model install m --component mtp", "m"));
        Assert.Equal("m+dflash+mtp", DownloadMonitor.SizeKey(@"gufo.exe model install m --component mtp --component dflash", "m"));
        Assert.Equal("m", DownloadMonitor.ParseInstallTarget(@"C:\Gufo\gufo.exe model install m --component mtp"));
    }

    [Fact]
    public void MtpModelIn_ReadsTheRunningCommandLine()
    {
        Assert.Equal(@"C:\llm\gufo\m\w-00001-of-00002.gguf",
            ServerArgs.DraftFileIn(@"C:\Gufo\gufo.exe  serve --port 8080 llm --model m --speculative mtp --mtp-model C:\llm\gufo\m\w-00001-of-00002.gguf --sessions 2"));
        Assert.Null(ServerArgs.DraftFileIn(@"C:\Gufo\gufo.exe serve --port 8080 llm --model m"));
    }
}
public class ModelCheckTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-checks-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }
    private static readonly DateTime T = new(2026, 12, 5, 12, 0, 0);

    [Fact]
    public void ACheckIsQueuedAfterEverySuccessfulDownload()
    {
        Assert.Equal("m", VerifyOutput.ModelToCheckAfter(new[] { "model", "install", "m" }, 0));
        Assert.Equal("m", VerifyOutput.ModelToCheckAfter(new[] { "model", "install", "m", "--component", "mtp" }, 0));
        Assert.Equal("m", VerifyOutput.ModelToCheckAfter(new[] { "model", "update", "m" }, 0));
        Assert.Null(VerifyOutput.ModelToCheckAfter(new[] { "model", "install", "m" }, 1));     // failed download
        Assert.Null(VerifyOutput.ModelToCheckAfter(new[] { "model", "update" }, 0));           // update all
        Assert.Null(VerifyOutput.ModelToCheckAfter(new[] { "model", "verify", "m" }, 0));
        Assert.Null(VerifyOutput.ModelToCheckAfter(new[] { "diagnose" }, 0));
    }

    [Fact]
    public void Parse_ReadsOkAndFileProblems()
    {
        var output = "> gufo model verify a b\nqwen-x: ignored\na: ok\nb: generation_config.json: wrong size\nb: model.safetensors: missing\nRun gufo model install <ID> again to repair a model.\n\n[failed: exit code 1]\n";
        var r = VerifyOutput.Parse(output, new[] { "a", "b" }, 1, T);
        Assert.True(r["a"].Ok);
        Assert.False(r["b"].Ok);
        Assert.Equal(new[] { "generation_config.json: wrong size", "model.safetensors: missing" }, r["b"].Problems);
        Assert.Equal("generation_config.json: wrong size (and 1 more)", r["b"].Summary);
    }

    [Fact]
    public void Parse_ReportsAnErrorForModelsNotMentioned()
    {
        var r = VerifyOutput.Parse("Error: model gone is not installed\n", new[] { "gone" }, 1, T);
        Assert.False(r["gone"].Ok);
        Assert.Equal("model gone is not installed", r["gone"].Problems.Single());
        Assert.True(VerifyOutput.Parse("", new[] { "quiet" }, 0, T)["quiet"].Ok);
    }

    [Fact]
    public void History_RoundTripsAndKnowsWhenTheMonthlyCheckIsDue()
    {
        var path = Path.Combine(_dir, "checks.json");
        var h = new ModelCheckHistory(path);
        Assert.True(h.FullCheckDue(T, TimeSpan.FromDays(30)));
        h.Record(new Dictionary<string, ModelCheck> { ["m"] = new(T, false, new() { "w.gguf: wrong size" }) });
        h.LastFullCheck = T; h.Save();
        var again = new ModelCheckHistory(path);
        Assert.True(again.FailedLastCheck("m"));
        Assert.False(again.FailedLastCheck("other"));
        Assert.False(again.FullCheckDue(T.AddDays(29), TimeSpan.FromDays(30)));
        Assert.True(again.FullCheckDue(T.AddDays(30), TimeSpan.FromDays(30)));
    }

    [Fact]
    public void Outdated_ComparesPinnedRevisionsWithInstalledOnes()
    {
        var cat = new CatalogModel { Id = "m", Components = {
            new CatalogComponent { Role = "weights", Source = "org/repo@new" },
            new CatalogComponent { Role = "mmproj", Source = "org/repo@abc" } } };
        var inst = new InstalledModel { Id = "m", Components = {
            new InstalledComponent { Role = "weights", Repo = "org/repo", Revision = "old" },
            new InstalledComponent { Role = "mmproj", Repo = "org/repo", Revision = "abc" } } };
        Assert.Equal(new[] { "weights" }, ModelParts.Outdated(cat, inst));
        Assert.Empty(ModelParts.Outdated(cat, null));
    }

    [Fact]
    public void When_IsShortForTodayAndYesterday()
    {
        Assert.Equal("today 12:00", Format.When(T, T.AddHours(3)));
        Assert.Equal("yesterday 12:00", Format.When(T, T.AddDays(1)));
        Assert.Equal("5 Dec 2026", Format.When(T, T.AddDays(5)));
    }
}

public class SpeedTestTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-speed-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void ReadReply_TakesTokensSpeedAndDraftAcceptance()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""{"usage":{"completion_tokens":400},"timings":{"predicted_per_second":96.6,"draft_n":384,"draft_n_accepted":252}}""");
        var n = SpeedTest.ReadReply(doc.RootElement);
        Assert.Equal(400, n.Tokens);
        Assert.Equal(96.6, n.GenPerSecond);
        Assert.Equal(384, n.DraftTokens);
        Assert.Equal(252, n.DraftAccepted);
        using var plain = System.Text.Json.JsonDocument.Parse("""{"usage":{"completion_tokens":5}}""");
        Assert.Null(SpeedTest.ReadReply(plain.RootElement).DraftTokens);
    }

    [Fact]
    public void ReadReply_IgnoresPromptSpeedWhenThePromptCameFromTheCache()
    {
        // As Gufo 0.41.0 answers the speed check's repeated prompt: nothing prefilled, prompt speed 0, first token in 5 ms.
        using var cached = System.Text.Json.JsonDocument.Parse("""{"usage":{"completion_tokens":400,"gufo":{"ttft_ms":5.0}},"timings":{"prompt_n":0,"prompt_per_second":0,"predicted_per_second":97.7}}""");
        var c = SpeedTest.ReadReply(cached.RootElement);
        Assert.Null(c.PromptPerSecond);
        Assert.Null(c.TtftMs);
        Assert.Equal(97.7, c.GenPerSecond);
        using var fresh = System.Text.Json.JsonDocument.Parse("""{"usage":{"completion_tokens":400,"gufo":{"ttft_ms":122.4}},"timings":{"prompt_n":36,"prompt_per_second":290.5,"predicted_per_second":97.7}}""");
        var f = SpeedTest.ReadReply(fresh.RootElement);
        Assert.Equal(290.5, f.PromptPerSecond);
        Assert.Equal(122.4, f.TtftMs);
    }

    [Fact]
    public void Median_AndHistoryRoundTrip()
    {
        Assert.Equal(96.5, SpeedTest.Median(new[] { 98.0, 95.0, 96.5 }));
        Assert.Equal(96.0, SpeedTest.Median(new[] { 95.0, 97.0 }));
        var t = new SpeedTest(Path.Combine(_dir, "speed.jsonl"));
        var r = new SpeedResult(new DateTime(2026, 12, 5, 12, 0, 0), "Qwen4-35B-A3B", "separate MTP file", "0.40.0", 131072, 2, 96.3, 400, 384, 252);
        t.Save(r); t.Save(r with { MtpSource = "MTP part of the main weights", TokensPerSecond = 97.2 });
        var h = t.History();
        Assert.Equal(2, h.Count);
        Assert.Equal(97.2, h[1].TokensPerSecond);
        Assert.Equal("96.3 tokens/s, 66% of draft tokens accepted (separate MTP file)", h[0].Describe());
    }
}
public class DefaultNoteTests
{
    [Fact]
    public void A_choice_away_from_Gufos_default_reads_as_the_users_own()
    {
        Assert.Equal("Gufo's default for this model: off", Display.DefaultNote(null, false));
        Assert.Equal("Same as Gufo's default for this model (on)", Display.DefaultNote(true, true));
        Assert.Equal("You turned this on (Gufo's default: off)", Display.DefaultNote(true, false));
        Assert.Equal("You turned this off (Gufo's default: on)", Display.DefaultNote(false, true));
    }
}

public class ColumnLayoutTests
{
    // Page widths in WPF units (pixels at 100%), after the navigation and margins.
    [Theory]
    [InlineData(1450, 4)] // the 4K TV at 225%: 4 columns (the most the server settings take)
    [InlineData(1050, 3)] // the Z13 at 200% (1280 wide)
    [InlineData(830, 3)]  // 1920x1080 at 200% (960 wide, narrow navigation)
    [InlineData(700, 2)]
    [InlineData(500, 1)]  // a small window: one column, nothing cut off
    [InlineData(100, 1)]  // narrower than one column still gives one
    public void Settings_tiles_fill_the_width(double width, int expected) =>
        Assert.Equal(expected, ColumnLayout.Columns(width, 250, 24, 4, 6));

    [Fact]
    public void Never_more_columns_than_items_or_the_maximum()
    {
        Assert.Equal(2, ColumnLayout.Columns(3000, 250, 24, 4, 2));
        Assert.Equal(3, ColumnLayout.Columns(3000, 360, 12, 3, 3));
        Assert.Equal(1, ColumnLayout.Columns(3000, 250, 24, 4, 0));
        Assert.Equal(4, ColumnLayout.Columns(double.PositiveInfinity, 250, 24, 4, 6));
    }
}
