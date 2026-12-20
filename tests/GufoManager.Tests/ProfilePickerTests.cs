using GufoManager.Core.Servers;
using Xunit;

namespace GufoManager.Tests;

public class ProfilePickerTests
{
    private static readonly RunnableModel Big = new("qwen4-35b", "Qwen4 35B", ServerKind.Llm, "qwen4-35b", 20L << 30);
    private static readonly RunnableModel Small = new("qwen4-8b", "Qwen4 8B", ServerKind.Llm, "qwen4-8b", 6L << 30);
    private static readonly RunnableModel Coder = new("qwen4-coder-30b", "Qwen4 Coder 30B", ServerKind.Llm, "qwen4-coder-30b", 18L << 30);
    private static readonly RunnableModel Asr = new("whisper", "Whisper", ServerKind.Asr, "whisper", 1L << 30);
    private static readonly RunnableModel Tts = new("kokoro", "Kokoro", ServerKind.Tts, "kokoro", 1L << 30);
    private static readonly RunnableModel Embed = new("bge", "BGE", ServerKind.Embedding, "bge", 1L << 30);

    [Fact]
    public void Picks_the_largest_that_fits_what_is_left()
    {
        var all = new[] { Big, Small, Coder, Asr, Tts };
        var needs = ProfilePicker.Needs(new[] { ProfileUse.Chatting, ProfileUse.Coding }, all, 24L << 30);
        Assert.Equal(new[] { "chat", "code" }, needs.Select(n => n.Id));
        Assert.Same(Big, needs[0].Suggested);           // 20 of 24 GB
        Assert.Same(Coder, needs[1].Suggested);         // the only coder; doesn't fit, still the coding model
        Assert.True(needs[1].Shares);
        Assert.DoesNotContain(Coder, needs[0].Choices.Where(c => c == needs[0].Suggested));
    }

    [Fact]
    public void Documents_bring_the_chat_model_and_voice_needs_two()
    {
        var needs = ProfilePicker.Needs(new[] { ProfileUse.Documents, ProfileUse.Voice }, new[] { Small, Asr, Tts, Embed }, 0);
        Assert.Equal(new[] { "chat", "asr", "tts", "embed" }, needs.Select(n => n.Id));
        Assert.All(needs, n => Assert.NotNull(n.Suggested));
    }

    [Fact]
    public void A_need_with_nothing_installed_has_no_choice_and_names_read_well()
    {
        var needs = ProfilePicker.Needs(new[] { ProfileUse.Images }, new[] { Small }, 0);
        Assert.Empty(needs[0].Choices);
        Assert.Null(needs[0].Suggested);
        Assert.Equal("Chatting, Coding and Images", ProfilePicker.NameFor(new[] { ProfileUse.Images, ProfileUse.Chatting, ProfileUse.Coding }));
        Assert.Equal("Voice", ProfilePicker.NameFor(new[] { ProfileUse.Voice }));
    }
    [Fact]
    public void Measured_text_uses_the_latest_speed_and_quality_runs()
    {
        BenchmarkRun Run(BenchmarkKind k, int day, string model, double? tps = null, int? passed = null) =>
            new(k, $"{k}{day}", new DateTime(2026, 12, day), model, null, null, "", tps, null, null, null, passed, passed is null ? null : 50,
                null, null, null, null, null, null, null, false);
        var runs = new[] { Run(BenchmarkKind.Speed, 1, "qwen", 40), Run(BenchmarkKind.Speed, 5, "qwen", 52.4), Run(BenchmarkKind.Quality, 3, "QWEN", passed: 41) };
        Assert.Equal("52 tok/s, 41/50 questions", Benchmarks.MeasuredText(runs, "qwen"));
        Assert.Equal("", Benchmarks.MeasuredText(runs, "other"));
    }
}
