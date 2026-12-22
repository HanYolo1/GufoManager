using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>One power mode's row: its measured numbers, or "not measured yet".</summary>
public sealed record PowerModeRow(string Mode, string Speed, string Watts, string Temp, string Efficiency, string When, bool IsSuggested);

/// <summary>
/// 0.43.0, the Hardware page: the GPU now (temperature, power, clock, use, Windows' power mode) and the power-mode
/// comparison: the text server measured once in each mode, and which to use while a server is busy. It reads only;
/// the mode is switched by the user (Armoury Crate), never by Gufo Manager.
/// </summary>
public sealed partial class HardwareViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly Func<ServerViewModel> _text;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };

    [ObservableProperty] private string _gpuNow = "Reading the GPU...";
    [ObservableProperty] private string _gpuProblem = "";
    [ObservableProperty] private string _windowsPower = "";
    [ObservableProperty] private string _mode = "Performance";
    [ObservableProperty] private string _measureText = "";
    [ObservableProperty] private string _suggestion = "";
    [ObservableProperty] private string _modesFor = "";
    /// <summary>Review fix: why "Measure this mode" is greyed out (the text server isn't running), with a Start button.</summary>
    [ObservableProperty] private bool _needsServer;
    /// <summary>Review fix: the mode picked from Windows' power mode is a guess until the user picks one.</summary>
    [ObservableProperty] private string _modeNote = "";
    private bool _guessing;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(MeasureModeCommand))] private bool _measuring;

    public string[] Modes => PowerModes.Names;
    public ObservableCollection<PowerModeRow> Rows { get; } = new();
    /// <summary>0.59.0: the table shows once a mode has been measured (it was a column of "not measured").</summary>
    [ObservableProperty] private bool _hasResults;

    partial void OnModeChanged(string value) { if (!_guessing) ModeNote = ""; }

    /// <summary>Starts the text server, from the "Start the text server to measure" line.</summary>
    [RelayCommand]
    private void StartText() { if (_text().ToggleCommand.CanExecute(null)) _text().ToggleCommand.Execute(null); }

    public HardwareViewModel(AppHost host, Func<ServerViewModel> text)
    {
        _host = host; _text = text;
        _timer.Tick += (_, _) => ReadNow();
    }

    /// <summary>The page shows: read the GPU every 2 seconds until it's left.</summary>
    public void Shown(bool visible)
    {
        if (!visible) { _timer.Stop(); return; }
        ReadNow();
        _guessing = true; Mode = PowerModes.Guess(WindowsPower); _guessing = false;
        ModeNote = $"A guess from Windows' power mode ({WindowsPower}). Pick the mode Armoury Crate shows.";
        RefreshModes();
        _timer.Start();
    }

    private void ReadNow()
    {
        WindowsPower = PowerState.Current();
        MeasureModeCommand.NotifyCanExecuteChanged(); // the text server may have started or stopped
        NeedsServer = !Measuring && !(_text().State == ServerState.Running && _text().IsText && _text().ServedModel.Length > 0);
        var g = _host.Gpu.Value;
        if (g.Read() is not { } r)
        {
            GpuNow = "No GPU readings.";
            GpuProblem = g.Problem ?? "The AMD driver gave no readings.";
            return;
        }
        GpuProblem = "";
        var parts = new List<string>();
        if (r.Hottest is { } t) parts.Add($"{t:N0} °C");
        if (r.Watts is { } w) parts.Add($"{w:N0} W");
        if (r.ClockMhz is { } c) parts.Add($"{c:N0} MHz");
        if (r.Usage is { } u) parts.Add($"{u:N0}% busy");
        GpuNow = parts.Count > 0 ? string.Join("  ·  ", parts) : "The AMD driver gave no readings.";
    }

    private bool CanMeasure() => !Measuring && _text().State == ServerState.Running && _text().IsText && _text().ServedModel.Length > 0;

    /// <summary>Measures the text server's speed in the mode the user says the PC is in now, and keeps the result.</summary>
    [RelayCommand(CanExecute = nameof(CanMeasure))]
    private async Task MeasureModeAsync()
    {
        var text = _text();
        if (!Shell.Confirm($"Measure {text.Profile.DisplayName} in {Mode} mode?\n\nCheck that Armoury Crate (or Fn+F5) shows {Mode} first: Gufo Manager doesn't change the mode. " +
                           "It sends the speed test's short prompt 4 times (about 20 seconds); apps using the server meanwhile get slower answers.", "Measure power mode")) return;
        Measuring = true;
        try
        {
            var result = await text.MeasureForPowerModeAsync(s => MeasureText = s);
            if (result is null) return;
            try { _host.PowerModes.Save(new PowerModeResult(result.Time, Mode, result.Model, result.TokensPerSecond, result.GpuWatts, result.GpuTempC, result.Power)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                MeasureText = "Measured, but the result couldn't be saved: " + ErrorHints.Explain(e);
                return;
            }
            MeasureText = $"{Mode}: {result.TokensPerSecond:N1} tokens/s" + (HeatNote.Gpu(result) is { Length: > 0 } g ? $", {g}" : "") + ".";
            _host.NotifyIfAway("Power mode measured", MeasureText);
            RefreshModes();
        }
        finally { Measuring = false; }
    }

    /// <summary>0.64.0: stops "Measure this mode"; nothing is saved.</summary>
    [RelayCommand] private void CancelMeasureMode() => _text().MeasureCancelCommand.Execute(null);

    private void RefreshModes()
    {
        var text = _text();
        var model = text.ServedModel.Length > 0 ? text.ServedModel : text.Profile.Model;
        var latest = PowerModes.Latest(_host.PowerModes.Load(), model);
        ModesFor = latest.Count > 0 ? $"Measured with {text.Profile.DisplayName} ({model})." : $"Measures {text.Profile.DisplayName} ({model}).";
        var suggest = PowerModes.Suggest(latest);
        HasResults = latest.Count > 0;
        Rows.Clear();
        foreach (var name in PowerModes.Names)
        {
            var r = latest.FirstOrDefault(x => x.Mode == name);
            Rows.Add(r is null
                ? new PowerModeRow(name, "not measured", "", "", "", "", false)
                : new PowerModeRow(name, $"{r.TokensPerSecond:N1} tokens/s", r.Watts is { } w ? $"{w:N0} W" : "", r.TempC is { } t ? $"{t:N0} °C" : "",
                    r.PerWatt is { } e ? $"{e:N2} tokens/s per W" : "", r.Time.ToString("d MMM", System.Globalization.CultureInfo.CurrentCulture), suggest?.Mode == name));
        }
        Suggestion = suggest is { } s ? "While a server is busy: " + s.Why
            : latest.Count == 1 ? "Measure one more mode to compare them."
            : "Measure two or more modes to get a suggestion.";
    }
}
