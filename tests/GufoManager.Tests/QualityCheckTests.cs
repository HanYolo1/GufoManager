using GufoManager.Core.Servers;

namespace GufoManager.Tests;

/// <summary>
/// 0.27.0: the quality check. Fixtures/gufo-VERSION/eval-result.json and eval-output.txt were recorded from a real
/// `gufo eval --questions 3 --greedy --output` run of each Gufo version against Qwen4 35B-A3B Q4, so a change in Gufo's
/// result format fails here instead of being misread.
/// </summary>
public class QualityCheckTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-quality-" + Guid.NewGuid().ToString("N"));
    private static string Fixture(string name, string version = "0.40.0") => Path.Combine(AppContext.BaseDirectory, "Fixtures", "gufo-" + version, name);

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Theory, MemberData(nameof(GufoContractTests.RunVersions), MemberType = typeof(GufoContractTests))]
    public void ReadsARealResult(string version)
    {
        var r = QualityCheck.ParseResult(File.ReadAllText(Fixture("eval-result.json", version)));
        // The name the server answers to: qwen4-35b-a3b-q4 in the 0.40.0 recording, Qwen4-35B-A3B (Gufo's own name for it) in 0.41.0's.
        Assert.Contains(r.ModelId, new[] { "qwen4-35b-a3b-q4", "Qwen4-35B-A3B" });
        Assert.True(r.Greedy);
        Assert.Equal(3, r.Cases.Count);
        Assert.Equal(r.Cases.Count(c => c.Passed), r.Passed);
        Assert.Equal(0, r.Errors);
        var first = r.Cases[0];
        Assert.Equal("GPQA Diamond", first.Source);
        Assert.Equal("recNu3MXkvWUzHZr9", first.CaseId);
        Assert.Equal("mcq", first.Kind);
        Assert.Equal("B", first.Expected);
        Assert.StartsWith("An intelligent civilization", first.Question, StringComparison.Ordinal);
        Assert.True(first.Seconds > 0);
        Assert.True(first.CompletionTokens > 0);
        Assert.Equal("stop", first.Finish);
    }

    [Theory, MemberData(nameof(GufoContractTests.RunVersions), MemberType = typeof(GufoContractTests))]
    public void ReadsRealProgressLinesInPieces(string version)
    {
        var text = File.ReadAllText(Fixture("eval-output.txt", version));
        var reader = new QualityCheck.ProgressReader();
        for (int i = 0; i < text.Length; i += 7) reader.Add(text.Substring(i, Math.Min(7, text.Length - i)));
        var result = QualityCheck.ParseResult(File.ReadAllText(Fixture("eval-result.json", version)));
        Assert.Equal(3, reader.Now.Done);
        Assert.Equal(3, reader.Now.Total);
        Assert.Equal(result.Passed, reader.Now.Passed);
        Assert.Equal(3 - result.Passed, reader.Now.Failed);
        Assert.StartsWith(result.Cases[2].Source + "/" + result.Cases[2].CaseId, reader.Now.Last, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"cases":[]}""")]
    [InlineData("""{"schema":"gufo.eval-result.v2","cases":[{"index":0}]}""")]
    [InlineData("""{"schema":"gufo.eval-result.v1","cases":[]}""")]
    [InlineData("not json")]
    public void RefusesWhatIsNotAResult(string json) =>
        Assert.Throws<InvalidDataException>(() => QualityCheck.ParseResult(json));

    [Fact]
    public void BuildsGufosArguments()
    {
        Assert.Equal(new[] { "eval", "--base-url", "http://127.0.0.1:8080/v1", "--questions", "20", "--greedy", "--output", "o.json" },
            QualityCheck.Arguments("http://127.0.0.1:8080/v1", 20, true, "o.json"));
        Assert.DoesNotContain("--greedy", QualityCheck.Arguments("u", 75, false, "o.json"));
    }

    [Fact]
    public void ExplainsTheMissingQuestionsFile()
    {
        const string output = "eval: cannot open evaluation data\n";
        Assert.True(QualityCheck.IsMissingData(output));
        var text = QualityCheck.ExplainFailure(output, @"C:\Gufo");
        Assert.Contains(QualityCheck.ExpectedDataPath, text, StringComparison.Ordinal);
        Assert.Contains(@"C:\Gufo\share\gufo\eval\antirez-ds4.json", text, StringComparison.Ordinal);
        Assert.Equal("gufo eval stopped: x error: connection refused", QualityCheck.ExplainFailure("x\nerror: connection refused\n", @"C:\Gufo"));
    }

    [Theory]
    [InlineData(@"C:\llm\gufo\qwen4-35b-a3b-q4\UD-Q4_K_XL\Qwen4-35B-A3B-UD-Q4_K_XL-00001-of-00002.gguf", "UD-Q4_K_XL")]
    [InlineData(@"C:\llm\gguf\Qwen4-35B-A3B-Q8_0\Qwen4-35B-A3B-Q8_0-00001-of-00002.gguf", "Q8_0")]
    [InlineData("model-BF16.gguf", "BF16")]
    [InlineData("qwen4-35b-a3b-q4", "Q4")]
    [InlineData("qwen4-35b-a3b", null)]
    [InlineData(null, null)]
    public void FindsTheQuantization(string? name, string? expected) => Assert.Equal(expected, QualityCheck.Quantization(name));

    [Fact]
    public void FindsTheLoadedFileInTheLog()
    {
        var lines = new[]
        {
            "2026-12-07 14:46:28 [INFO] [loader] event=load_started kind=text artifact=C:\\old.gguf rss_mib=0",
            "==== 2026-12-07 15:08  gufo serve llm ...",
            "2026-12-07 15:08:33 [INFO] [loader] event=load_started kind=text artifact=C:\\llm\\a-Q8_0.gguf rss_mib=0",
        };
        Assert.Equal(@"C:\llm\a-Q8_0.gguf", QualityCheck.LoadedArtifact(lines));
        Assert.Null(QualityCheck.LoadedArtifact(lines.Take(2)));
    }

    private QualityRun SaveFixture(QualityStore store, DateTime time, string model, double? seconds = 30)
    {
        var copy = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".json");
        Directory.CreateDirectory(_dir);
        File.Copy(Fixture("eval-result.json"), copy);
        return store.Save(copy, time, "0.40.0", model, "UD-Q4_K_XL", "32k context · 1 session · MTP", 3, true, seconds, imported: false, moveFile: true);
    }

    [Fact]
    public void SavesRunsWithTheRawOutputAndListsThemNewestFirst()
    {
        var store = new QualityStore(Path.Combine(_dir, "store"));
        var older = SaveFixture(store, new DateTime(2026, 12, 7, 15, 0, 0), "qwen4-35b-a3b-q4");
        var newer = SaveFixture(store, new DateTime(2026, 12, 7, 16, 0, 0), "qwen4-35b-a3b-q8");
        var all = store.All();
        Assert.Equal(new[] { newer.Id, older.Id }, all.Select(r => r.Id));
        Assert.True(File.Exists(store.RawPath(older.Id)));
        Assert.Equal(File.ReadAllText(Fixture("eval-result.json")), File.ReadAllText(store.RawPath(older.Id)));
        var loaded = all[1];
        Assert.Equal("0.40.0", loaded.GufoVersion);
        Assert.Equal("UD-Q4_K_XL", loaded.Quantization);
        Assert.Equal(3, loaded.Total);
        Assert.Empty(loaded.Cases);                        // the list keeps summaries; Load reads the questions
        Assert.Equal(3, store.Load(older.Id)!.Cases.Count);
        Assert.Contains("Gufo 0.40.0", loaded.Detail, StringComparison.Ordinal);
        Assert.Contains("qwen4-35b-a3b-q4 (UD-Q4_K_XL)", loaded.Label, StringComparison.Ordinal);

        store.Delete(older.Id);
        Assert.Single(store.All());
        Assert.False(File.Exists(store.RawPath(older.Id)));
    }

    [Fact]
    public void TwoRunsInTheSameSecondKeepBoth()
    {
        var store = new QualityStore(Path.Combine(_dir, "store"));
        var t = new DateTime(2026, 12, 7, 15, 0, 0);
        var a = SaveFixture(store, t, "m");
        var b = SaveFixture(store, t, "m");
        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal(2, store.All().Count);
    }

    [Fact]
    public void ImportsAFileRunByHand()
    {
        var store = new QualityStore(Path.Combine(_dir, "store"));
        var run = store.Import(Fixture("eval-result.json"));
        Assert.True(run.Imported);
        Assert.Null(run.GufoVersion);
        Assert.Equal("qwen4-35b-a3b-q4", run.Model);
        Assert.Equal("Q4", run.Quantization);
        Assert.True(File.Exists(Fixture("eval-result.json")), "importing copies the file, it doesn't move it");
        Assert.Contains("Gufo version not recorded", run.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void LeftoversOfCancelledRunsAreRemoved()
    {
        var store = new QualityStore(Path.Combine(_dir, "store"));
        var tmp = store.TempOutput();
        File.WriteAllText(tmp, "{}");
        store.CleanTemp();
        Assert.False(File.Exists(tmp));
    }

    private static EvalCase Case(int i, string id, string verdict) => new(i, "S", id, "mcq", "Q" + i, "A", "A", verdict, "stop", 10, 1);

    private static QualityRun Run(string id, params EvalCase[] cases) =>
        new(id, DateTime.Now, "0.40.0", "m", null, "", cases.Length, true, cases.Count(c => c.Passed), cases.Count(c => !c.Passed), 0, 0, 0, 10, false, cases);

    [Fact]
    public void ComparesTwoRunsQuestionByQuestion()
    {
        var a = Run("a", Case(0, "x", "passed"), Case(1, "y", "passed"), Case(2, "z", "failed"), Case(3, "w", "failed"));
        var b = Run("b", Case(0, "x", "passed"), Case(1, "y", "failed"), Case(2, "z", "passed"), Case(4, "v", "passed"));
        var d = QualityCheck.Compare(a, b);
        Assert.Equal(1, d.BothPassed);
        Assert.Equal(0, d.BothFailed);
        Assert.Equal(1, d.OnlyA);
        Assert.Equal(1, d.OnlyB);
        Assert.Equal(2, d.NotInBoth);
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, d.Rows.Select(r => r.Index));
        Assert.Equal("not asked", d.Rows.Single(r => r.CaseId == "w").BText);
        Assert.Equal(4, d.Rows.Count(r => r.Differs));
    }

    [Fact]
    public void EstimatesFromTheSameModelsRuns()
    {
        var history = new[] { Run("a", Case(0, "x", "passed"), Case(1, "y", "passed")) with { Model = "m", Seconds = 60 } };
        var (t, fromHistory) = QualityCheck.Estimate(history, "m", 20);
        Assert.True(fromHistory);
        Assert.Equal(TimeSpan.FromSeconds(600), t);
        var (guess, fromHistory2) = QualityCheck.Estimate(history, "other", 20);
        Assert.False(fromHistory2);
        Assert.Equal(TimeSpan.FromSeconds(QualityCheck.GuessSecondsPerQuestion * 20), guess);
    }
}
