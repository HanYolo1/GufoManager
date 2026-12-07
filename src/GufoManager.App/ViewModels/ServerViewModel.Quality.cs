using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// The Quality check sub-page: runs `gufo eval` (Gufo's DS4 capability questions) against this text server, keeps
/// each result, and compares two runs question by question. Measured on this PC; not one of Gufo's quality reports.
/// </summary>
public sealed partial class ServerViewModel
{
    private QualityStore QualityRuns => _host.Quality;
    private CancellationTokenSource? _qualityCts;

    public IReadOnlyList<int> QualityQuestionChoices => QualityCheck.QuestionCounts;
    [ObservableProperty] private int _qualityQuestions = QualityCheck.QuestionCounts[0];
    [ObservableProperty] private bool _qualityGreedy = true;
    [ObservableProperty] private bool _qualityRunning;
    [ObservableProperty] private string _qualityStatus = "";
    [ObservableProperty] private double _qualityDone;
    [ObservableProperty] private double _qualityTotal = 1;
    /// <summary>Set when gufo eval couldn't find its questions file: offers to copy it where Gufo looks.</summary>
    [ObservableProperty] private bool _qualityMissingData;

    partial void OnQualityQuestionsChanged(int value) => OnPropertyChanged(nameof(QualityEstimate));
    partial void OnQualityRunningChanged(bool value) => OnPropertyChanged(nameof(QualityIdle));
    public bool QualityIdle => !QualityRunning;

    /// <summary>"About 15 min for 20 questions, from this model's earlier runs."</summary>
    public string QualityEstimate
    {
        get
        {
            var model = ServedModel.Length > 0 ? ServedModel : Profile.Model;
            var (t, fromHistory) = QualityCheck.Estimate(QualityHistory, model, QualityQuestions);
            return $"About {Format.Duration(t)} for {QualityQuestions} questions" +
                   (fromHistory ? ", from this model's earlier runs." : ", a rough guess until this model has a run (hard questions take longer).");
        }
    }

    // ---- History and comparison ----------------------------------------------------------
    public ObservableCollection<QualityRun> QualityHistory { get; } = new();
    public ObservableCollection<EvalDiffRow> QualityRows { get; } = new();
    [ObservableProperty] private QualityRun? _qualityRun;
    [ObservableProperty] private QualityRun? _qualityCompare;
    [ObservableProperty] private bool _qualityOnlyDifferences;
    [ObservableProperty] private string _qualityCompareSummary = "";
    public bool HasQualityHistory => QualityHistory.Count > 0;
    public bool HasQualityCompare => QualityCompare is not null;

    partial void OnQualityRunChanged(QualityRun? value) { FillQualityRows(); QualityShowRawCommand.NotifyCanExecuteChanged(); QualityDeleteCommand.NotifyCanExecuteChanged(); }
    partial void OnQualityCompareChanged(QualityRun? value) { OnPropertyChanged(nameof(HasQualityCompare)); FillQualityRows(); }
    partial void OnQualityOnlyDifferencesChanged(bool value) => FillQualityRows();

    [RelayCommand] private void QualityClearCompare() => QualityCompare = null;

    /// <summary>Fills the history when the Quality check page opens.</summary>
    public void LoadQualityHistory()
    {
        var keep = QualityRun?.Id;
        var keepCompare = QualityCompare?.Id;
        QualityHistory.Clear();
        foreach (var r in QualityRuns.All()) QualityHistory.Add(r);
        OnPropertyChanged(nameof(HasQualityHistory));
        OnPropertyChanged(nameof(QualityEstimate));
        QualityRun = QualityHistory.FirstOrDefault(r => r.Id == keep)
            ?? QualityHistory.FirstOrDefault(r => r.Model == ServedModel) ?? QualityHistory.FirstOrDefault();
        QualityCompare = keepCompare is null ? null : QualityHistory.FirstOrDefault(r => r.Id == keepCompare);
        FillQualityRows();
        QualityRunCommand.NotifyCanExecuteChanged();
    }

    private void FillQualityRows()
    {
        QualityRows.Clear();
        QualityCompareSummary = "";
        if (QualityRun is not { } a) return;
        if (QualityCompare is { } b && b.Id != a.Id)
        {
            var diff = QualityCheck.Compare(a, b);
            QualityCompareSummary = diff.Summary("this run", "the compared run");
            foreach (var row in diff.Rows.Where(r => !QualityOnlyDifferences || r.Differs)) QualityRows.Add(row);
        }
        else
        {
            foreach (var c in a.Cases.Where(c => !QualityOnlyDifferences || !c.Passed))
                QualityRows.Add(new EvalDiffRow(c.Index, c.Source, c.CaseId, c.Question, c.Verdict, null));
        }
    }

    // ---- Running ------------------------------------------------------------------------
    private bool CanRunQuality() => !QualityRuns.Running && !Busy && State == ServerState.Running && IsText && ServedModel.Length > 0;

    [RelayCommand(CanExecute = nameof(CanRunQuality))]
    private async Task QualityRunAsync()
    {
        var (estimate, _) = QualityCheck.Estimate(QualityHistory, ServedModel, QualityQuestions);
        if (!Shell.Confirm(
                $"Run a quality check on {Profile.Name}?\n\n" +
                $"Gufo asks the server {QualityQuestions} of {QualityCheck.Label}, one at a time, and grades the answers" +
                (QualityGreedy ? " (greedy: temperature 0, so runs can be compared)" : "") + $". It takes about {Format.Duration(estimate)}.\n\n" +
                "The server is busy the whole time: apps using it get slower answers until the check finishes or you cancel it.\n\n" +
                "The result is measured on this PC and saved in the history here. It isn't one of Gufo's quality reports.",
                "Quality check")) return;

        QualityRuns.Running = true;
        QualityRunning = true;
        QualityMissingData = false;
        QualityDone = 0;
        QualityTotal = QualityQuestions;
        QualityStatus = "Starting gufo eval...";
        NotifyQualityCommands();
        _qualityCts = new CancellationTokenSource();
        var output = QualityRuns.TempOutput();
        var started = DateTime.Now;
        var sw = Stopwatch.StartNew();
        var model = ServedModel;
        var settings = QualitySettingsText();
        var quant = QualityQuantization();
        var reader = new QualityCheck.ProgressReader();
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _host.Usage.OwnBusy(Profile.Port);
        try
        {
            var version = (await _host.Cli.GetVersionAsync())?.Version;
            var result = await _host.Cli.RunAsync(QualityCheck.Arguments(BaseUrl, QualityQuestions, QualityGreedy, output), text =>
            {
                if (!reader.Add(text)) return;
                var p = reader.Now;
                ui.BeginInvoke(() =>
                {
                    QualityDone = p.Done;
                    QualityTotal = Math.Max(1, p.Total);
                    QualityStatus = $"{p.Done} of {p.Total} questions · {p.Passed} passed, {p.Failed} failed · {Format.Duration(sw.Elapsed)} · last: {p.Last}";
                });
            }, _qualityCts.Token);

            if (!result.Ok || !File.Exists(output))
            {
                QualityMissingData = QualityCheck.IsMissingData(result.Output);
                QualityStatus = QualityCheck.ExplainFailure(result.Output, _host.Settings.GufoDir);
                _host.Activity.Record($"Quality check on {Profile.Name} failed", problem: true);
                return;
            }
            var run = QualityRuns.Save(output, started, version, model, quant, settings, QualityQuestions, QualityGreedy,
                Math.Round(sw.Elapsed.TotalSeconds), imported: false, moveFile: true);
            QualityStatus = $"Finished: {run.Score}, in {Format.Duration(sw.Elapsed)}. Saved to the history below.";
            _host.Activity.Record($"Quality check on {Profile.Name}: {run.Score} ({model})");
            LoadQualityHistory();
            QualityRun = QualityHistory.FirstOrDefault(r => r.Id == run.Id);
        }
        catch (OperationCanceledException)
        {
            QualityStatus = $"Cancelled after {Format.Duration(sw.Elapsed)}; nothing was saved.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            QualityStatus = "The quality check couldn't finish: " + e.Message;
        }
        finally
        {
            _host.Usage.OwnDone(Profile.Port);
            QualityRuns.CleanTemp();
            _qualityCts?.Dispose();
            _qualityCts = null;
            QualityRuns.Running = false;
            QualityRunning = false;
            NotifyQualityCommands();
        }
    }

    [RelayCommand] private void QualityCancel() => _qualityCts?.Cancel();

    private void NotifyQualityCommands()
    {
        QualityRunCommand.NotifyCanExecuteChanged();
        QualityImportCommand.NotifyCanExecuteChanged();
        QualityDeleteCommand.NotifyCanExecuteChanged();
    }

    /// <summary>"32k context · 1 session · MTP part of the main weights": what the running server was started with.</summary>
    private string QualitySettingsText()
    {
        int? context = ServedContext ?? _lastLoad?.Context ?? (Profile.Context > 0 ? Profile.Context : null);
        int? sessions = _lastLoad?.Sessions ?? (Profile.Sessions > 0 ? Profile.Sessions : null);
        var parts = new List<string>();
        if (context is { } c) parts.Add(Display.ContextShort(c) + " context");
        if (sessions is { } s) parts.Add($"{s} session{(s == 1 ? "" : "s")}");
        parts.Add(RunningDraftName());
        return string.Join(" · ", parts);
    }

    /// <summary>The quantization of the file the server loaded (its log), else of the model setting.</summary>
    private string? QualityQuantization()
    {
        try
        {
            var lines = FileTail.Read(LogFile, 2 * 1024 * 1024).Split('\n');
            if (QualityCheck.Quantization(QualityCheck.LoadedArtifact(lines)) is { } q) return q;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return QualityCheck.Quantization(Profile.Model) ?? QualityCheck.Quantization(ServedModel);
    }

    /// <summary>Copies Gufo's questions file to where gufo eval looks for it; Windows asks for administrator rights.</summary>
    [RelayCommand]
    private void QualityCopyData()
    {
        var from = QualityCheck.ShippedDataPath(_host.Settings.GufoDir);
        if (!File.Exists(from)) { Shell.Error($"Gufo's questions file isn't in the Gufo folder ({from}), so there's nothing to copy."); return; }
        var to = QualityCheck.ExpectedDataPath;
        if (!Shell.Confirm($"Copy Gufo's questions file to where gufo eval looks for it?\n\nFrom: {from}\nTo: {to}\n\n" +
                           "That folder needs administrator rights, so Windows will ask. Nothing else is changed.", "Quality check")) return;
        var dir = Path.GetDirectoryName(to)!;
        var script = $"New-Item -ItemType Directory -Force -Path '{dir.Replace("'", "''")}' | Out-Null; Copy-Item -LiteralPath '{from.Replace("'", "''")}' -Destination '{to.Replace("'", "''")}' -Force";
        try
        {
            var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", script }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            p?.WaitForExit(60_000);
        }
        catch (System.ComponentModel.Win32Exception) { QualityStatus = "Not copied: Windows' administrator prompt was cancelled."; return; }
        if (File.Exists(to))
        {
            QualityMissingData = false;
            QualityStatus = "Copied. Run the quality check again.";
            _host.Activity.Record($"Copied Gufo's eval questions to {to}");
        }
        else QualityStatus = "The file wasn't copied. Copy it yourself from an administrator PowerShell.";
    }

    [RelayCommand(CanExecute = nameof(CanImportQuality))]
    private void QualityImport()
    {
        var file = Shell.PickFile("Import a gufo eval result", "gufo eval result (*.json)|*.json", null);
        if (file is null) return;
        try
        {
            var run = QualityRuns.Import(file);
            LoadQualityHistory();
            QualityRun = QualityHistory.FirstOrDefault(r => r.Id == run.Id);
            QualityStatus = $"Imported: {run.Label}. Its Gufo version and server settings weren't recorded.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Shell.Error("That file isn't a gufo eval result this version can read: " + e.Message);
        }
    }

    private bool CanImportQuality() => !QualityRunning;

    private bool HasQualityRun() => QualityRun is not null && !QualityRunning;

    [RelayCommand(CanExecute = nameof(HasQualityRun))]
    private void QualityShowRaw()
    {
        if (QualityRun is { } r && File.Exists(QualityRuns.RawPath(r.Id))) Shell.OpenFile(QualityRuns.RawPath(r.Id));
    }

    [RelayCommand(CanExecute = nameof(HasQualityRun))]
    private void QualityDelete()
    {
        if (QualityRun is not { } r || !Shell.Confirm($"Delete this quality check from the history?\n\n{r.Label}", "Quality check")) return;
        try { QualityRuns.Delete(r.Id); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error("Couldn't delete it: " + e.Message); return; }
        QualityRun = null;
        LoadQualityHistory();
    }

    [RelayCommand]
    private void QualityOpenFolder()
    {
        Directory.CreateDirectory(QualityRuns.Folder);
        Shell.OpenFolder(QualityRuns.Folder);
    }
}
