using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;
/// <summary>The GPU memory planner on the Server page, and the check before a start.</summary>
public sealed partial class MainViewModel
{
    // ---- GPU memory planner (Server page) and the check before a start
    /// <summary>The bar's coloured parts: one per Gufo server using GPU memory, then other programs.</summary>
    public System.Collections.ObjectModel.ObservableCollection<MemorySegment> MemorySegments { get; } = new();
    [ObservableProperty] private bool _hasMemory;
    /// <summary>"GPU memory 42.5 of 115.7 GB (37%)".</summary>
    [ObservableProperty] private string _memoryText = "";
    /// <summary>The free part and the warning ("73.2 GB free  ·  warning at 90%"), or why there's no bar.</summary>
    [ObservableProperty] private string _memoryNote = "";
    [ObservableProperty] private double _memoryWarnFraction = 0.9;
    private MemoryPlan? _memory;
    private DateTime _memoryAt;

    private static readonly System.Windows.Media.Brush[] ServerFills = new[] { "#3B82F6", "#8B5CF6", "#14B8A6", "#F59E0B", "#EC4899", "#22C55E" }
        .Select(c => { var b = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(c)); b.Freeze(); return (System.Windows.Media.Brush)b; }).ToArray();
    private static readonly System.Windows.Media.Brush OtherFill = Frozen("#9CA3AF");
    private static System.Windows.Media.Brush Frozen(string c) { var b = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }

    /// <summary>
    /// 0.36.0: when Gufo's log hasn't told the GPU's size yet (no Gufo server has loaded a model on this PC), a
    /// registered llama.cpp engine can: "llama-server --list-devices" lists each GPU with its memory. It's asked
    /// once, in the background; without it the bar and the check before starting a server can't work.
    /// </summary>
    private async Task LearnGpuSizeFromEnginesAsync()
    {
        var s = _host.Settings;
        if (s.GpuTotalBytes > 0) return;
        foreach (var e in s.Engines.Where(e => e.Preset == "llama.cpp" && Core.Servers.Engines.Problem(e) is null).ToList())
        {
            try
            {
                var output = await Task.Run(() =>
                {
                    using var proc = new System.Diagnostics.Process
                    {
                        StartInfo = new System.Diagnostics.ProcessStartInfo(e.Exe, "--list-devices")
                        {
                            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                            WorkingDirectory = Path.GetDirectoryName(e.Exe)!,
                        },
                    };
                    proc.Start();
                    var err = proc.StandardError.ReadToEndAsync();
                    var outText = proc.StandardOutput.ReadToEndAsync();
                    if (!proc.WaitForExit(20000)) { try { proc.Kill(); } catch (InvalidOperationException) { } return ""; }
                    return outText.Result + "\n" + err.Result;
                });
                if (Core.Servers.Engines.DeviceTotalBytes(output) is { } total && s.GpuTotalBytes <= 0)
                {
                    s.GpuTotalBytes = total;
                    _host.Save();
                    _host.Activity.Record($"GPU memory: {MemoryPlan.Gb(total)}, as {e.Name} lists it");
                    return;
                }
            }
            catch (Exception x) when (x is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { }
        }
    }

    /// <summary>0.39.0: other programs using the GPU now ("Also using the GPU: ..."), empty when there are none worth naming.</summary>
    [ObservableProperty] private string _otherGpuText = "";

    /// <summary>
    /// 0.39.0: names the other programs keeping the GPU busy or holding much of its memory, since every GPU user
    /// shares its memory bandwidth and the servers then answer more slowly. The servers' own processes are left out.
    /// </summary>
    private async Task ApplyOtherGpuUsersAsync(Dictionary<int, double> use, Dictionary<int, long> memory)
    {
        var exclude = new HashSet<int> { Environment.ProcessId };
        if (TextServer.Pid is { } tp) exclude.Add(tp);
        foreach (var r in OtherServers.Rows.ToList()) if (r.Pid is { } p) exclude.Add(p);
        var others = await Task.Run(() => GpuUse.Others(use, memory, exclude, ProgramName));
        OtherGpuText = GpuUse.Describe(others);
    }

    /// <summary>A process's name for people: its file description ("Firefox"), else its process name.</summary>
    private static string? ProgramName(int pid)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            string? desc = null;
            try { desc = p.MainModule?.FileVersionInfo.FileDescription; }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
            return string.IsNullOrWhiteSpace(desc) ? p.ProcessName : desc.Trim();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    private void ApplyMemory(long? used, Dictionary<int, long> byPid)
    {
        _lastGpu = byPid;
        _memoryAt = DateTime.Now;
        var s = _host.Settings;
        var servers = new List<(MemoryUse Use, ServerProfile? Profile, bool Running, int Pid)>();
        // 0.59.2: when Windows reports less GPU memory than the text server's own log says it took, the Windows
        // reading is wrong (it showed 0.0 GB beside a card saying 31 GB): use the log's figure, for the text server.
        var logged = TextServer.LogGpuBytes;
        if (TextServer.Pid is { } tp && (byPid.TryGetValue(tp, out var tb) | logged is not null))
            servers.Add((new MemoryUse("Text server", Math.Max(tb, logged ?? 0)), TextServer.Profile, TextServer.State == ServerState.Running, tp));
        if (used is { } u0 && logged is { } lg && lg > u0) used = lg;
        foreach (var r in OtherServers.Rows.ToList())
            if (r.Pid is { } pid && byPid.TryGetValue(pid, out var b))
                servers.Add((new MemoryUse($"{r.KindTitle} ({r.Port})", b), r.Profile, r.IsRunning, pid));
        RecordMeasured(servers.Where(x => x.Profile is not null && x.Running).Select(x => (x.Profile!, x.Use.Bytes, x.Pid)));

        if (used is null || s.GpuTotalBytes <= 0)
        {
            _memory = null; HasMemory = false; MemorySegments.Clear();
            MemoryNote = used is null ? "" : "GPU memory shows here after a server's first start.";
            _host.SetGpuMemory(null, byPid);
            return;
        }
        var plan = _memory = new MemoryPlan(s.GpuTotalBytes, used.Value, servers.Select(x => x.Use), s.GpuWarnPercent);
        ShowMemory();
        HasMemory = true;
        _host.SetGpuMemory(plan, byPid);
    }

    /// <summary>Ideas: the Ready to run row the pointer (or keyboard focus) is on: the bar shows what running it would add.</summary>
    private ReadyRow? _memoryPreview;
    public void PreviewMemory(ReadyRow? row, bool on)
    {
        if (on) _memoryPreview = row;
        else if (_memoryPreview == row) _memoryPreview = null;
        else return;
        if (_memory is not null) ShowMemory();
    }

    /// <summary>Fills the bar's parts, its legend and its note from the last reading (and the preview, if any).</summary>
    private void ShowMemory()
    {
        if (_memory is not { } plan) return;
        MemorySegments.Clear();
        int i = 0;
        foreach (var u in plan.Servers)
            MemorySegments.Add(new MemorySegment($"{u.Name}  {MemoryPlan.Gb(u.Bytes)}", plan.Fraction(u.Bytes), GufoManager.App.Services.Accessible.Series(ServerFills[i % ServerFills.Length], i++)));
        if (plan.Other >= 100_000_000)
            MemorySegments.Add(new MemorySegment($"Other programs  {MemoryPlan.Gb(plan.Other)}", plan.Fraction(plan.Other), GufoManager.App.Services.Accessible.IsOn ? System.Windows.SystemColors.GrayTextBrush : OtherFill));
        MemoryText = plan.Summary;
        MemoryWarnFraction = plan.WarnFraction;
        string? preview = null;
        if (_memoryPreview is { } row && ReadyRows.Contains(row) && EstimateBytes(row.SelectedSetup) is { } est and > 0)
        {
            preview = plan.PreviewLine(row.Name, est);
            if (plan.PreviewFraction(est) > 0)
                MemorySegments.Add(new MemorySegment($"If you run {row.Name}  about {MemoryPlan.Gb(est)}", plan.PreviewFraction(est), PreviewFill, IsPreview: true));
        }
        MemoryNote = preview ?? ($"{MemoryPlan.Gb(plan.Free)} free  ·  " + (plan.OverWarning
            ? $"past your {plan.WarnPercent}% warning: starting another server may fail or slow Windows down"
            : $"Gufo Manager asks before a start would pass {plan.WarnPercent}% (Settings)"));
    }
    private static readonly System.Windows.Media.Brush PreviewFill = Frozen("#663B82F6");

    /// <summary>
    /// Remembers what each model used when it last ran here, for the check before a start. Kept apart from
    /// Gufo's own numbers; saved only when it moves by more than 5%.
    /// </summary>
    private void RecordMeasured(IEnumerable<(ServerProfile Profile, long Bytes, int Pid)> running)
    {
        var m = _host.Settings.MeasuredGpuBytes;
        var shapes = _host.Settings.MeasuredGpuShapes;
        bool changed = false;
        foreach (var (p, bytes, pid) in running)
        {
            var key = p.Model.Trim();
            if (key.Length == 0 || bytes < 50_000_000) continue;
            // 0.56.0: the context and sessions it runs with, from its command line (not the form, which may have
            // changed since the start), so the context calculator can tell the model's part from the cache's.
            var cmd = _lastProcs.FirstOrDefault(x => x.Pid == pid)?.CommandLine;
            var shape = cmd is { Length: > 0 } ? Core.Servers.ServerArgs.Shape(cmd).Key : null;
            bool sameShape = shape is null || (shapes.TryGetValue(key, out var oldShape) && oldShape == shape);
            if (sameShape && m.TryGetValue(key, out var old) && Math.Abs(old - bytes) <= old * 0.05) continue;
            m[key] = bytes;
            if (shape is not null) shapes[key] = shape;
            changed = true;
        }
        if (changed) _host.Save();
    }

    /// <summary>Before a start by hand: asks when it would take GPU memory past the warning.</summary>
    private bool ConfirmStart(ServerProfile p)
    {
        if (_host.Settings.GpuTotalBytes <= 0) return true;
        if (_memory is null || Clock.Due(_memoryAt, DateTime.Now, TimeSpan.FromSeconds(15)))
            ApplyMemory(GpuMemory.AdapterUsed(), GpuMemory.ByProcess());
        if (_memory is not { } plan) return true;
        // 0.36.0: another engine's model is a file or folder of GGUF files; its size is the estimate until it ran here.
        var files = p.IsOtherEngine ? Core.Servers.Engines.ModelBytes(p.Model) is > 0 and var b ? b : (long?)null : Models.FileBytes(p.Model);
        var estimate = MemoryPlan.Estimate(p.Model, _host.Settings.MeasuredGpuBytes, files, !p.IsOtherEngine && Models.Streams(p.Model));
        // 0.56.0: the text server's estimate follows its context and sessions (the context calculator).
        if (p == TextServer.Profile && TextServer.CalcEstimate is { } calc) estimate = calc;
        else if (SelectedServer.Profile == p && SelectedServer.CalcEstimate is { } sel) estimate = sel;
        var what = p == TextServer.Profile ? $"the text server ({TextServer.ModelName})" : $"the {p.Kind.DisplayName()} server ({p.Model})";
        var question = plan.StartWarning(what, estimate);
        return question is null || Shell.ConfirmRisky(question, "Start server: GPU memory");
    }
}
