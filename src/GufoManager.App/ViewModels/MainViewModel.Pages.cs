using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// Redesign: the sidebar's pages that hold two views (Connect: on this PC and other devices; Settings: options and
/// updates), the Activity page, and the Benchmarks page's link from a server.
/// </summary>
public sealed partial class MainViewModel
{
    // ---- Connect: "On this PC" (connect apps) and "Other devices" (the Gateway)
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ConnectOnPc))] private bool _connectOther;
    public bool ConnectOnPc { get => !ConnectOther; set { if (value) ConnectOther = false; } }
    partial void OnConnectOtherChanged(bool value) => Gateway.Shown(SelectedTab == Pages.Connect && value);
    /// <summary>The link from On this PC's manual setup to the other devices' addresses (shown on Other devices only).</summary>
    [RelayCommand] private void ShowOtherDevices() => ConnectOther = true;

    // ---- Settings: "Options" and "Updates"
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SettingsOptions))] private bool _settingsUpdates;
    public bool SettingsOptions { get => !SettingsUpdates; set { if (value) SettingsUpdates = false; } }
    private bool AnyUpdate => Updates.UpdateAvailable || Updates.AppUpdateAvailable;
    /// <summary>A dot on Settings in the sidebar when Gufo or Gufo Manager has an update (Updates left the sidebar).</summary>
    public string SettingsNavBadge => AnyUpdate ? "•" : "";
    public string SettingsNavBadgeTip => Updates.AppUpdateAvailable && Updates.UpdateAvailable ? "Updates for Gufo and Gufo Manager"
        : Updates.AppUpdateAvailable ? "An update for Gufo Manager" : Updates.UpdateAvailable ? "An update for Gufo" : "";
    public string SettingsUpdatesTitle => AnyUpdate ? "Updates •" : "Updates";
    private void NotifyUpdatesBadge()
    {
        OnPropertyChanged(nameof(SettingsNavBadge)); OnPropertyChanged(nameof(SettingsNavBadgeTip)); OnPropertyChanged(nameof(SettingsUpdatesTitle));
    }

    // ---- Activity
    public ObservableCollection<ActivityEntry> ActivityRows { get; } = new();
    [ObservableProperty] private string _activitySearch = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ActivityAll))] private bool _activityProblemsOnly;
    public bool ActivityAll { get => !ActivityProblemsOnly; set { if (value) ActivityProblemsOnly = false; } }
    partial void OnActivitySearchChanged(string value) => RefreshActivity();
    partial void OnActivityProblemsOnlyChanged(bool value) => RefreshActivity();
    public bool ActivityEmpty => ActivityRows.Count == 0;
    public string ActivityEmptyText => ActivitySearch.Length > 0 || ActivityProblemsOnly ? "Nothing matches." : "Nothing yet.";

    /// <summary>Ideas: "Since you last looked": what happened since the page was last looked at ("" the first time, or when nothing did).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasAwayText))] private string _awayText = "";
    public bool HasAwayText => AwayText.Length > 0;
    public ObservableCollection<string> AwayProblems { get; } = new();

    /// <summary>Opening the page: the summary is worked out once from the last look, which then moves to now.</summary>
    private void ActivityOpened()
    {
        var s = _host.Settings;
        var (line, problems) = ActivitySince.Summary(_host.Activity.Recent(ActivityLog.Keep), s.ActivitySeenAt);
        AwayText = line;
        AwayProblems.Clear();
        foreach (var p in problems) AwayProblems.Add(p);
        s.ActivitySeenAt = DateTime.Now;
        _host.Save();
        RefreshActivity();
    }

    private void RefreshActivity()
    {
        var q = ActivitySearch.Trim();
        var rows = _host.Activity.Recent(ActivityLog.Keep)
            .Where(e => (!ActivityProblemsOnly || e.Problem) && (q.Length == 0 || e.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase)))
            .ToList();
        ActivityRows.Clear();
        foreach (var e in rows) ActivityRows.Add(e);
        OnPropertyChanged(nameof(ActivityEmpty));
        OnPropertyChanged(nameof(ActivityEmptyText));
    }

    [RelayCommand]
    private void CopyActivity()
    {
        if (ActivityRows.Count == 0) return;
        Shell.Copy(string.Join("\n", ActivityRows.Select(e => e.Line)));
    }

    [RelayCommand]
    private void ClearActivity()
    {
        if (!Shell.Confirm("Clear the activity list? Undo brings it back.", "Clear activity")) return;
        var old = _host.Activity.Clear();
        _host.Activity.Record($"Cleared the activity list ({old.Count} entries)");
        UndoBar.Instance.Offer($"Cleared {old.Count} activity entries.", () =>
        {
            _host.Activity.Restore(old);
            _host.Activity.Record("Brought the activity list back");
        });
    }

    // ---- Benchmarks
    /// <summary>A server's Benchmarks tab: "See its runs" opens the Benchmarks page showing that model's runs.</summary>
    [RelayCommand]
    private void OpenBenchmarks(object? arg)
    {
        SelectedTab = Pages.Benchmarks;
        if (arg is not ServerViewModel vm) return;
        var t = TextServer;
        var model = vm.Profile.Model;
        t.BenchModel = t.BenchModels.FirstOrDefault(m => string.Equals(m, model, StringComparison.OrdinalIgnoreCase)
                                                       || model.StartsWith(m, StringComparison.OrdinalIgnoreCase)) ?? t.BenchModel;
    }
}
