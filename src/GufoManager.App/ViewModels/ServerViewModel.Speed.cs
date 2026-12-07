using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;
/// <summary>A server card's speed measurement and its chart of saved measurements.</summary>
public sealed partial class ServerViewModel
{
    // ---- Speed measurement ------------------------------------------------------------
    private SpeedTest _speedTest => _host.Speed;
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

    /// <summary>The last saved measurement for this model, and the one before it to compare.</summary>
    private void ShowLastSpeed()
    {
        var all = _speedTest.History();
        RefreshSpeedChart(all);
        var h = all.Where(r => r.Model == ServedModel || r.Model == Profile.Model).ToList();
        if (h.Count == 0) { SpeedText = ""; return; }
        var last = h[^1];
        SpeedText = $"Last measured {Format.When(last.Time)}: {last.Describe()}" +
            (h.Count > 1 ? $". Before that: {h[^2].Describe()}" : "") + ".";
    }

    private bool CanMeasure() => !Busy && !Measuring && State == ServerState.Running && IsText && ServedModel.Length > 0;

    [RelayCommand(CanExecute = nameof(CanMeasure))]
    private async Task MeasureSpeedAsync()
    {
        if (!Shell.Confirm("Measure generation speed?\n\nGufo Manager sends the same short coding prompt 4 times (about 20 seconds). " +
            "Apps using the server meanwhile get slower answers. The result is saved to the speed history.", "Measure speed")) return;
        await MeasureAsync("Measuring: ");
    }

    /// <summary>
    /// The speed check after a Gufo update: the same measurement without asking (the setting "Check the text server's
    /// speed after a Gufo update" is the consent). Null when the server can't be measured now or the run failed.
    /// </summary>
    public Task<SpeedResult?> MeasureAfterUpdateAsync() =>
        CanMeasure() ? MeasureAsync("Speed check after the Gufo update: ") : Task.FromResult<SpeedResult?>(null);

    private async Task<SpeedResult?> MeasureAsync(string label)
    {
        Measuring = true;
        MeasureSpeedCommand.NotifyCanExecuteChanged();
        try
        {
            var version = (await _host.Cli.GetVersionAsync())?.Version;
            var progress = new Progress<string>(s => SpeedText = label + s);
            _host.Usage.OwnBusy(Profile.Port);
            SpeedResult result;
            try { result = await _speedTest.RunAsync(BaseUrl, ServedModel, RunningDraftName(), version, ServedContext ?? Profile.Context, Profile.Sessions, progress); }
            finally { _host.Usage.OwnDone(Profile.Port); }
            ShowLastSpeed();
            return result;
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or IOException or System.Text.Json.JsonException)
        {
            SpeedText = "Couldn't measure: " + e.Message;
            return null;
        }
        finally { Measuring = false; MeasureSpeedCommand.NotifyCanExecuteChanged(); }
    }

    [RelayCommand] private void OpenSpeedHistory() { if (File.Exists(_speedTest.HistoryPath)) Shell.OpenFile(_speedTest.HistoryPath); else Shell.Info("No measurements yet."); }

    // ---- Speed chart: the saved measurements of one model as bars ------------------------
    public ObservableCollection<string> SpeedModels { get; } = new();
    public ObservableCollection<SpeedBar> SpeedBars { get; } = new();
    [ObservableProperty] private string? _speedModel;
    public bool HasSpeedBars => SpeedBars.Count > 0;
    partial void OnSpeedModelChanged(string? value) => FillSpeedBars(_speedTest.History());

    private void RefreshSpeedChart(IReadOnlyList<SpeedResult> all)
    {
        var models = SpeedChart.Models(all);
        var keep = SpeedModel;
        SpeedModels.Clear();
        foreach (var m in models) SpeedModels.Add(m);
        var pick = keep is not null && models.Contains(keep) ? keep
            : models.FirstOrDefault(m => m == ServedModel) ?? models.FirstOrDefault(m => m == Profile.Model) ?? models.FirstOrDefault();
        if (pick == SpeedModel) FillSpeedBars(all); else SpeedModel = pick;
    }

    private void FillSpeedBars(IReadOnlyList<SpeedResult> all)
    {
        SpeedBars.Clear();
        if (SpeedModel is { } m) foreach (var b in SpeedChart.Bars(all, m)) SpeedBars.Add(b);
        OnPropertyChanged(nameof(HasSpeedBars));
    }

    /// <summary>Fills the chart when the Speed page opens.</summary>
    public void LoadSpeedChart() => ShowLastSpeed();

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
