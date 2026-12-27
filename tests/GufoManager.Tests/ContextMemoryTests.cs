using GufoManager.Core.Models;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;
using Xunit;

namespace GufoManager.Tests;

public class ContextMemoryTests
{
    // Header values as Qwen4 35B-A3B's and Qwen3.8 27B's GGUF files carry them (Q8 downloads, Dec 2026).
    private static GgufInfo Qwen4() => GgufHeader.Build(new Dictionary<string, object>
    {
        ["general.architecture"] = "qwen4exp", ["qwen4exp.block_count"] = 41L, ["qwen4exp.context_length"] = 1048576L,
        ["qwen4exp.embedding_length"] = 2048L, ["qwen4exp.attention.head_count"] = 16L, ["qwen4exp.attention.head_count_kv"] = 2L,
        ["qwen4exp.attention.key_length"] = 256L, ["qwen4exp.attention.value_length"] = 256L,
        ["qwen4exp.nextn_predict_layers"] = 1L, ["qwen4exp.full_attention_interval"] = 4L,
    }, Array.Empty<string>());

    private static GgufInfo Qwen38() => GgufHeader.Build(new Dictionary<string, object>
    {
        ["general.architecture"] = "qwen35", ["qwen35.block_count"] = 65L, ["qwen35.context_length"] = 262144L,
        ["qwen35.embedding_length"] = 5120L, ["qwen35.attention.head_count"] = 24L, ["qwen35.attention.head_count_kv"] = 4L,
        ["qwen35.attention.key_length"] = 256L, ["qwen35.attention.value_length"] = 256L,
        ["qwen35.nextn_predict_layers"] = 1L, ["qwen35.full_attention_interval"] = 4L,
    }, Array.Empty<string>());

    [Fact]
    public void The_cost_per_token_comes_from_the_attention_layers()
    {
        // 40 layers, every 4th with attention, plus the MTP block: 11 x 2 heads x (256 + 256) x 2 bytes.
        Assert.Equal(22528, ContextMemory.BytesPerToken(Qwen4()));
        Assert.Equal(17 * 4 * 512 * 2, ContextMemory.BytesPerToken(Qwen38()));
    }

    [Fact]
    public void It_matches_what_Gufo_measured_on_the_Strix_Halo()
    {
        // Gufo's load lines (Qwen4 35B-A3B, speed-up off): 33,576 MiB at 32k x 1 and 38,469 MiB at 128k x 2.
        long per = ContextMemory.BytesPerToken(Qwen4())!.Value;
        long at32 = 33576L << 20, at128 = 38469L << 20;
        var baseBytes = ContextMemory.BaseBytes(at32, new MemoryShape(32768, 1), per, null)!.Value;
        var predicted = ContextMemory.Estimate(baseBytes, per, new MemoryShape(131072, 2));
        Assert.InRange(predicted, at128 - (100L << 20), at128 + (100L << 20));
    }

    [Fact]
    public void A_dense_model_without_the_interval_counts_every_layer()
    {
        var g = GgufHeader.Build(new Dictionary<string, object>
        {
            ["general.architecture"] = "llama", ["llama.block_count"] = 32L, ["llama.embedding_length"] = 4096L,
            ["llama.attention.head_count"] = 32L, ["llama.attention.head_count_kv"] = 8L,
        }, Array.Empty<string>());
        Assert.Equal(32 * 8 * (128 + 128) * 2, ContextMemory.BytesPerToken(g));
        Assert.Null(ContextMemory.BytesPerToken(GgufHeader.Build(new Dictionary<string, object> { ["general.architecture"] = "x" }, Array.Empty<string>())));
    }

    [Fact]
    public void Without_a_measurement_the_model_files_are_the_base()
    {
        Assert.Equal(1000, ContextMemory.BaseBytes(null, null, 10, 1000));
        Assert.Null(ContextMemory.BaseBytes(null, null, 10, null));
        Assert.Equal(0, ContextMemory.BaseBytes(5, new MemoryShape(100, 1), 10, null)); // never below 0
    }

    [Fact]
    public void Sessions_left_to_Gufo_count_as_one()
    {
        Assert.Equal(131072, new MemoryShape(131072, 0).Tokens);
        Assert.Equal(262144, new MemoryShape(131072, 2).Tokens);
        Assert.Equal(new MemoryShape(131072, 2), MemoryShape.Parse("131072x2"));
        Assert.Null(MemoryShape.Parse("nonsense"));
        Assert.Equal(1048576, ContextMemory.EffectiveContext(0, 1048576));
    }

    [Fact]
    public void The_table_offers_contexts_up_to_the_models_own()
    {
        Assert.Equal(new long[] { 8192, 32768, 65536, 131072, 262144 }, ContextMemory.TableContexts(262144, 131072));
        Assert.Equal(new long[] { 8192, 32768, 65536, 100000, 131072 }, ContextMemory.TableContexts(131072, 100000));
        Assert.Equal("128k", ContextMemory.ContextLabel(131072));
        Assert.Equal("1M", ContextMemory.ContextLabel(1048576));
    }

    [Theory]
    [InlineData("gufo.exe serve --port 8080 llm --model q --context 131072 --sessions 2", 131072, 2)]
    [InlineData("gufo.exe serve --port 8090 llm --model q -c 32768", 32768, 0)]
    [InlineData("gufo.exe serve llm --model q --context=65536 -j 4", 65536, 4)]
    [InlineData("gufo.exe serve llm --model q", 0, 0)]
    public void Reads_context_and_sessions_from_a_running_server(string commandLine, long context, int sessions) =>
        Assert.Equal(new MemoryShape(context, sessions), ServerArgs.Shape(commandLine));

    [Fact]
    public void Two_settings_of_one_model_need_different_amounts()
    {
        long measured = 38469L << 20;
        var ran = new MemoryShape(131072, 2);
        var at128 = ContextMemory.Need(Qwen4(), 131072, 1, measured, ran, null)!;
        var at256 = ContextMemory.Need(Qwen4(), 262144, 1, measured, ran, null)!;
        Assert.Equal(131072 * 22528L, at256.Bytes - at128.Bytes);
        Assert.Equal(measured, at256.Bytes);          // 256k x 1 holds as many tokens as the measured 128k x 2
        Assert.True(at128.Estimate.Measured);
        // Never run here: its files plus the cache, marked as an estimate. Nothing known: no estimate.
        var files = ContextMemory.Need(Qwen4(), 131072, 1, null, null, 30L << 30)!;
        Assert.Equal((30L << 30) + 131072 * 22528L, files.Bytes);
        Assert.False(files.Estimate.Measured);
        Assert.Null(ContextMemory.Need(Qwen4(), 131072, 1, null, null, null));
        Assert.Null(ContextMemory.Need(null, 131072, 1, measured, ran, null));
    }
}
