using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// The quality check on the Benchmarks sub-page: runs `gufo eval` (Gufo's DS4 capability questions) against this text
/// server and saves each result. Measured on this PC; not one of Gufo's quality reports.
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
    partial void OnQualityRunningChanged(bool value) { OnPropertyChanged(nameof(BenchBusy)); OnPropertyChanged(nameof(BenchIdle)); }

    /// <summary>"About 15 min for 20 questions, from this model's earlier runs."</summary>
    public string QualityEstimate
    {
        get
        {
            var model = ServedModel.Length > 0 ? ServedModel : Profile.Model;
            var (t, fromHistory) = QualityCheck.Estimate(_qualitySummaries, model, QualityQuestions);
            var minutes = Math.Max(1, (int)Math.Round(t.TotalMinutes));
            return $"About {(t.TotalHours >= 1 ? Format.Duration(t) : minutes == 1 ? "1 minute" : $"{minutes} minutes")} for {QualityQuestions} questions" +
                   (fromHistory ? ", from this model's earlier runs." : ", a rough guess until this model has a run (hard questions take longer).");
        }
    }

    // ---- Running ------------------------------------------------------------------------
    private bool CanRunQuality() => !QualityRuns.Running && !Measuring && !Busy && State == ServerState.Running && IsText && !IsOtherEngine && ServedModel.Length > 0;

    [RelayCommand(CanExecute = nameof(CanRunQuality))]
    private async Task QualityRunAsync()
    {
        var (estimate, _) = QualityCheck.Estimate(_qualitySummaries, ServedModel, QualityQuestions);
        if (!Shell.Confirm(
                $"Run a quality check on {Profile.Name}?\n\n" +
                $"Gufo asks the server {QualityQuestions} of {QualityCheck.Label}, one at a time, and grades the answers" +
                (QualityGreedy ? " (greedy: temperature 0, so runs can be compared)" : "") + $". It takes about {Format.Duration(estimate)}.\n\n" +
                "The server is busy the whole time: apps using it get slower answers until the check finishes or you cancel it.\n\n" +
                "The result is measured on this PC and saved under Benchmarks, with the speed Gufo measured on each question. It isn't one of Gufo's quality reports.",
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
        var (quant, gpu) = LoadedModel();
        var reader = new QualityCheck.ProgressReader();
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _host.Usage.OwnBusy(Profile.Port);
        try
        {
            var version = (await _host.Cli.GetVersionAsync())?.Version;
            using var starting = _host.Servers.TryBeginStart();   // 0.65.4: not while a Gufo update swaps versions
            if (starting is null) { QualityStatus = ServerManager.StartsHeldText; return; }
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
            }, _ => starting.Dispose(), _qualityCts.Token);

            if (!result.Ok || !File.Exists(output))
            {
                QualityMissingData = QualityCheck.IsMissingData(result.Output);
                QualityStatus = QualityCheck.ExplainFailure(result.Output, _host.Settings.GufoDir);
                _host.Activity.Record($"Quality check on {Profile.Name} failed", problem: true);
                return;
            }
            var run = QualityRuns.Save(output, started, version, model, quant, settings, QualityQuestions, QualityGreedy,
                Math.Round(sw.Elapsed.TotalSeconds), imported: false, moveFile: true, gpuUsedMiB: gpu);
            QualityStatus = $"Finished: {run.Score}, in {Format.Duration(sw.Elapsed)}. It's ticked in the table below.";
            _host.Activity.Record($"Quality check on {Profile.Name}: {run.Score} ({model})");
            _host.NotifyIfAway("Quality check finished", $"{Profile.Name}: {run.Score}, in {Format.Duration(sw.Elapsed)}.", Pages.Server);
            PickOnly(run.Id);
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

    /// <summary>Copies Gufo's questions file to where gufo eval looks for it; Windows asks for administrator rights.</summary>
    [RelayCommand]
    private async Task QualityCopyDataAsync()
    {
        var from = QualityCheck.ShippedDataPath(_host.Settings.GufoDir);
        if (!File.Exists(from)) { Shell.Error($"Gufo's questions file isn't in the Gufo folder ({from}), so there's nothing to copy."); return; }
        var to = QualityCheck.ExpectedDataPath;
        if (!Shell.Confirm($"Copy Gufo's questions file to where gufo eval looks for it?\n\nFrom: {from}\nTo: {to}\n\n" +
                           "That folder needs administrator rights, so Windows will ask. Nothing else is changed.", "Quality check")) return;
        var dir = Path.GetDirectoryName(to)!;
        var script = $"New-Item -ItemType Directory -Force -Path '{dir.Replace("'", "''")}' | Out-Null; Copy-Item -LiteralPath '{from.Replace("'", "''")}' -Destination '{to.Replace("'", "''")}' -Force";
        QualityStatus = "Waiting for Windows' administrator prompt...";
        try
        {
            // 0.34.1: off the UI thread. Starting with "runas" waits for the user's answer to the prompt, and the copy
            // itself is waited for too; the window stays responsive meanwhile.
            await Task.Run(async () =>
            {
                var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
                foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", script }) psi.ArgumentList.Add(a);
                using var p = Process.Start(psi);
                if (p is not null)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                    try { await p.WaitForExitAsync(cts.Token); } catch (OperationCanceledException) { }
                }
            });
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
            PickOnly(run.Id);
            QualityStatus = $"Imported: {run.Label}. Its Gufo version and server settings weren't recorded.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Shell.Error("That file isn't a gufo eval result this version can read: " + e.Message);
        }
    }

    private bool CanImportQuality() => !QualityRunning;

    private bool HasQualityRun() => BenchOne is { Kind: BenchmarkKind.Quality } && HasBenchOne && !QualityRunning;

    [RelayCommand(CanExecute = nameof(HasQualityRun))]
    private void QualityShowRaw()
    {
        if (BenchOne is { } r && File.Exists(QualityRuns.RawPath(r.Id))) Shell.OpenFile(QualityRuns.RawPath(r.Id));
    }

    [RelayCommand(CanExecute = nameof(HasQualityRun))]
    private void QualityDelete()
    {
        if (BenchOne is not { } r || !Shell.Confirm($"Delete this quality check from the history?\n\n{r.When} · {r.ModelWithQuant} · {r.ScoreText}", "Quality check")) return;
        try { QualityRuns.Delete(r.Id); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error("Couldn't delete it: " + e.Message); return; }
        _picks.Remove(r.Id);
        LoadBenchmarks();
    }

    [RelayCommand]
    private void QualityOpenFolder()
    {
        Directory.CreateDirectory(QualityRuns.Folder);
        Shell.OpenFolder(QualityRuns.Folder);
    }
}
