using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// 0.40.0: Settings > GPU memory split: the current split between the GPU and Windows, and advice from what the
/// servers used when they last ran. Read only: the split is changed outside Gufo Manager.
/// </summary>
public sealed partial class SettingsViewModel
{
    [ObservableProperty] private bool _splitOpen;
    [ObservableProperty] private string _splitCurrent = "";
    [ObservableProperty] private string _splitVerdict = "";

    partial void OnSplitOpenChanged(bool value) { if (value) RefreshSplit(); }

    /// <summary>Ctrl+K: opens the section (and reads the split again).</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ShowMemorySplit() { if (SplitOpen) RefreshSplit(); else SplitOpen = true; }

    /// <summary>
    /// The servers that start with Gufo Manager (all of them when none does), each with what it used last time.
    /// </summary>
    public void RefreshSplit()
    {
        var s = _host.Settings;
        var servers = s.Servers.Where(p => p.StartAutomatically).ToList();
        if (servers.Count == 0) servers = s.Servers.ToList();
        var needs = new List<(string, long)>();
        int unmeasured = 0;
        foreach (var p in servers)
        {
            if (s.MeasuredGpuBytes.TryGetValue(p.Model.Trim(), out var b) && b > 0) needs.Add((p.Name, b));
            else unmeasured++;
        }
        var advice = MemorySplit.Advise(MemorySplit.ReadDedicated() ?? 0, MemorySplit.WindowsMemory(), needs, unmeasured);
        SplitCurrent = advice.Current;
        SplitVerdict = advice.Verdict;
    }
}
