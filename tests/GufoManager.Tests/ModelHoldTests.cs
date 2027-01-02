using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;

namespace GufoManager.Tests;

/// <summary>0.67.2: no server starts on a model while its files are being replaced, and a failure says why.</summary>
public class ModelHoldTests
{
    // No gufo.exe there: past the guard, Start stops at "gufo.exe isn't at ..." and never runs anything.
    private readonly ServerManager _servers;
    private readonly ServerProfile _p = new() { Id = "x", Name = "X", Port = 58233, Model = "qwen4-35b-a3b-q8" };

    public ModelHoldTests()
    {
        var s = new AppSettings { GufoDir = Path.Combine(Path.GetTempPath(), "gm-none-" + Guid.NewGuid().ToString("N")) };
        _servers = new ServerManager(() => s, new GufoCli(() => s));
    }

    [Fact]
    public async Task A_held_model_doesnt_start_and_others_do()
    {
        var held = ServerManager.ModelHeldText(_p.Model);
        var hold = await _servers.HoldModelsAsync(new[] { "QWEN4-35b-a3b-q8" });
        Assert.Equal(held, _servers.HeldBack(_p));
        Assert.Equal(held, _servers.Start(_p));
        Assert.Equal(held, await _servers.RestartAsync(_p));
        var other = new ServerProfile { Id = "y", Name = "Y", Port = 58234, Model = "qwen3-tts" };
        Assert.Null(_servers.HeldBack(other));
        Assert.Contains("gufo.exe isn't at", _servers.Start(other));
        Assert.Null(_servers.HeldBack(new ServerProfile { Id = "e", Model = _p.Model, Engine = "llama-cpp" }));
        hold.Dispose();
        Assert.Contains("gufo.exe isn't at", _servers.Start(_p));
    }

    [Fact]
    public async Task Two_holds_on_a_model_both_have_to_end()
    {
        var a = await _servers.HoldModelsAsync(new[] { _p.Model, _p.Model });
        var b = await _servers.HoldModelsAsync(new[] { _p.Model });
        a.Dispose();
        a.Dispose();
        Assert.NotNull(_servers.HeldBack(_p));
        b.Dispose();
        Assert.Null(_servers.HeldBack(_p));
    }

    [Fact]
    public async Task The_hold_waits_for_a_start_in_progress_and_refuses_the_next_at_once()
    {
        var starting = _servers.TryBeginStart()!;
        var holding = _servers.HoldModelsAsync(new[] { _p.Model });
        Assert.NotNull(_servers.HeldBack(_p));
        await Task.Delay(300);
        Assert.False(holding.IsCompleted);
        starting.Dispose();
        (await holding.WaitAsync(TimeSpan.FromSeconds(20))).Dispose();
    }

    [Theory]
    [InlineData("> gufo model update m\nUpdating m\nerror: rename C:\\llm\\m: Access is denied. (os error 5)\n\n[failed: exit code 1]\n", true)]
    [InlineData("error: The process cannot access the file because it is being used by another process. (os error 32)\n", true)]
    [InlineData("Updating m\nerror: HTTP error 503\n\n[failed: exit code 1]\n", false)]
    [InlineData("error: HTTP error 500\n", false)]
    public void A_failure_names_its_reason(string output, bool inUse) =>
        Assert.Equal(inUse, ModelJobFailure.Reason(output).StartsWith(ModelJobFailure.InUse, StringComparison.Ordinal));

    [Fact]
    public void A_failure_without_output_says_so() =>
        Assert.Equal("Gufo gave no reason.", ModelJobFailure.Reason("> gufo model update m\n\n[failed: exit code 1]\n"));

    [Theory]
    [InlineData("--context 8192", "--context")]
    [InlineData("--context=8192", "--context")]
    [InlineData("-c 8192", "--context")]
    [InlineData("-j 3", "--sessions")]
    [InlineData("--sessions 3", "--sessions")]
    [InlineData("-p 9000", "--port")]
    [InlineData("-i 127.0.0.1", "--host")]
    [InlineData("--mtp-model D:\\b.gguf", "--mtp-model")]
    public void An_option_typed_by_hand_is_passed_once(string extra, string option)
    {
        var p = new ServerProfile { Kind = ServerKind.Llm, Model = "m", Port = 8080, Host = "127.0.0.1", Sessions = 2, Context = 4096, Mtp = true, ExtraArgs = extra };
        var args = ServerArgs.Build(p, @"C:\a.gguf");
        Assert.Single(args, a => ServerArgs.IsOption(a, option));
        Assert.EndsWith(extra, string.Join(' ', args));
        // The rest still comes from the fields.
        foreach (var o in new[] { "--port", "--host", "--model", "--sessions", "--context", "--speculative" })
            Assert.Single(args, a => ServerArgs.IsOption(a, o));
    }

    [Fact]
    public void A_draft_file_of_another_kind_replaces_the_apps_choice()
    {
        var p = new ServerProfile { Kind = ServerKind.Llm, Model = "m", Port = 8080, Mtp = true, ExtraArgs = "--dflash-model D:\\d.gguf" };
        var args = ServerArgs.Build(p, @"C:\a.gguf");
        Assert.DoesNotContain("--mtp-model", args);
        Assert.DoesNotContain("--speculative", args);
    }
}
