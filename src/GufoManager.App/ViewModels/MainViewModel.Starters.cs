using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>Starter groups: a group for one use, with your models where you have them and downloads you agree to where you don't.</summary>
public sealed partial class MainViewModel
{
    /// <summary>
    /// The first-run step after finding Gufo and checking the PC: what it's for, which makes a starter group. Skip changes
    /// nothing. Then the Models page (where the downloads run, or any model can be got), or Run when nothing is to be got.
    /// </summary>
    public void PickFirstUse()
    {
        // Without Gufo's model list there's nothing to suggest; the Models page says why.
        bool downloads = Models.Rows.Count == 0 || MakeStarter(null, firstRun: true);
        if (SelectedTab == Pages.Models) return;   // Get one... opened it, on that type
        SelectedTab = downloads || Runnable().Count == 0 ? Pages.Models : Pages.Server;
        if (SelectedTab == Pages.Models) Models.View = ModelsView.Catalog;
    }

    /// <summary>New group > Starter groups: the window with this use ticked. Nothing is added or downloaded before Create.</summary>
    [RelayCommand]
    private void StarterGroup(GroupUse use) => MakeStarter(use, firstRun: false);

    /// <summary>Shows the window and makes the group; whether that queued downloads.</summary>
    private bool MakeStarter(GroupUse? use, bool firstRun)
    {
        var s = _host.Settings;
        // Before any server has run nothing is measured, and a guess must not suggest a model the GPU can't hold.
        long total = StarterGroups.ReachableGpuBytes(_memory is { Total: > 0 } m ? m.Total : s.GpuTotalBytes, MemorySplit.ReadDedicated(), MemorySplit.WindowsMemory());
        var w = Builder(total, new StarterOptions(use, Models.Downloadable(), DiskSpace.FreeBytes(s.ModelsDir), DiskSpace.DriveOf(s.ModelsDir), firstRun));
        if (w.ShowDialog() != true) { ShowKindAsked(w); return false; }

        var made = StarterGroups.Create(s, w.GroupName, w.Picked, OtherServers.Ports, ServerManager.PortInUse);
        var queued = Models.Download(w.Downloads.Select(m => m.Model));
        StarterChanged(made);
        var getting = queued.Count > 0 ? $" Downloading {(queued.Count == 1 ? "1 model" : $"{queued.Count} models")}: see Models." : "";
        _host.Activity.Record($"Created the starter group {made.Group.Name}: {Describe(made.Group)}" + (queued.Count > 0 ? $"; downloading {string.Join(", ", queued)}" : ""));
        UndoBar.Instance.Offer($"Created \"{made.Group.Name}\".{getting}", () =>
        {
            Models.TakeBack(queued);
            foreach (var p in StarterGroups.Undo(s, made, p => IsUp(p.Id) || !Models.Missing(p.Model)))
            {
                if (_extraServers.TryGetValue(p, out var page) && SelectedServer == page) SelectedServer = TextServer;
                _extraServers.Remove(p);
            }
            StarterChanged(made);
            _host.Activity.Record($"Undid creating the group {made.Group.Name}" + (queued.Count > 0 ? "; its downloads were stopped (what was downloaded is kept)" : ""));
        });
        return w.Downloads.Count > 0;
    }

    private void StarterChanged(StarterResult made)
    {
        // The text server's page still holds its place as it was before.
        if (made.Filled == TextServer.Profile) { TextServer.ReloadFromProfile(); TextServer.FillModelChoices(); }
        SetupsChanged();
    }

    /// <summary>Those of a plan's models that aren't downloaded, so starting them can't work.</summary>
    private List<string> NotDownloaded(SwitchPlan plan) =>
        plan.Start.Where(x => _host.Settings.FindServer(x.Id) is { } p && !p.IsOtherEngine && Models.Missing(p.Model)).Select(x => x.Name).ToList();

    /// <summary>Before a switch stops anything: says which of the group's models aren't downloaded yet. False: don't switch.</summary>
    private bool OkWithoutMissing(ModelGroup group, SwitchPlan plan)
    {
        if (NotDownloaded(plan) is not { Count: > 0 } missing) return true;
        var what = $"{GroupSwitch.Join(missing)} {(missing.Count == 1 ? "isn't" : "aren't")} downloaded";
        if (missing.Count == plan.Start.Count && plan.Keep.Count == 0)
        {
            Shell.Info($"\"{group.Name}\" can't run yet: {what}. The Models page has the downloads.", "Switch group");
            return false;
        }
        return Shell.Confirm($"{what}, so {(missing.Count == 1 ? "it" : "they")} won't start. Switch to \"{group.Name}\" without {(missing.Count == 1 ? "it" : "them")}?", "Switch group");
    }
}
