using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;

namespace GufoManager.Tests;

/// <summary>0.36.0: servers run by other engines (llama.cpp, Lemonade, a custom command).</summary>
[Collection("Engines")]   // Engines.Source is one static list
public class OtherEnginesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-engines-" + Guid.NewGuid().ToString("N"));
    private readonly string _exe;
    private readonly EngineDef _llama;

    public OtherEnginesTests()
    {
        Directory.CreateDirectory(_dir);
        _exe = Path.Combine(_dir, "llama-server.exe");
        File.WriteAllText(_exe, "");
        var preset = Engines.Preset("llama.cpp")!;
        _llama = new EngineDef { Id = "llama-cpp", Name = "llama.cpp", Exe = _exe, Args = preset.Args, ApiPath = preset.ApiPath, Preset = preset.Id };
        Engines.Source = () => new[] { _llama };
    }

    public void Dispose()
    {
        Engines.Source = () => Array.Empty<EngineDef>();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static ServerProfile Server(string engine, string model = @"C:\llm\gguf\m.gguf", int port = 8080, int context = 0) =>
        new() { Id = "x", Name = "Mine", Engine = engine, Model = model, Port = port, Context = context };

    [Fact]
    public void Placeholders_are_filled()
    {
        var args = Engines.Arguments(_llama, Server("llama-cpp", context: 32768));
        Assert.Equal(new[] { "-m", @"C:\llm\gguf\m.gguf", "--host", "127.0.0.1", "--port", "8080", "-c", "32768", "-ngl", "999" }, args);
    }

    [Fact]
    public void Empty_context_drops_the_option()
    {
        var args = Engines.Arguments(_llama, Server("llama-cpp"));
        Assert.DoesNotContain("-c", args);
        Assert.Contains("-ngl", args);
    }

    [Fact]
    public void Extra_options_follow_the_template()
    {
        var p = Server("llama-cpp"); p.ExtraArgs = "--flash-attn on";
        var args = Engines.Arguments(_llama, p);
        Assert.Equal(new[] { "--flash-attn", "on" }, args.TakeLast(2));
    }

    [Fact]
    public void Model_paths_with_spaces_stay_one_argument()
    {
        var args = Engines.Arguments(_llama, Server("llama-cpp", model: @"C:\My Models\a b.gguf"));
        Assert.Contains(@"C:\My Models\a b.gguf", args);
    }

    [Fact]
    public void Problems_are_explained()
    {
        Assert.Null(Engines.Problem(_llama));
        Assert.NotNull(Engines.Problem(new EngineDef { Id = "a", Name = "a", Exe = "", Args = "--port {port}" }));
        Assert.NotNull(Engines.Problem(new EngineDef { Id = "a", Name = "a", Exe = "llama-server.exe", Args = "--port {port}" }));          // not a full path
        Assert.NotNull(Engines.Problem(new EngineDef { Id = "a", Name = "a", Exe = Path.Combine(_dir, "missing.exe"), Args = "--port {port}" }));
        Assert.NotNull(Engines.Problem(new EngineDef { Id = "a", Name = "a", Exe = _exe, Args = "-m {model}" }));                           // no {port}
    }

    [Theory]
    [InlineData("llama-server.exe -m a.gguf --port 8080", 8080, true)]
    [InlineData("llama-server.exe -m a.gguf --port=8080", 8080, true)]
    [InlineData("koboldcpp.exe -p 8080", 8080, true)]
    [InlineData("llama-server.exe --port 8081", 8080, false)]
    [InlineData("llama-server.exe --top-p 8080 --port 9000", 8080, false)]
    public void Serves_port_reads_the_command_line(string cmd, int port, bool expected) =>
        Assert.Equal(expected, Engines.ServesPort(cmd, port));

    [Fact]
    public void Engine_server_is_found_by_its_program_and_port_only()
    {
        var p = Server("llama-cpp", port: 8080);
        var gufo = new GufoProcess(1, 0, @"C:\Gufo\gufo.exe serve qwen4 --port 8080", @"C:\Gufo\gufo.exe");
        var other = new GufoProcess(2, 0, $"\"{_exe}\" -m a.gguf --port 8081", _exe) { IsGufo = false };
        var mine = new GufoProcess(3, 0, $"\"{_exe}\" -m a.gguf --port 8080", _exe) { IsGufo = false };
        Assert.Equal(3, ServerManager.FindProcess(p, new[] { gufo, other, mine })?.Pid);
        Assert.Null(ServerManager.FindProcess(p, new[] { gufo, other }));
        // and a Gufo server never takes the engine's process for its own
        var g = new ServerProfile { Id = "text", Model = "qwen4", Port = 8080 };
        Assert.Equal(1, ServerManager.FindProcess(g, new[] { mine, gufo })?.Pid);
        Assert.Null(ServerManager.FindProcess(g, new[] { mine }));
    }

    [Fact]
    public void Engine_processes_have_no_gufo_command_line()
    {
        var mine = new GufoProcess(3, 0, $"\"{_exe}\" serve --port 8080", _exe) { IsGufo = false };
        Assert.Null(mine.Serve);
    }

    [Fact]
    public void Api_path_comes_from_the_engine()
    {
        var lemonade = new EngineDef { Id = "lemonade", Name = "Lemonade", Exe = _exe, Args = Engines.Preset("lemonade")!.Args, ApiPath = "api/v1/" };
        Engines.Source = () => new[] { _llama, lemonade };
        Assert.Equal("/v1", Server("llama-cpp").ApiPath);
        Assert.Equal("/api/v1", Server("lemonade").ApiPath);
        Assert.Equal("/v1", new ServerProfile().ApiPath);
    }

    [Fact]
    public void Gufo_reports_leave_other_engines_out()
    {
        var s = new AppSettings();
        s.Servers.Add(new ServerProfile { Id = "text", Name = "Text model", Model = "qwen4", Port = 39281 });
        s.Servers.Add(Server("llama-cpp"));
        s.Engines.Add(_llama);
        var json = SettingsTransfer.ExportGufoOnly(s);
        Assert.DoesNotContain("llama", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("qwen4", json);
        Assert.Contains("llama", SettingsTransfer.Export(s), StringComparison.OrdinalIgnoreCase);   // moving to a new PC keeps them
    }

    [Fact]
    public void Engine_stop_reasons_dont_blame_gufo()
    {
        var log = new[] { "==== llama.cpp: llama-server.exe -m a.gguf --port 8080", "load_model: failed to load model", "error: unknown argument: --bogus" };
        var why = StopReasons.ExplainEngine(log, "llama.cpp");
        Assert.DoesNotContain("Gufo", why.Cause);
        Assert.Contains("llama.cpp", why.Cause);
        Assert.Equal(StopFix.None, why.Action);
        var oom = StopReasons.ExplainEngine(new[] { "==== x", "ggml: out of memory" }, "llama.cpp");
        Assert.Equal("The GPU ran out of memory.", oom.Cause);
        Assert.DoesNotContain("sessions", oom.Fix);
    }

    [Fact]
    public void Model_bytes_counts_a_file_or_a_folders_gguf_files()
    {
        var f = Path.Combine(_dir, "m.gguf");
        File.WriteAllBytes(f, new byte[100]);
        File.WriteAllBytes(Path.Combine(_dir, "notes.txt"), new byte[50]);
        Assert.Equal(100, Engines.ModelBytes(f));
        Assert.Equal(100, Engines.ModelBytes(_dir));
        Assert.Equal(0, Engines.ModelBytes("some-lemonade-name"));
    }

    [Fact]
    public void Engines_are_saved_with_the_settings()
    {
        var s = new AppSettings();
        s.Engines.Add(_llama);
        s.Servers.Add(Server("llama-cpp"));
        var back = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(s, SettingsStore.Json), SettingsStore.Json)!;
        Assert.Equal(_exe, back.Engines.Single().Exe);
        Assert.Equal("llama-cpp", back.Servers.Single().Engine);
        Assert.True(back.Servers.Single().IsOtherEngine);
    }
}
