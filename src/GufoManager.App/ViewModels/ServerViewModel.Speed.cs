using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;
/// <summary>A server's speed measurement (Benchmarks sub-page) and settings advice from its log.</summary>
public sealed partial class ServerViewModel
{
    // ---- Speed measurement ------------------------------------------------------------
    private SpeedTest _speedTest => _host.Speed;

    /// <summary>
    /// 0.50.0, for "Why is it slow?": the share of the context the last request filled, the requests being answered
    /// now, and why the last speed measurement was slower than the one before (if its heat or power explains it).
    /// </summary>
    public (double? ContextShare, int Busy, string? SpeedNote, string? MeasuredDriver, DateTime? MeasuredAt) SlowParts()
    {
        var last = GufoLog.LastFinished(_allLines);
        int? ctx = ServedContext ?? (Profile.Context > 0 ? Profile.Context : null);
        double? share = last?.PromptTokens is { } p && ctx is > 0 ? (double)(p + (last.GeneratedTokens ?? 0)) / ctx.Value : null;
        var history = _speedTest.History().Where(r => r.Model == ServedModel || r.Model == Profile.Model).OrderBy(r => r.Time).ToList();
        // Only a recent measurement (30 days) counts as a reason now, with its date.
        string? note = history.Count > 0 && DateTime.Now - history[^1].Time < TimeSpan.FromDays(30)
                       && HeatNote.Explain(history[^1], HeatNote.Previous(history, history[^1])) is { Length: > 0 } n
            ? $"{n} (measured {history[^1].Time.ToString("d MMM", System.Globalization.CultureInfo.CurrentCulture)})" : null;
        var lastDriver = history.LastOrDefault(r => r.GpuDriver is not null);
        return (share, State == ServerState.Running ? GufoLog.OpenRequests(_allLines).Count : 0, note, lastDriver?.GpuDriver, lastDriver?.Time);
    }
    [ObservableProperty] private string _speedText = "";
    [ObservableProperty] private bool _measuring;

    /// <summary>
    /// The draft model the running server was started with (its command line), so a measurement
    /// is labelled by what ran, not by settings that apply at the next restart.
    /// </summary>
    private string RunningDraftName()
    {
        var a = ServerArgs.Split(_runningCommandLine);
        var i = a.FindIndex(x => x.Equals("--speculative", StringComparison.OrdinalIgnoreCase));
        var mode = i >= 0 && i + 1 < a.Count ? a[i + 1].ToLowerInvariant() : null;
        if (_runningCommandLine is null || mode == "mtp") return mode == "mtp" ? MtpSourceName() : "speed-up off";
        return mode switch
        {
            "dflash2" => "DFlash2 draft model",
            "dspark" => "DSpark draft model",
            null or "off" => "speed-up off",
            _ => mode,
        };
    }

    private string MtpSourceName()
    {
        try
        {
            return _host.Servers.DescribeMtp(Profile).Kind switch
            {
                MtpSourceKind.SeparateFile => "separate MTP file",
                MtpSourceKind.MainWeights => "MTP part of the main weights",
                MtpSourceKind.HandPicked => "MTP from the GGUF file",
                MtpSourceKind.DFlash2 => "DFlash2 draft model",
                MtpSourceKind.DSpark => "DSpark draft model",
                _ => "no draft model",
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "MTP unknown"; }
    }

    private bool CanMeasure() => !Busy && !Measuring && !QualityRunning && State == ServerState.Running && IsText && ServedModel.Length > 0;

    [RelayCommand(CanExecute = nameof(CanMeasure))]
    private async Task MeasureSpeedAsync()
    {
        if (!Shell.Confirm("Measure generation speed?\n\nGufo Manager sends the same short coding prompt 4 times (about 20 seconds). " +
            "Apps using the server meanwhile get slower answers. The result is saved under Benchmarks.", "Measure speed")) return;
        if (await MeasureAsync("Measuring: ") is { } r) _host.NotifyIfAway("Speed measured", $"{Profile.Name}: {r.Describe()}.", Pages.Server);
    }

    /// <summary>
    /// The speed check after a Gufo update: the same measurement without asking (the setting "Check the text server's
    /// speed after a Gufo update" is the consent). Null when the server can't be measured now or the run failed.
    /// </summary>
    public Task<SpeedResult?> MeasureAfterUpdateAsync() =>
        CanMeasure() ? MeasureAsync("Speed check after the Gufo update: ") : Task.FromResult<SpeedResult?>(null);

    /// <summary>0.38.0: the same check after an AMD driver update (same setting).</summary>
    public Task<SpeedResult?> MeasureAfterDriverUpdateAsync() =>
        CanMeasure() ? MeasureAsync("Speed check after the AMD driver update: ") : Task.FromResult<SpeedResult?>(null);

    /// <summary>0.43.0: the same measurement for the Hardware page's power modes (it asks the user itself).</summary>
    public Task<SpeedResult?> MeasureForPowerModeAsync(Action<string> report) =>
        CanMeasure() ? MeasureAsync("Measuring: ", report) : Task.FromResult<SpeedResult?>(null);

    /// <summary>0.64.0: Cancel for a speed measurement (Benchmarks and the Hardware page's power modes); nothing is saved.</summary>
    private CancellationTokenSource? _measureCts;

    [RelayCommand] private void MeasureCancel() => _measureCts?.Cancel();

    private async Task<SpeedResult?> MeasureAsync(string label, Action<string>? report = null)
    {
        using var cts = new CancellationTokenSource();
        _measureCts = cts;
        Measuring = true;
        MeasureSpeedCommand.NotifyCanExecuteChanged();
        QualityRunCommand.NotifyCanExecuteChanged();
        try
        {
            var version = (await _host.Cli.GetVersionAsync())?.Version;
            var progress = new Progress<string>(s => { SpeedText = label + s; report?.Invoke(label + s); });
            _host.Usage.OwnBusy(Profile.Port);
            SpeedResult result;
            var (quant, gpu) = LoadedModel();
            var history = _speedTest.History();
            try
            {
                result = await _speedTest.RunAsync(BaseUrl, ServedModel, RunningDraftName(), version, ServedContext ?? Profile.Context, Profile.Sessions, progress, quant, gpu,
                    gpu: () => _host.Gpu.Value.Read(), ct: cts.Token);
            }
            finally { _host.Usage.OwnDone(Profile.Port); }
            // 0.43.0, heat watch: the GPU's temperature and power next to the speed, and why it's slower when they explain it.
            var heat = HeatNote.Explain(result, HeatNote.Previous(history, result));
            SpeedText = $"Measured: {result.Describe()}" + (HeatNote.Gpu(result) is { Length: > 0 } g ? $", {g}" : "") + ". It's ticked in the table below." +
                        (heat is null ? "" : "\n" + heat);
            report?.Invoke(SpeedText);
            PickOnly(Benchmarks.SpeedId(result));
            return result;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            SpeedText = "Cancelled; nothing was saved.";
            report?.Invoke(SpeedText);
            return null;
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or IOException or System.Text.Json.JsonException)
        {
            SpeedText = "Couldn't measure: " + e.Message;
            return null;
        }
        finally { _measureCts = null; Measuring = false; MeasureSpeedCommand.NotifyCanExecuteChanged(); QualityRunCommand.NotifyCanExecuteChanged(); }
    }

    /// <summary>0.65.1: the table as it's shown (its model filter applied), tab-separated, for a spreadsheet or a message.</summary>
    [RelayCommand]
    private void CopyBenchResults()
    {
        var lines = new List<string> { "When\tKind\tModel\tSpeed\tScore\tGufo" };
        lines.AddRange(BenchRows.Select(r => string.Join('\t', r.Run.When, r.Run.KindText, r.Run.ModelWithQuant, r.Run.SpeedText, r.Run.ScoreText, r.Run.GufoText)));
        Shell.Copy(string.Join(Environment.NewLine, lines));
    }

    /// <summary>
    /// 0.65.1: clears the speed history (every server's measurements: one file), after asking. The file is kept as
    /// .bak and Undo puts it back; written to Activity. Quality checks are deleted one by one on their rows.
    /// </summary>
    [RelayCommand]
    private void ClearSpeedHistory()
    {
        var path = _speedTest.HistoryPath;
        int n = _speedTest.History().Count;
        if (n == 0) { Shell.Info("No speed measurements yet."); return; }
        if (Measuring) { Shell.Info("A measurement is running; clear the history once it's done."); return; }
        if (!Shell.ConfirmRisky($"Clear all {n} speed measurement(s), of every server? Quality checks stay. Undo at the bottom of the window puts them back for a few seconds; " +
                                $"after that the old file stays as {Path.GetFileName(path)}.bak until the next clear.", "Clear speed history")) return;
        var bak = path + ".bak";
        try { File.Move(path, bak, overwrite: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error("Couldn't clear the speed history: " + ErrorHints.Explain(e)); return; }
        _host.Activity.Record($"Speed history cleared ({n} measurement(s)); the old file is {Path.GetFileName(bak)}");
        LoadBenchmarks();
        UndoBar.Instance.Offer($"Cleared {n} speed measurement(s).", () =>
        {
            // A measurement saved since (this server or another) started a new file: don't overwrite it, and say why.
            if (File.Exists(path))
            {
                Shell.Info($"A new measurement was saved since, so the old ones weren't put back. They're in {bak}.", "Clear speed history");
                return false;
            }
            if (!File.Exists(bak)) { Shell.Info($"{Path.GetFileName(bak)} is gone, so there's nothing to put back.", "Clear speed history"); return false; }
            try { File.Move(bak, path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Shell.Error("Couldn't put the speed history back: " + ErrorHints.Explain(e) + $" The old measurements are in {bak}.");
                return false;
            }
            _host.Activity.Record("Speed history put back");
            LoadBenchmarks();
            return true;
        });
    }

    [RelayCommand] private void OpenSpeedHistory() { if (File.Exists(_speedTest.HistoryPath)) Shell.OpenFile(_speedTest.HistoryPath); else Shell.Info("No measurements yet."); }

    // ---- Settings advice from real usage ---------------------------------------------------
    /// <summary>
    /// Suggestions from this server's log (the largest request, requests at once), labelled as measured on this
    /// machine. Nothing is changed: the user edits the settings if they agree.
    /// </summary>
    [RelayCommand]
    private async Task SuggestSettingsAsync()
    {
        var file = LogFile;
        var (measure, load) = await Task.Run(() =>
        {
            var lines = FileTail.Read(file, 8 * 1024 * 1024).Split('\n')
                .Select(l => { l = l.TrimEnd('\r'); var i = l.LastIndexOf('\r'); return GufoLog.Parse(i >= 0 ? l[(i + 1)..] : l); })
                .ToList();
            return (SettingsAdvice.Measure(lines), GufoLog.LastLoad(lines));
        });
        var context = ServedContext ?? load?.Context ?? Profile.Context;
        var sessions = load?.Sessions ?? Profile.Sessions;
        var advice = SettingsAdvice.Advise(measure, context, sessions);
        Shell.Info($"Suggestions for {Profile.Name}, measured on this machine from Gufo's log" +
                   (measure.Since is null ? "" : $" (since {measure.Since})") + ":\n\n" +
                   string.Join("\n\n", advice.Select(a => "\u2022 " + a)) +
                   "\n\nNothing has been changed. Gufo's own recommendations for the model still apply; change the settings yourself if these fit how you use it.");
    }
}
