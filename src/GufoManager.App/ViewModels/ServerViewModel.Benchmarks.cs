using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>A row of the Benchmarks table; ticking it picks the run to see, or two to compare.</summary>
public sealed partial class BenchRowViewModel : ObservableObject
{
    private readonly Action<BenchRowViewModel> _pickedChanged;
    public BenchmarkRun Run { get; }
    [ObservableProperty] private bool _picked;
    public string PickName => $"Pick the {Run.KindText.ToLowerInvariant()} run of {Run.When}, {Run.ModelWithQuant}";

    public BenchRowViewModel(BenchmarkRun run, bool picked, Action<BenchRowViewModel> onPicked)
    {
        Run = run;
        _picked = picked;
        _pickedChanged = onPicked;
    }

    partial void OnPickedChanged(bool value) => _pickedChanged(this);
}

/// <summary>
/// The Benchmarks sub-page: speed measurements and quality checks of this server in one table. Tick a run to see
/// it, two to compare them. Nothing here runs unless the user starts it; the history is read when the page opens,
/// only summaries are kept, and a run's questions and answers are read from disk when they're opened.
/// </summary>
public sealed partial class ServerViewModel
{
    public const string AllModels = "All models";
    private List<BenchmarkRun> _benchAll = new();
    private List<QualityRun> _qualitySummaries = new();
    private readonly List<string> _picks = new();   // ids, in the order they were ticked
    private bool _fillingBench;

    public ObservableCollection<BenchRowViewModel> BenchRows { get; } = new();
    public ObservableCollection<string> BenchModels { get; } = new();
    [ObservableProperty] private string _benchModel = AllModels;
    partial void OnBenchModelChanged(string value) { if (!_fillingBench) FillBenchRows(); }

    public bool HasBenchRuns => _benchAll.Count > 0;
    public bool BenchBusy => QualityRunning || Measuring;
    public bool BenchIdle => !BenchBusy;
    partial void OnMeasuringChanged(bool value) { OnPropertyChanged(nameof(BenchBusy)); OnPropertyChanged(nameof(BenchIdle)); }

    // ---- The picked run, or two compared ---------------------------------------------------
    [ObservableProperty] private BenchmarkRun? _benchOne;
    [ObservableProperty] private BenchmarkComparison? _benchComparison;
    public bool HasBenchOne => BenchOne is not null && BenchComparison is null;
    public bool HasBenchTwo => BenchComparison is not null;
    public bool BenchOneIsQuality => BenchOne?.Kind == BenchmarkKind.Quality && HasBenchOne;
    /// <summary>The picked quality check's failed questions, or the questions two checks graded differently.</summary>
    public ObservableCollection<EvalDiffRow> BenchQuestions { get; } = new();
    [ObservableProperty] private string _benchQuestionsHeader = "";
    public bool HasBenchQuestions => BenchQuestions.Count > 0;
    private QualityRun? _questionsA, _questionsB;

    partial void OnBenchOneChanged(BenchmarkRun? value) => NotifyBenchDetail();
    partial void OnBenchComparisonChanged(BenchmarkComparison? value) => NotifyBenchDetail();

    public bool HasBenchPick => BenchOne is not null || BenchComparison is not null;
    /// <summary>Column names for the two runs: their quantization (or model), the newer first.</summary>
    public string BenchNameA => BenchComparison?.NameA ?? "This run";
    public string BenchNameB => BenchComparison?.NameB ?? "";

    private void NotifyBenchDetail()
    {
        OnPropertyChanged(nameof(HasBenchOne));
        OnPropertyChanged(nameof(HasBenchTwo));
        OnPropertyChanged(nameof(HasBenchPick));
        OnPropertyChanged(nameof(BenchNameA));
        OnPropertyChanged(nameof(BenchNameB));
        OnPropertyChanged(nameof(BenchOneIsQuality));
        QualityShowRawCommand.NotifyCanExecuteChanged();
        QualityDeleteCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Every speed measurement and quality check on this PC, oldest first (for the benchmark_results agent tool).</summary>
    public List<BenchmarkRun> AllBenchmarkRuns() => Benchmarks.Merge(_speedTest.History(), QualityRuns.All());

    /// <summary>Reads the history when the Benchmarks page opens, or after a run; keeps what was picked.</summary>
    public void LoadBenchmarks()
    {
        _qualitySummaries = QualityRuns.All();
        _benchAll = Benchmarks.Merge(_speedTest.History(), _qualitySummaries);
        _picks.RemoveAll(id => _benchAll.All(r => r.Id != id));
        _fillingBench = true;
        var keep = BenchModel;
        BenchModels.Clear();
        BenchModels.Add(AllModels);
        foreach (var m in Benchmarks.Models(_benchAll)) BenchModels.Add(m);
        BenchModel = BenchModels.Contains(keep) ? keep : AllModels;
        _fillingBench = false;
        FillBenchRows();
        OnPropertyChanged(nameof(HasBenchRuns));
        OnPropertyChanged(nameof(QualityEstimate));
        QualityRunCommand.NotifyCanExecuteChanged();
    }

    /// <summary>After a run or an import: reads the history again and ticks only that run.</summary>
    private void PickOnly(string id)
    {
        _picks.Clear();
        _picks.Add(id);
        LoadBenchmarks();
    }

    private void FillBenchRows()
    {
        BenchRows.Clear();
        foreach (var r in _benchAll.Where(r => BenchModel == AllModels || string.Equals(r.Model, BenchModel, StringComparison.OrdinalIgnoreCase)))
            BenchRows.Add(new BenchRowViewModel(r, _picks.Contains(r.Id), OnRowPicked));
        RefreshBenchDetail();
    }

    private void OnRowPicked(BenchRowViewModel row)
    {
        if (_fillingBench) return;
        if (row.Picked) { if (!_picks.Contains(row.Run.Id)) _picks.Add(row.Run.Id); }
        else _picks.Remove(row.Run.Id);
        // Two at most: ticking a third unticks the first.
        while (_picks.Count > 2)
        {
            var first = _picks[0];
            _picks.RemoveAt(0);
            _fillingBench = true;
            foreach (var r in BenchRows.Where(r => r.Run.Id == first)) r.Picked = false;
            _fillingBench = false;
        }
        RefreshBenchDetail();
    }

    private void RefreshBenchDetail()
    {
        var picked = _picks.Select(id => _benchAll.FirstOrDefault(r => r.Id == id)).OfType<BenchmarkRun>().ToList();
        BenchQuestions.Clear();
        BenchQuestionsHeader = "";
        CloseQuestion();
        BenchTrendOpen = false;
        _questionsA = _questionsB = null;
        if (picked.Count == 2)
        {
            // The newer run first: "Q8_0 vs UD-Q4_K_XL" reads as what changed against what was there.
            var (a, b) = picked[0].Time >= picked[1].Time ? (picked[0], picked[1]) : (picked[1], picked[0]);
            if (a.Kind == BenchmarkKind.Quality && b.Kind == BenchmarkKind.Quality)
            {
                _questionsA = QualityRuns.Load(a.Id);
                _questionsB = QualityRuns.Load(b.Id);
            }
            BenchOne = null;
            BenchComparison = Benchmarks.Compare(a, b, _questionsA, _questionsB);
            if (BenchComparison.Questions is { } diff)
            {
                foreach (var row in diff.Rows.Where(r => r.A is not null && r.B is not null && r.Differs)) BenchQuestions.Add(row);
                BenchQuestionsHeader = BenchQuestions.Count switch
                {
                    0 => "No question graded differently",
                    1 => "1 question graded differently",
                    var n => $"{n} questions graded differently",
                };
            }
        }
        else
        {
            BenchComparison = null;
            BenchOne = picked.FirstOrDefault();
            if (BenchOne is { Kind: BenchmarkKind.Quality } one && QualityRuns.Load(one.Id) is { } full)
            {
                _questionsA = full;
                foreach (var c in full.Cases.Where(c => !c.Passed)) BenchQuestions.Add(new EvalDiffRow(c.Index, c.Source, c.CaseId, c.Question, c.Verdict, null));
                BenchQuestionsHeader = BenchQuestions.Count switch
                {
                    0 => "Every question passed",
                    1 => "1 question not passed",
                    var n => $"{n} questions not passed",
                };
            }
        }
        OnPropertyChanged(nameof(HasBenchQuestions));
        OnPropertyChanged(nameof(BenchTrendHeader));
    }

    // ---- One question's answers, read when it's opened --------------------------------------
    [ObservableProperty] private EvalDiffRow? _benchQuestion;
    [ObservableProperty] private EvalAnswer? _benchAnswerA;
    [ObservableProperty] private EvalAnswer? _benchAnswerB;
    public bool HasBenchAnswer => BenchQuestion is not null;
    public string BenchQuestionTitle => BenchQuestion is { } q ? $"Question {q.Number} ({q.Source})" : "";
    partial void OnBenchQuestionChanged(EvalDiffRow? value) { OnPropertyChanged(nameof(HasBenchAnswer)); OnPropertyChanged(nameof(BenchQuestionTitle)); }

    [RelayCommand]
    private void OpenQuestion(EvalDiffRow? row)
    {
        if (row is null || BenchQuestion == row) { CloseQuestion(); return; }
        BenchQuestion = row;
        BenchAnswerA = _questionsA is { } a ? QualityRuns.Answer(a.Id, row.CaseId) : null;
        BenchAnswerB = _questionsB is { } b ? QualityRuns.Answer(b.Id, row.CaseId) : null;
    }

    private void CloseQuestion()
    {
        BenchQuestion = null;
        BenchAnswerA = null;
        BenchAnswerB = null;
    }

    // ---- Trend: the picked run's model over time, drawn only while it's open ------------------
    public ObservableCollection<SpeedBar> BenchTrend { get; } = new();
    [ObservableProperty] private bool _benchTrendOpen;
    private string? TrendModel => (BenchComparison is not null ? _picks.Select(id => _benchAll.FirstOrDefault(r => r.Id == id)).OfType<BenchmarkRun>().FirstOrDefault() : BenchOne)?.Model;
    public string BenchTrendHeader => TrendModel is { } m ? $"Trend for {m}" : "Trend";
    partial void OnBenchTrendOpenChanged(bool value)
    {
        BenchTrend.Clear();
        if (value && TrendModel is { } m) foreach (var bar in Benchmarks.Trend(_benchAll, m)) BenchTrend.Add(bar);
    }

    /// <summary>The model file's quantization and the GPU memory in use, from the server's log, when a run starts.</summary>
    private (string? Quantization, int? GpuUsedMiB) LoadedModel()
    {
        try
        {
            var lines = FileTail.Read(LogFile, 2 * 1024 * 1024).Split('\n');
            var quant = QualityCheck.Quantization(QualityCheck.LoadedArtifact(lines));
            var load = GufoLog.LastLoad(lines.Select(l => GufoLog.Parse(l.TrimEnd('\r'))).ToList());
            return (quant ?? QualityCheck.Quantization(Profile.Model) ?? QualityCheck.Quantization(ServedModel), load?.GpuUsedMiB);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (QualityCheck.Quantization(Profile.Model) ?? QualityCheck.Quantization(ServedModel), null);
        }
    }
}
