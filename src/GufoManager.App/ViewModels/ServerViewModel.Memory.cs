using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Models;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>One choice in the context table: its estimate, and whether it fits beside what else uses the GPU.</summary>
public sealed record MemoryCell(long Context, int Sessions, string Text, bool Fits, bool Current, string Tip);

/// <summary>A row of the context table: one context, a cell per session count.</summary>
public sealed record MemoryRow(string Label, IReadOnlyList<MemoryCell> Cells);

/// <summary>
/// 0.56.0, the context calculator: under Context and Sessions, what this text server needs in GPU memory with those
/// settings, and a table to compare other contexts and session counts (a click on one sets it).
/// </summary>
public sealed partial class ServerViewModel
{
    [ObservableProperty] private string _memoryCalcText = "";
    [ObservableProperty] private string _memoryCalcTip = "";
    [ObservableProperty] private bool _memoryCalcOver;
    [ObservableProperty] private bool _memoryTableOpen;
    public ObservableCollection<MemoryRow> MemoryTable { get; } = new();
    public ObservableCollection<string> MemoryTableSessions { get; } = new();
    public bool ShowMemoryCalc => IsGufoText && MemoryCalcText.Length > 0;
    partial void OnMemoryCalcTextChanged(string value) => OnPropertyChanged(nameof(ShowMemoryCalc));
    partial void OnMemoryTableOpenChanged(bool value) { OnPropertyChanged(nameof(MemoryTableButtonText)); if (value) RefreshMemoryCalc(); }
    public string MemoryTableButtonText => MemoryTableOpen ? "Hide the comparison" : "Compare contexts";

    /// <summary>What this server needs with its settings, for the question before a start (null: not worked out).</summary>
    public MemoryEstimate? CalcEstimate { get; private set; }

    /// <summary>Works out the line and the table again (after a settings change, or new GPU numbers).</summary>
    public void RefreshMemoryCalc()
    {
        // The same as before stays as it is: this runs with every GPU reading.
        var r = CalcMemory();
        if (r is null || Recommended is null || !r.Lines.SequenceEqual(Recommended.Lines) || (r.Context, r.Sessions, r.SpeedUp) != (Recommended.Context, Recommended.Sessions, Recommended.SpeedUp))
            Recommended = r;
    }

    /// <summary>For the desktop and other programs, which use some GPU memory too.</summary>
    private const long SpareBytes = 3L << 30;

    private RecommendedSettings? CalcMemory()
    {
        CalcEstimate = null;
        if (!IsGufoText || _loading) { MemoryCalcText = ""; return null; }
        // 0.60.2: Gufo streams this model's experts from the SSD into whatever GPU memory is free: nothing to calculate.
        if (_host.ModelStreams?.Invoke(Profile.Model) == true)
        {
            MemoryCalcText = "When this model doesn't fit in the free memory, Gufo streams it from the SSD: its dense part stays in " +
                             "memory, and the experts fill what's free as a cache, so it runs, more slowly. Its memory isn't calculated here.";
            MemoryTable.Clear();
            return null;
        }
        var s = _host.Settings;
        var key = Profile.Model.Trim();
        var g = ModelHeaders.For(Profile.Model, s.ModelsDir);
        var calc = ContextMemory.Need(g, Profile.Context, Profile.Sessions, s.MeasuredGpuBytes.TryGetValue(key, out var m) ? m : null,
            s.MeasuredGpuShapes.TryGetValue(key, out var k) ? MemoryShape.Parse(k) : null, _host.ModelFileBytes?.Invoke(key));
        if (g is null || calc is null)
        {
            MemoryCalcText = ""; MemoryTable.Clear();
            return null;
        }
        var (shape, baseBytes, perToken, measured, assumed, measuredShape) = calc;
        long need = calc.Bytes, cache = calc.CacheBytes;
        CalcEstimate = calc.Estimate;

        // Room: the warning line, less what everything else uses now (this server's own use is freed by a restart).
        var plan = _host.GpuMemory;
        long own = Pid is { } pid ? _host.GpuBytesOf(pid) : 0;
        long? room = plan is { Total: > 0 } p ? (long)(p.Total * p.WarnPercent / 100.0) - Math.Max(0, Math.Max(p.Used, p.ServersBytes) - own) : null;
        // With nothing measured the estimate is too rough to recommend from.
        // Recommended for whenever it runs, not for this minute: beside its groups' other models, with some room to spare.
        long? always = plan is { Total: > 0 } t ? (long)(t.Total * t.WarnPercent / 100.0) - (_host.BesideBytes?.Invoke(Profile) ?? 0) - SpareBytes : null;
        var recommended = !measured ? null : RecommendedSettings.For(Profile, g.ContextLength, (c, n) => ContextMemory.Estimate(baseBytes, perToken, new MemoryShape(c, n)), always, SpeedsHere());
        string RoomText(long bytes) => room is not { } r ? ""
            : bytes <= r ? $"fits under your {plan!.WarnPercent}% warning"
            : $"goes past your {plan!.WarnPercent}% warning, with what else uses the GPU now";

        var source = !measured
            ? "a rough estimate: the model part is its file size, which can be more than it keeps in GPU memory. It's measured after its first run here."
            : assumed ? "The model part comes from its last run here; the context part from the model file."
            : $"The model part comes from its last run here (at {ContextMemory.ContextLabel(measuredShape!.Value.Context)} × {measuredShape.Value.SessionsOrDefault}); the context part from the model file.";
        var sessions = shape.SessionsOrDefault;
        MemoryCalcText = $"With these settings it needs {(!measured ? "roughly" : "about")} {MemoryPlan.Gb(need)} of GPU memory: "
                         + $"the model {MemoryPlan.Gb(baseBytes)}, plus {MemoryPlan.Gb(cache)} for "
                         + $"{ContextMemory.ContextLabel(shape.Context)} of context × {sessions} session{(sessions == 1 ? "" : "s")}"
                         + (room is null ? "." : $". That {RoomText(need)}.");
        MemoryCalcOver = room is { } rr && need > rr;
        MemoryCalcTip = $"{source} Each token of context takes {perToken:N0} bytes per session (from the model file's header).";

        if (!MemoryTableOpen) return recommended;
        var sessionCols = new List<int> { 1, 2, 4 };
        if (!sessionCols.Contains(sessions)) { sessionCols.Add(sessions); sessionCols.Sort(); }
        MemoryTableSessions.Clear();
        foreach (var c in sessionCols) MemoryTableSessions.Add(c == 1 ? "1 session" : $"{c} sessions");
        MemoryTable.Clear();
        foreach (var ctx in ContextMemory.TableContexts(g.ContextLength, shape.Context))
        {
            var cells = sessionCols.Select(n =>
            {
                long b = ContextMemory.Estimate(baseBytes, perToken, new MemoryShape(ctx, n));
                bool fits = room is not { } r || b <= r;
                bool current = ctx == shape.Context && n == sessions;
                return new MemoryCell(ctx, n, MemoryPlan.Gb(b), fits, current,
                    $"{ContextMemory.ContextLabel(ctx)} context, {n} session{(n == 1 ? "" : "s")}: about {MemoryPlan.Gb(b)}" + (room is null ? "" : $", {RoomText(b)}")
                    + (current ? ". This server's settings." : ". Click to use these settings (applies at the next restart)."));
            }).ToList();
            MemoryTable.Add(new MemoryRow(ContextMemory.ContextLabel(ctx) + (ctx == g.ContextLength ? " (model's own)" : ""), cells));
        }
        return recommended;
    }

    /// <summary>A click in the table: sets the context and sessions (saved and logged like typing them).</summary>
    [RelayCommand]
    private void UseMemoryCell(MemoryCell? cell)
    {
        if (cell is null || cell.Current) return;
        var preset = ContextChoices.FirstOrDefault(c => c.Tokens == cell.Context);
        if (preset is not null) SelectedContext = preset;
        else { SelectedContext = CustomContext; ContextText = cell.Context.ToString(CultureInfo.CurrentCulture); }
        SessionsText = cell.Sessions == MemoryShape.DefaultSessions && Profile.Sessions == 0 ? "" : cell.Sessions.ToString(CultureInfo.CurrentCulture);
        RefreshMemoryCalc();
    }

    [RelayCommand] private void ToggleMemoryTable() => MemoryTableOpen = !MemoryTableOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecommendedDiffers), nameof(HasRecommended), nameof(RecommendedTitle))]
    private RecommendedSettings? _recommended;
    public bool HasRecommended => Recommended is { Lines.Count: > 0 };
    public bool RecommendedDiffers => Recommended?.Differs == true;
    public string RecommendedTitle => RecommendedDiffers ? "Recommended for this PC" : "These are the recommended settings for this PC";

    private (DateTime Stamp, List<SpeedResult> Of) _speeds;

    /// <summary>This model's measured speeds; the file is read again only when it changed (this runs with every GPU reading).</summary>
    private IEnumerable<SpeedResult> SpeedsHere()
    {
        DateTime stamp;
        try { stamp = File.GetLastWriteTimeUtc(_speedTest.HistoryPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<SpeedResult>(); }
        if (_speeds.Of is null || _speeds.Stamp != stamp) _speeds = (stamp, _speedTest.History());
        var names = new[] { Profile.Model.Trim(), Profile.LastServedModel, ServedModel }.Where(n => n.Length > 0).ToList();
        return _speeds.Of.Where(s => names.Contains(s.Model, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Takes one recommended setting (the context with the sessions it was worked out for); Undo puts back what was set.</summary>
    [RelayCommand]
    private void UseRecommended(RecommendedLine? line)
    {
        if (line is not { Differs: true } || Recommended is not { } r || !r.Lines.Contains(line)) return;
        var (context, sessions, mtp) = (Profile.Context, Profile.Sessions, Profile.Mtp);
        void Show() { _host.Save(); LoadFromProfile(); UpdatePendingRestart(); RefreshMemoryCalc(); }
        if (line.Name == "Speed-up") Profile.Mtp = r.SpeedUp;
        else { Profile.Context = r.Context; Profile.Sessions = r.Sessions; }
        Show();
        var what = $"{line.Name.ToLowerInvariant()} {line.Value}";
        _host.Activity.Record($"{Name}: recommended {what}" + (IsRunning ? "; the next start uses it" : ""));
        UndoBar.Instance.Offer($"{Name}: {what}.", () =>
        {
            if (line.Name == "Speed-up") Profile.Mtp = mtp;
            else { Profile.Context = context; Profile.Sessions = sessions; }
            Show();
            _host.Activity.Record($"{Name}: undid the recommended {line.Name.ToLowerInvariant()}");
        });
    }
}
