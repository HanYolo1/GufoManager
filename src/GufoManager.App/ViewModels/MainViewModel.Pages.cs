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
    private enum ConnectView { List, OnPc, Other }
    private ConnectView _connect;
    /// <summary>Connect's views: the connections, setting up apps on this PC, and the Gateway.</summary>
    public bool ConnectList { get => _connect == ConnectView.List; set { if (value) ShowConnect(ConnectView.List); } }
    public bool ConnectOnPc { get => _connect == ConnectView.OnPc; set { if (value) ShowConnect(ConnectView.OnPc); } }
    public bool ConnectOther { get => _connect == ConnectView.Other; set { if (value) ShowConnect(ConnectView.Other); } }
    private void ShowConnect(ConnectView v)
    {
        if (_connect == v) return;
        _connect = v;
        OnPropertyChanged(nameof(ConnectList)); OnPropertyChanged(nameof(ConnectOnPc)); OnPropertyChanged(nameof(ConnectOther));
        Gateway.Shown(SelectedTab == Pages.Connect && !ConnectOnPc);
    }
    /// <summary>The link from On this PC's manual setup to the other devices' addresses (shown on Other devices only).</summary>
    [RelayCommand] private void ShowOtherDevices() => ConnectOther = true;
    /// <summary>The link from Other devices to what each one may do.</summary>
    [RelayCommand] private void ShowConnections() => ConnectList = true;

    // ---- Settings: "Options" and "Updates"
    private int _settings = Pages.Options;
    public bool SettingsOptions { get => _settings == Pages.Options; set { if (value) ShowSettings(Pages.Options); } }
    public bool SettingsUpdates { get => _settings == Pages.Updates; set { if (value) ShowSettings(Pages.Updates); } }
    public bool SettingsPrivacy { get => _settings == Pages.Privacy; set { if (value) ShowSettings(Pages.Privacy); } }
    private void ShowSettings(int view)
    {
        if (_settings == view) return;
        _settings = view;
        foreach (var n in new[] { nameof(SettingsOptions), nameof(SettingsUpdates), nameof(SettingsPrivacy) }) OnPropertyChanged(n);
        Privacy.Shown(Showing(Pages.Privacy));
    }

    // ---- Work
    public WorkViewModel Work { get; }
    /// <summary>A task's requests, one by one: Monitor > Requests, showing its app.</summary>
    [RelayCommand]
    private void OpenWorkRequests(WorkRow? row)
    {
        if (row is null) return;
        SelectedTab = Pages.Requests;
        Monitor.ShowApp(row.Of.App);
    }

    // ---- Monitor's views
    public MonitorViewModel Monitor { get; }
    private int _monitorView = Pages.Live;
    public bool MonitorLive { get => _monitorView == Pages.Live; set { if (value) ShowMonitor(Pages.Live); } }
    public bool MonitorRequests { get => _monitorView == Pages.Requests; set { if (value) ShowMonitor(Pages.Requests); } }
    public bool MonitorSpeed { get => _monitorView == Pages.Benchmarks; set { if (value) ShowMonitor(Pages.Benchmarks); } }
    public bool MonitorUsage { get => _monitorView == Pages.Usage; set { if (value) ShowMonitor(Pages.Usage); } }
    public bool MonitorHardware { get => _monitorView == Pages.Hardware; set { if (value) ShowMonitor(Pages.Hardware); } }
    public bool MonitorActivity { get => _monitorView == Pages.Activity; set { if (value) ShowMonitor(Pages.Activity); } }

    /// <summary>Whether a place (a page, or a view of one) is what the window shows now.</summary>
    private bool Showing(int place) => place switch
    {
        Pages.Options or Pages.Updates or Pages.Privacy => SelectedTab == Pages.Settings && _settings == place,
        >= Pages.Live and <= Pages.Activity => SelectedTab == Pages.Monitor && _monitorView == place,
        _ => SelectedTab == place,
    };

    private void ShowMonitor(int view)
    {
        if (_monitorView == view) return;
        _monitorView = view;
        foreach (var n in new[] { nameof(MonitorLive), nameof(MonitorRequests), nameof(MonitorSpeed), nameof(MonitorUsage), nameof(MonitorHardware), nameof(MonitorActivity) }) OnPropertyChanged(n);
        MonitorShown();
    }

    /// <summary>A Monitor view opened or closed: it reads what it needs now, and the GPU only while that shows.</summary>
    private void MonitorShown()
    {
        Hardware.Shown(Showing(Pages.Hardware) || Showing(Pages.Live));
        Monitor.Refresh(Showing(Pages.Live) || Showing(Pages.Requests) || Showing(Pages.Benchmarks));
        if (Showing(Pages.Usage)) Usage.Refresh();
        if (Showing(Pages.Activity)) RefreshActivity();
        if (Showing(Pages.Benchmarks)) TextServer.LoadBenchmarks();
    }

    /// <summary>A failed or slow request's lines in its server's log.</summary>
    [RelayCommand]
    private void OpenRequestLog(RequestRow? row)
    {
        if (row?.Of is not { ServerId: { } id } r || _host.Settings.FindServer(id) is not { } p) return;
        SelectedOutside = null;
        SelectedServer = p == TextServer.Profile ? TextServer : ExtraServer(p);
        SelectedTab = Pages.Server;
        ServerPage = ServerPage.Log;
        SelectedServer.LogSearch = r.LogId;
    }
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
