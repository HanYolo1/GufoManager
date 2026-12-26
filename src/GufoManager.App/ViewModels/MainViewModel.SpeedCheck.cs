using GufoManager.Core.Servers;
using GufoManager.Core.Updates;

namespace GufoManager.App.ViewModels;

/// <summary>The speed check after a Gufo update: a clear slowdown is shown on Settings > Updates with the offer to roll back.</summary>
public sealed partial class MainViewModel
{
    private async Task CheckSpeedAfterUpdateAsync(BackupInfo previous)
    {
        if (!_host.Settings.CheckSpeedAfterGufoUpdate) return;
        var version = (await _host.Cli.GetVersionAsync())?.Version;
        var s = TextServer;
        // The update starts the servers that ran again; the text server gets up to 5 minutes to load its model.
        for (int i = 0; i < 150 && !(s.State == ServerState.Running && s.ServedModel.Length > 0); i++)
        {
            if (i >= 5 && s.State == ServerState.Stopped) return;   // it wasn't running
            await Task.Delay(2000);
        }
        if (s.State != ServerState.Running || s.ServedModel.Length == 0) return;
        if (!SpeedRegression.HasEarlier(_host.Speed.History(), s.ServedModel, version)) return;   // nothing to compare with
        if (await s.MeasureAfterUpdateAsync() is not { } result) return;
        if (SpeedRegression.Check(_host.Speed.History(), result) is not { } drop) return;
        var text = SpeedRegression.Describe(drop);
        Updates.ShowSpeedDrop(text, previous);
        _host.RaiseNotify("Slower after the Gufo update", text + " The Settings > Updates offers to go back to Gufo " + previous.Version + ".", problem: true, page: Pages.Updates);
    }

    /// <summary>
    /// 0.38.0: at start, notices an AMD driver update (Windows replaces the driver while Gufo Manager isn't running,
    /// or asks for a restart). It's recorded in Activity; when the text server runs within a few minutes and was
    /// measured on this Gufo with the previous driver, it's measured again and a clear slowdown is reported with the
    /// old numbers. Gufo Manager can't put the old driver back; AMD's site has it.
    /// </summary>
    private async Task CheckDriverChangeAsync()
    {
        var s = _host.Settings;
        var now = await Task.Run(Core.Util.GpuDriver.Current);
        if (now is null || now == s.LastGpuDriver) return;
        var before = s.LastGpuDriver;
        s.LastGpuDriver = now;
        _host.Save();
        if (before is null) return;   // first time: nothing to compare with
        _host.Activity.Record($"AMD driver changed: {before} → {now}");
        if (!s.CheckSpeedAfterGufoUpdate) return;
        var version = (await _host.Cli.GetVersionAsync())?.Version;
        var t = TextServer;
        for (int i = 0; i < 150 && !(t.State == ServerState.Running && t.ServedModel.Length > 0); i++)
        {
            if (i >= 15 && t.State == ServerState.Stopped) return;   // not started with Gufo Manager
            await Task.Delay(2000);
        }
        if (t.State != ServerState.Running || t.ServedModel.Length == 0) return;
        if (!SpeedRegression.HasEarlierOnDriver(_host.Speed.History(), t.ServedModel, version, before)) return;
        if (await t.MeasureAfterDriverUpdateAsync() is not { } result) return;
        if (SpeedRegression.CheckDriver(_host.Speed.History(), result, before) is not { } drop)
        {
            _host.Activity.Record($"Speed after the AMD driver update: {result.TokensPerSecond:N1} tokens/s, no clear change");
            return;
        }
        var text = SpeedRegression.DescribeDriver(drop);
        _host.Activity.Record(text);
        _host.RaiseNotify("Slower after the AMD driver update", text + " If it stays slower, the previous driver is on AMD's website.", problem: true, page: Pages.Server);
    }
}
