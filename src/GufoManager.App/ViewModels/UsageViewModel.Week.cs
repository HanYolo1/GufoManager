using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.Core.Gufo;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// 0.58.0, the weekly summary at the top of the Usage page: this week or last week, from usage.json, Activity and
/// the models folder. Once a week (Monday, from 9:00) last week's is also a notification, unless turned off here.
/// </summary>
public sealed partial class UsageViewModel
{
    [ObservableProperty] private int _weekIndex;
    [ObservableProperty] private string _weekRange = "";
    public ObservableCollection<WeekLine> WeekLines { get; } = new();
    partial void OnWeekIndexChanged(int value) { OnPropertyChanged(nameof(ThisWeek)); OnPropertyChanged(nameof(LastWeek)); RefreshWeek(); }
    public bool ThisWeek { get => WeekIndex == 0; set { if (value) WeekIndex = 0; } }
    public bool LastWeek { get => WeekIndex == 1; set { if (value) WeekIndex = 1; } }

    public bool WeeklyNotify
    {
        get => _host.Settings.WeeklySummaryNotify;
        set { if (_host.Settings.WeeklySummaryNotify == value) return; _host.Settings.WeeklySummaryNotify = value; _host.Save(); _host.RecordSettingsChanges(); OnPropertyChanged(); }
    }

    /// <summary>The summary for the week that starts on <paramref name="monday"/>.</summary>
    public WeekSummary Summary(DateTime monday)
    {
        var s = _host.Settings;
        DiskState? disk = null;
        var installed = new List<string>();
        try
        {
            if (Directory.Exists(s.ModelsDir))
            {
                long bytes = new DirectoryInfo(s.ModelsDir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
                var root = Path.GetPathRoot(Path.GetFullPath(s.ModelsDir))!;
                disk = new DiskState(bytes, new DriveInfo(root).AvailableFreeSpace, root.TrimEnd('\\'));
            }
            installed.AddRange(InstalledManifest.Load(s.ModelsDir)?.Models.Select(m => m.Id) ?? Enumerable.Empty<string>());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return WeeklySummary.Build(monday, _host.UsageBook.Rows, _host.Activity.Recent(ActivityLog.Keep), disk, installed);
    }

    private void RefreshWeek()
    {
        var monday = WeeklySummary.MondayOf(DateTime.Now).AddDays(WeekIndex == 1 ? -7 : 0);
        var w = Summary(monday);
        WeekRange = w.Range;
        WeekLines.Clear();
        foreach (var l in w.Lines) WeekLines.Add(l);
    }
}
