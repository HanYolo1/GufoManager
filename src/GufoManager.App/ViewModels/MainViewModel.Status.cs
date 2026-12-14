using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>0.48.0: the Overview's "Is everything OK?" line, refreshed with the 2-second poll while the Server page shows.</summary>
public sealed partial class MainViewModel
{
    [ObservableProperty] private string _statusLineText = "";
    [ObservableProperty] private bool _statusAllGood = true;
    public ObservableCollection<StatusItem> StatusItems { get; } = new();
    private DateTime _diskLook;
    private long? _modelsFree;

    private void RefreshStatusLine()
    {
        var s = _host.Settings;
        if (DateTime.Now - _diskLook > TimeSpan.FromMinutes(1)) { _diskLook = DateTime.Now; _modelsFree = DiskSpace.FreeBytes(s.ModelsDir); }
        var models = s.Servers.Select(p => p.Model).Append(TextServer.Profile.Model).Where(m => m.Length > 0).Distinct().ToList();
        var failed = models.Where(m => _host.Checks.Get(m) is { Ok: false }).ToList();
        var apps = AppFindings.Where(f => f.Problem).Select(f => f.App).Distinct().ToList();
        var facts = new StatusFacts(
            DirectoryServers().Count(x => x.Running),
            _memory is { Total: > 0 } m ? m.Free : null,
            _memory?.OverWarning == true, _memory?.WarnPercent ?? s.GpuWarnPercent,
            Updates.UpdateAvailable ? Updates.Latest?.Tag.TrimStart('v', 'V') : null,
            Updates.AppUpdateAvailable ? Updates.AppRelease?.VersionText : null,
            apps, failed,
            _modelsFree is { } free && free < 10L * 1024 * 1024 * 1024 ? free : null);
        var sum = Core.Util.StatusLine.Build(facts);
        StatusLineText = sum.Line;
        StatusAllGood = sum.AllGood;
        if (!sum.Items.SequenceEqual(StatusItems)) { StatusItems.Clear(); foreach (var i in sum.Items) StatusItems.Add(i); }
    }

    /// <summary>A status item's button: opens the page where it's fixed.</summary>
    [RelayCommand]
    private void OpenStatusItem(StatusItem? item)
    {
        if (item is null) return;
        SelectedTab = item.PageName switch
        {
            "Connect apps" => Pages.Connect,
            "Models" => Pages.Models,
            _ => Pages.Server,
        };
    }
}
