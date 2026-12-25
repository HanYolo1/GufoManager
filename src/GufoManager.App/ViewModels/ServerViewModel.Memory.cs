using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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

    private (string Path, DateTime Stamp, GgufInfo? Info)? _header;

    /// <summary>What this server needs with its settings, for the question before a start (null: not worked out).</summary>
    public MemoryEstimate? CalcEstimate { get; private set; }

    /// <summary>The model file's header (cached while the file is unchanged); null when there's no readable file.</summary>
    private GgufInfo? ModelHeader()
    {
        try
        {
            var dir = _host.Settings.ModelsDir;
            var path = ServerArgs.IsGgufPath(Profile.Model) ? Profile.Model : InstalledManifest.Load(dir)?.WeightsPath(dir, Profile.Model);
            if (path is null || !File.Exists(path)) return null;
            var stamp = File.GetLastWriteTimeUtc(path);
            if (_header is { } h && h.Path == path && h.Stamp == stamp) return h.Info;
            GgufInfo? info = null;
            try { info = GgufHeader.Read(path); } catch (InvalidDataException) { }
            _header = (path, stamp, info);
            return info;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>Works out the line and the table again (after a settings change, or new GPU numbers).</summary>
    public void RefreshMemoryCalc()
    {
        CalcEstimate = null;
        if (!IsGufoText || _loading) { MemoryCalcText = ""; return; }
        // 0.60.2: Gufo streams this model's experts from the SSD into whatever GPU memory is free: nothing to calculate.
        if (_host.ModelStreams?.Invoke(Profile.Model) == true)
        {
            MemoryCalcText = "When this model doesn't fit in the free memory, Gufo streams it from the SSD: its dense part stays in " +
                             "memory, and the experts fill what's free as a cache, so it runs, more slowly. Its memory isn't calculated here.";
            MemoryTable.Clear();
            return;
        }
        var g = ModelHeader();
        if (g is null || ContextMemory.BytesPerToken(g) is not { } perToken)
        {
            MemoryCalcText = ""; MemoryTable.Clear();
            return;
        }
        var s = _host.Settings;
        var key = Profile.Model.Trim();
        long? measured = s.MeasuredGpuBytes.TryGetValue(key, out var m) && m > 0 ? m : null;
        var measuredShape = s.MeasuredGpuShapes.TryGetValue(key, out var k) ? MemoryShape.Parse(k) : null;
        // A run measured before 0.56.0 has no shape saved: then it ran with this server's settings, or near them.
        bool assumed = measured is not null && measuredShape is null;
        if (assumed) measuredShape = new MemoryShape(ContextMemory.EffectiveContext(Profile.Context, g.ContextLength), Profile.Sessions);
        if (measuredShape is { } ms) measuredShape = ms with { Context = ContextMemory.EffectiveContext(ms.Context, g.ContextLength) };
        var fileBytes = _host.ModelFileBytes?.Invoke(key);
        if (ContextMemory.BaseBytes(measured, measuredShape, perToken, fileBytes) is not { } baseBytes)
        {
            MemoryCalcText = ""; MemoryTable.Clear();
            return;
        }

        var shape = new MemoryShape(ContextMemory.EffectiveContext(Profile.Context, g.ContextLength), Profile.Sessions);
        long need = ContextMemory.Estimate(baseBytes, perToken, shape);
        long cache = perToken * shape.Tokens;
        CalcEstimate = new MemoryEstimate(need, measured is not null, measured is null
            ? "its model files plus the cache for its context and sessions"
            : "measured on this PC when it last ran, adjusted for its context and sessions");

        // Room: the warning line, less what everything else uses now (this server's own use is freed by a restart).
        var plan = _host.GpuMemory;
        long own = Pid is { } pid ? _host.GpuBytesOf(pid) : 0;
        long? room = plan is { Total: > 0 } p ? (long)(p.Total * p.WarnPercent / 100.0) - Math.Max(0, Math.Max(p.Used, p.ServersBytes) - own) : null;
        string RoomText(long bytes) => room is not { } r ? ""
            : bytes <= r ? $"fits under your {plan!.WarnPercent}% warning"
            : $"goes past your {plan!.WarnPercent}% warning, with what else uses the GPU now";

        var source = measured is null
            ? "a rough estimate: the model part is its file size, which can be more than it keeps in GPU memory. It's measured after its first run here."
            : assumed ? "The model part comes from its last run here; the context part from the model file."
            : $"The model part comes from its last run here (at {ContextMemory.ContextLabel(measuredShape!.Value.Context)} × {measuredShape.Value.SessionsOrDefault}); the context part from the model file.";
        var sessions = shape.SessionsOrDefault;
        MemoryCalcText = $"With these settings it needs {(measured is null ? "roughly" : "about")} {MemoryPlan.Gb(need)} of GPU memory: "
                         + $"the model {MemoryPlan.Gb(baseBytes)}, plus {MemoryPlan.Gb(cache)} for "
                         + $"{ContextMemory.ContextLabel(shape.Context)} of context × {sessions} session{(sessions == 1 ? "" : "s")}"
                         + (room is null ? "." : $". That {RoomText(need)}.");
        MemoryCalcOver = room is { } rr && need > rr;
        MemoryCalcTip = $"{source} Each token of context takes {perToken:N0} bytes per session (from the model file's header).";

        if (!MemoryTableOpen) return;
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
}
