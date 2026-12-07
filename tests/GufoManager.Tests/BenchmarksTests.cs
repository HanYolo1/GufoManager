using System.Text.Json;
using GufoManager.Core.Servers;

namespace GufoManager.Tests;

/// <summary>
/// 0.28.0: the Benchmarks view. Fixtures/gufo-0.40.0/eval-75-q4.json and eval-75-q8.json are the real 75-question
/// `gufo eval --greedy` runs of Qwen4 35B-A3B UD-Q4_K_XL and Q8_0 on 7 Dec 2026 (Gufo 0.40.0, 32k context, 1 session,
/// MTP), with the answers and questions shortened.
/// </summary>
public class BenchmarksTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-bench-" + Guid.NewGuid().ToString("N"));
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "gufo-0.40.0", name);
    private const string Settings = "32k context · 1 session · MTP part of the main weights";

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private (QualityStore Store, QualityRun Q4, QualityRun Q8) SaveBoth()
    {
        var store = new QualityStore(Path.Combine(_dir, "store"));
        Directory.CreateDirectory(_dir);
        QualityRun Save(string fixture, DateTime time, string model, string quant, int gpu, double seconds)
        {
            var copy = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".json");
            File.Copy(Fixture(fixture), copy);
            return store.Save(copy, time, "0.40.0", model, quant, Settings, 75, true, seconds, imported: false, moveFile: true, gpuUsedMiB: gpu);
        }
        var q4 = Save("eval-75-q4.json", new DateTime(2026, 12, 7, 15, 8, 0), "qwen4-35b-a3b-q4", "UD-Q4_K_XL", 34529, 3848);
        var q8 = Save("eval-75-q8.json", new DateTime(2026, 12, 7, 16, 14, 0), "qwen4-35b-a3b-q8", "Q8_0", 44325, 3805);
        return (store, q4, q8);
    }

    [Fact]
    public void ReadsGufosSpeedFiguresFromTheResult()
    {
        var s = QualitySpeed.FromResult(File.ReadAllText(Fixture("eval-75-q4.json")))!;
        Assert.Equal(76.5, s.DecodePerSecond);
        Assert.Equal(969, s.PromptPerSecond);              // questions with no prompt time recorded are left out
        Assert.Equal(0.647, s.DraftAcceptance);
        Assert.Equal(16.4, s.MedianSeconds);
        Assert.Equal(9.2, s.LowerQuartileSeconds);
        Assert.Equal(51.3, s.UpperQuartileSeconds);
        Assert.Equal(3897, s.AverageTokens);
        Assert.Equal(260, s.MedianTtftMs);
        Assert.Null(QualitySpeed.FromResult("""{"cases":[]}"""));
        Assert.Null(QualitySpeed.FromResult("not json"));
    }

    [Fact]
    public void ComparesQ8WithQ4LikeTheReport()
    {
        var (store, q4, q8) = SaveBoth();
        var runs = store.All();
        var a = BenchmarkRun.From(runs.Single(r => r.Id == q8.Id));
        var b = BenchmarkRun.From(runs.Single(r => r.Id == q4.Id));
        var c = Benchmarks.Compare(a, b, store.Load(q8.Id), store.Load(q4.Id));

        Assert.Equal("Q8_0 vs UD-Q4_K_XL: +1 question (3 gained, 2 lost), same speed, +9.6 GiB", c.Verdict);
        Assert.Null(c.Warning);
        Assert.Equal(5, c.ChangedQuestions);
        Assert.Equal(new[] { 14, 43, 61, 66, 67 }, c.Questions!.Rows.Where(r => r.Differs).Select(r => r.Number));
        Assert.Equal("60/75 (80%)", c.Metrics.Single(m => m.Name == "Score").A);
        Assert.Equal("59/75 (79%)", c.Metrics.Single(m => m.Name == "Score").B);
        Assert.Equal("8", c.Metrics.Single(m => m.Name.StartsWith("Answers cut off", StringComparison.Ordinal)).A);
        Assert.Equal(("Q8_0", "UD-Q4_K_XL"), (c.NameA, c.NameB));
    }

    [Fact]
    public void WarnsWhenTheRunsArentLikeForLike()
    {
        var (store, q4, q8) = SaveBoth();
        var runs = store.All();
        var a = BenchmarkRun.From(runs.Single(r => r.Id == q8.Id)) with { Settings = "64k context · 1 session · MTP part of the main weights" };
        var b = BenchmarkRun.From(runs.Single(r => r.Id == q4.Id));
        var c = Benchmarks.Compare(a, b);
        Assert.Contains("Not like for like", c.Warning, StringComparison.Ordinal);
        Assert.Contains("64k context", c.Warning, StringComparison.Ordinal);
        // Without the questions loaded, the verdict is speed and memory only.
        Assert.Equal("Q8_0 vs UD-Q4_K_XL: same speed, +9.6 GiB", c.Verdict);
    }

    [Fact]
    public void SpeedRunsAndQualityChecksShareOneTable()
    {
        var (store, _, _) = SaveBoth();
        var speed = new SpeedResult(new DateTime(2026, 12, 7, 17, 0, 0), "qwen4-35b-a3b-q4", "MTP part of the main weights", "0.40.0", 32768, 1,
            81.2, 400, 380, 250, null, "UD-Q4_K_XL", 900, 240, 34529);
        var all = Benchmarks.Merge(new[] { speed }, store.All());
        Assert.Equal(3, all.Count);
        Assert.Equal(BenchmarkKind.Speed, all[0].Kind);                // newest first
        Assert.Equal(new[] { "qwen4-35b-a3b-q4", "qwen4-35b-a3b-q8" }, Benchmarks.Models(all));
        Assert.Equal("81.2 tok/s", all[0].SpeedText);
        Assert.Equal("-", all[0].ScoreText);
        Assert.Equal("60/75", all[1].ScoreText);
        Assert.Equal(Settings, all[0].Settings);

        var mixed = Benchmarks.Compare(all[0], all.Single(r => r.Model == "qwen4-35b-a3b-q4" && r.Kind == BenchmarkKind.Quality));
        Assert.Contains("measure speed differently", mixed.Warning, StringComparison.Ordinal);

        var trend = Benchmarks.Trend(all, "qwen4-35b-a3b-q4");
        Assert.Equal(2, trend.Count);
        Assert.Equal("76.5 tok/s · 59/75", trend[0].Value);             // oldest first, score beside the speed
        Assert.Equal(1, trend[1].Fraction);
    }

    [Fact]
    public void OlderSpeedLinesStillRead()
    {
        // A line saved by 0.27.0: no quantization, prompt speed, first token or GPU memory.
        const string line = """{"Time":"2026-12-05T12:00:00","Model":"Qwen4","MtpSource":"separate MTP file","GufoVersion":"0.40.0","Context":131072,"Sessions":2,"TokensPerSecond":96.3,"Tokens":400,"DraftTokens":384,"DraftAccepted":252,"Power":null}""";
        var r = JsonSerializer.Deserialize<SpeedResult>(line)!;
        var row = BenchmarkRun.From(r);
        Assert.Null(row.Quantization);
        Assert.Null(row.GpuUsedMiB);
        Assert.Equal("96.3 tok/s", row.SpeedText);
        Assert.Equal("Qwen4", row.ShortName);
    }

    [Fact]
    public void RunsSavedBefore028GetTheirSpeedOnce()
    {
        var (store, q4, _) = SaveBoth();
        // Make it look like a 0.27.0 file: no speed figures, no question count.
        var path = Path.Combine(store.Folder, q4.Id + ".run.json");
        var old = JsonSerializer.Deserialize<QualityRun>(File.ReadAllText(path))! with { Speed = null, Asked = null, GpuUsedMiB = null };
        File.WriteAllText(path, JsonSerializer.Serialize(old));
        var again = store.All().Single(r => r.Id == q4.Id);
        Assert.Equal(76.5, again.Speed!.DecodePerSecond);
        Assert.Equal(75, again.Total);
        Assert.Contains("\"Asked\": 75", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void ReadsOneAnswerFromGufosOutput()
    {
        var (store, q4, q8) = SaveBoth();
        var row = Benchmarks.Compare(BenchmarkRun.From(q8), BenchmarkRun.From(q4), q8, q4).Questions!.Rows.First(r => r.Number == 43);
        var a = store.Answer(q8.Id, row.CaseId)!;
        var b = store.Answer(q4.Id, row.CaseId)!;
        Assert.Equal("passed", a.Verdict);
        Assert.Equal("failed", b.Verdict);
        Assert.Equal("length", b.Finish);
        Assert.Contains("cut off at the token limit", b.Summary, StringComparison.Ordinal);
        Assert.StartsWith("Passed: answered", a.Summary, StringComparison.Ordinal);
        Assert.Null(store.Answer(q8.Id, "no-such-question"));
    }
}
