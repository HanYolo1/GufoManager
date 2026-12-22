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

    [Fact]
    public void Quality_scores_rank_the_models_that_fit()
    {
        var mid = new RunnableModel("qwen4-14b", "Qwen4 14B", ServerKind.Llm, "qwen4-14b", 10L << 30);
        var scores = new Dictionary<RunnableModel, double> { [Small] = 0.8, [mid] = 0.6 };
        double? Score(RunnableModel m) => scores.TryGetValue(m, out var s) ? s : null;
        // Big fits but isn't checked: the best checked one that fits wins.
        var chat = ProfilePicker.Needs(new[] { ProfileUse.Chatting }, new[] { Big, mid, Small }, 24L << 30, score: Score)[0];
        Assert.Same(Small, chat.Suggested);
        Assert.Contains("Best score", chat.Why);
        Assert.Equal(new[] { Small, mid, Big }, chat.Choices);   // checked first, best first
        // The best checked one doesn't fit: the next checked one that does.
        scores[Big] = 0.9;
        Assert.Same(Big, ProfilePicker.Needs(new[] { ProfileUse.Chatting }, new[] { Big, mid, Small }, 24L << 30, score: Score)[0].Suggested);
        Assert.Same(Small, ProfilePicker.Needs(new[] { ProfileUse.Chatting }, new[] { Big, mid, Small }, 8L << 30, score: Score)[0].Suggested);
        // None checked: the largest that fits, and it says so.
        var plain = ProfilePicker.Needs(new[] { ProfileUse.Chatting }, new[] { Big, mid, Small }, 12L << 30)[0];
        Assert.Same(mid, plain.Suggested);
        Assert.Contains("largest that fits", plain.Why);
        // None fits: the smallest.
        Assert.Contains("smallest", ProfilePicker.Needs(new[] { ProfileUse.Chatting }, new[] { Big, mid }, 4L << 30)[0].Why);
    }

    [Fact]
    public void A_models_score_is_its_latest_quality_check()
    {
        static BenchmarkRun Q(string model, int passed, int asked, int day) => new(BenchmarkKind.Quality, model + day, new DateTime(2026, 12, day), model, null, null, "",
            null, null, null, null, passed, asked, 0, null, null, null, null, null, null, false);
        var runs = new[] { Q("a", 10, 20, 1), Q("a", 15, 20, 5), Q("b", 0, 0, 3) };
        Assert.Equal(0.75, Benchmarks.QualityScore(runs, "A"));
        Assert.Null(Benchmarks.QualityScore(runs, "b"));
        Assert.Null(Benchmarks.QualityScore(runs, "c"));
    }

    [Fact]
    public void Ready_rows_show_the_latest_speed_and_score()
    {
        static BenchmarkRun Q(string model, int passed, int asked, int day, double? tps = null) => new(BenchmarkKind.Quality, model + day, new DateTime(2026, 12, day), model, null, null, "",
            tps, null, null, null, passed, asked, 0, null, null, null, null, null, null, false);
        static BenchmarkRun S(string model, double tps, int day) => new(BenchmarkKind.Speed, model + "s" + day, new DateTime(2026, 12, day), model, null, null, "",
            tps, null, null, null, null, null, null, null, null, null, null, null, null, false);
        var runs = new[] { S("a", 40.4, 1), S("a", 52.2, 4), Q("a", 41, 50, 3, 30), Q("b", 8, 10, 2, 61.6), S("c", 9, 1) };
        Assert.Equal("52 tok/s, scored 41/50", Benchmarks.RowText(runs, "A"));
        Assert.Equal("62 tok/s, scored 8/10", Benchmarks.RowText(runs, "b"));
        Assert.Equal("9 tok/s", Benchmarks.RowText(runs, "c"));
        Assert.Equal("", Benchmarks.RowText(runs, "d"));
        Assert.Equal("52 tok/s", Benchmarks.RowSpeed(runs, "a"));
        Assert.Equal("scored 41/50", Benchmarks.RowScore(runs, "a"));
        Assert.Equal("", Benchmarks.RowScore(runs, "c"));
    }
}
