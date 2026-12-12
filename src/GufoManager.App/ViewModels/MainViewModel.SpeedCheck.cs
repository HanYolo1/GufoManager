using GufoManager.Core.Servers;
using GufoManager.Core.Updates;

namespace GufoManager.App.ViewModels;

/// <summary>The speed check after a Gufo update: a clear slowdown is shown on the Updates page with the offer to roll back.</summary>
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
        _host.RaiseNotify("Slower after the Gufo update", text + " The Updates page offers to go back to Gufo " + previous.Version + ".", problem: true, page: Pages.Updates);
    }
}
