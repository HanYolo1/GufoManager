using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using Xunit;

namespace GufoManager.Tests;

/// <summary>0.37.0: running speech, voice and embedding servers on the NPU (Gufo's --npu).</summary>
[Collection("Engines")]   // ServerArgs.NpuHelp is shared
public class NpuTests
{
    private const string AsrHelp = "Usage: gufo serve asr [OPTIONS]\n\nOptions:\n      --model <MODEL>  Model id\n      --npu[=<BOOL>]  Transcribe on the XDNA NPU instead of the GPU (qwen3-asr)\n  -h, --help  Print help\n";

    private static readonly Dictionary<ServerKind, IReadOnlyList<string>> Help = new()
    {
        [ServerKind.Asr] = new[] { "qwen3-asr" },
        [ServerKind.Embedding] = new[] { "embeddinggemma-2" },
    };

    [Fact]
    public void Reads_the_models_npu_names()
    {
        Assert.Equal(new[] { "qwen3-asr" }, ServerArgs.ParseNpuModels(AsrHelp));
        Assert.Null(ServerArgs.ParseNpuModels("Options:\n      --model <MODEL>\n      --npu-cache <DIR>  Not the switch\n"));
        Assert.Empty(ServerArgs.ParseNpuModels("      --npu[=<BOOL>]  Run on the NPU (default: false)\n")!);
        Assert.Empty(ServerArgs.ParseNpuModels("      --npu  Run on the NPU\n")!);
    }

    [Theory]
    [InlineData(ServerKind.Asr, "qwen3-asr", true)]
    [InlineData(ServerKind.Asr, "QWEN3-ASR", true)]
    [InlineData(ServerKind.Asr, "whisper-large", false)]
    [InlineData(ServerKind.Tts, "qwen3-tts", false)]   // not in this help
    [InlineData(ServerKind.Llm, "qwen3-asr", false)]
    public void Offered_only_where_gufo_lists_it(ServerKind kind, string model, bool expected) =>
        Assert.Equal(expected, ServerArgs.CanRunOnNpu(new ServerProfile { Kind = kind, Model = model }, Help));

    [Fact]
    public void Never_for_another_engine() =>
        Assert.False(ServerArgs.CanRunOnNpu(new ServerProfile { Kind = ServerKind.Asr, Model = "qwen3-asr", Engine = "x" }, Help));

    [Fact]
    public void Passes_npu_when_chosen()
    {
        var before = ServerArgs.NpuHelp;
        try
        {
            var p = new ServerProfile { Kind = ServerKind.Asr, Model = "qwen3-asr", Port = 8081, Npu = true };
            ServerArgs.NpuHelp = null;   // not read yet: passed as saved
            Assert.Contains("--npu", ServerArgs.Build(p, null, null));
            ServerArgs.NpuHelp = Help;
            Assert.Equal("--npu", ServerArgs.Build(p, null, null)[^1]);
            Assert.DoesNotContain("--npu", ServerArgs.Build(new ServerProfile { Kind = ServerKind.Asr, Model = "qwen3-asr", Port = 8081 }, null, null));
            // A Gufo that no longer lists it for this model: left out, so the server still starts.
            Assert.DoesNotContain("--npu", ServerArgs.Build(new ServerProfile { Kind = ServerKind.Tts, Model = "qwen3-tts", Port = 8082, Npu = true }, null, null));
            // Typed under Extra options: not passed twice.
            Assert.Single(ServerArgs.Build(new ServerProfile { Kind = ServerKind.Asr, Model = "qwen3-asr", Npu = true, ExtraArgs = "--npu=false" }, null, null), a => a.StartsWith("--npu"));
            Assert.Contains("on the NPU", p.ChangesFromGufoDefaults());
        }
        finally { ServerArgs.NpuHelp = before; }
    }

    [Fact]
    public void Reads_gufos_npu_check()
    {
        var pass = "=== Gufo Diagnostics ===\nOverall Status  : [PASS]\n\n--- Checks ---\n  [PASS] npu: XDNA NPU xrt0 opens through XRT\n      - devices: 1\n      - driver: NPU Strix Halo\n      - firmware: \n";
        Assert.Equal(new NpuState(true, "XDNA NPU xrt0 opens through XRT (NPU Strix Halo)"), NpuCheck.Parse(pass));
        var fail = "--- Checks ---\r\n  [FAIL] npu: no XDNA device found\r\n";
        Assert.Equal(new NpuState(false, "no XDNA device found"), NpuCheck.Parse(fail));
        Assert.Null(NpuCheck.Parse("--- Checks ---\n  [PASS] gpu: ok\n"));
    }
}
