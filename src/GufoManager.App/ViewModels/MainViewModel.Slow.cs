using CommunityToolkit.Mvvm.Input;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>0.50.0: "Why is it slow?" for a text server: reads everything once, explains, changes nothing.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Shows the report (set by the app): the server's name, the report, a way to check again and to open a page.</summary>
    public Action<string, SlowReport, Func<Task<SlowReport>>, Action<string>> ShowSlow { get; set; } = (_, _, _, _) => { };

    [RelayCommand]
    private async Task WhySlowAsync(object? card)
    {
        var server = card as ServerViewModel ?? (SelectedServer is { IsText: true } s ? s : TextServer);
        var report = await SlowReportAsync(server);
        ShowSlow(server.Name, report, () => SlowReportAsync(server), OpenSlowPage);
    }

    private void OpenSlowPage(string page)
    {
        if (page == "Hardware") { SelectedTab = Pages.Hardware; return; }
        SelectedTab = Pages.Server;
        if (page == "Server") { ServerPage = ServerPage.Overview; }
    }

    private async Task<SlowReport> SlowReportAsync(ServerViewModel server)
    {
        var s = _host.Settings;
        var (gpu, power, use, memory, driver, dedicated) = await Task.Run(() =>
            (_host.Gpu.Value.Read(), PowerState.Current(), GpuUse.ByProcess(), GpuMemory.ByProcess(), GpuDriver.Current(), MemorySplit.ReadDedicated()));
        var exclude = new HashSet<int> { Environment.ProcessId };
        if (TextServer.Pid is { } tp) exclude.Add(tp);
        foreach (var r in OtherServers.Rows.ToList()) if (r.Pid is { } p) exclude.Add(p);
        foreach (var x in _extraServers.Values) if (x.Pid is { } p) exclude.Add(p);
        var others = await Task.Run(() => GpuUse.Others(use, memory, exclude, ProgramName));
        var (share, busy, speedNote, measuredDriver, measuredAt) = server.SlowParts();
        // A server started outside Gufo Manager that answers on this port runs, too (it isn't "not running").
        bool elsewhere = server.State == ServerState.External && server.ServedModel.Length > 0;
        var facts = new SlowFacts(
            server.Name, server.State == ServerState.Running || elsewhere, gpu, power, others,
            server.Pid is { } pid && memory.TryGetValue(pid, out var b) ? b : null,
            dedicated ?? (s.GpuTotalBytes > 0 ? s.GpuTotalBytes : null),
            _memory?.OverWarning == true, share,
            server.MtpAvailable && server.Profile.Mtp == false,
            speedNote, driver, busy, server.Profile.Sessions, measuredDriver,
            measuredAt?.ToString("d MMM", System.Globalization.CultureInfo.CurrentCulture), elsewhere);
        return SlowCheck.Explain(facts);
    }
}
