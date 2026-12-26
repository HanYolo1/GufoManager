using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.Core.Mcp;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// 0.34.0: whether the apps set up for Gufo still match the servers (Connect apps, "Apps' saved settings"). Reads
/// the apps' own settings files; never changes them. Runs when Connect apps opens, on "Check again", and once a
/// minute after start, with a notification when something stopped matching.
/// </summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<AppFinding> AppFindings { get; } = new();
    [ObservableProperty] private string _appCheckStatus = "Not checked yet.";
    private string? _appCheckNotified;

    private List<CheckServer> CheckServers()
    {
        var contexts = new Dictionary<int, int?>();
        foreach (var p in _host.Settings.Servers.Where(p => p.Kind == ServerKind.Llm)) contexts[p.Port] = p.Context;
        contexts[TextServer.Profile.Port] = TextServer.ServedContext ?? TextServer.Profile.Context;
        // 0.59.2: the model name is known while a server runs, and for the text server from the last time it ran.
        var t = TextServer;
        bool NameKnown(DirectoryServer s) => s.Running || (s.Port == t.Profile.Port && t.ModelForApps.Length > 0);
        return DirectoryServers().Select(s => new CheckServer(s.Name, s.Port, s.Model, s.Running, contexts.GetValueOrDefault(s.Port), NameKnown(s))).ToList();
    }

    private static IReadOnlyList<AppConfigFile> CheckFiles() => AppSettingsCheck.Files(
        McpClientConfig.Home,
        Core.Settings.SettingsStore.TestRoot is null ? Environment.GetEnvironmentVariable("APPDATA") : null,
        McpClientConfig.HermesConfigPath,
        Path.GetDirectoryName(McpClientConfig.CopilotConfigPath)!);

    [RelayCommand]
    private async Task CheckAppsAsync() => await RunAppCheckAsync(notify: false);

    /// <summary>0.55.0: Fix on a finding: Connect for that app again, with the text server (its usual preview and Undo).</summary>
    [RelayCommand]
    private void FixAppFinding(AppFinding? f)
    {
        if (f?.FixApp is { } id) TextServer.ConnectForCommand.Execute(id);
    }

    private async Task RunAppCheckAsync(bool notify)
    {
        var servers = CheckServers();
        int mcpPort = _host.Settings.McpPort;
        var files = CheckFiles();
        var found = await Task.Run(() => AppSettingsCheck.CheckAll(files, servers, mcpPort));
        AppFindings.Clear();
        var fixShown = new HashSet<string>();
        foreach (var f in found.OrderByDescending(f => f.Problem).ThenBy(f => f.App))
            AppFindings.Add(f.FixApp is { } id ? f with { FirstForApp = fixShown.Add(id) } : f);
        var problems = found.Where(f => f.Problem).ToList();
        AppCheckStatus = found.Count == 0
            ? "No app's settings point at a Gufo server yet. Once you set one up from this page, it's checked here."
            : problems.Count == 0
                ? $"All match ({found.Select(f => f.App).Distinct().Count()} apps), checked {DateTime.Now:t}."
                : $"{problems.Count} to fix, checked {DateTime.Now:t}. Press Fix... beside an app, or copy its settings again from this page.";
        if (!notify || problems.Count == 0) return;
        var summary = AppSettingsCheck.Summary(problems);
        if (summary == _appCheckNotified) return;   // once per change, not every check
        _appCheckNotified = summary;
        _host.RaiseNotify("An app's settings don't match your servers", summary, problem: true, page: Pages.Connect);
    }

    /// <summary>
    /// 0.58.0: on Monday from 9:00 (or the first check after), last week's summary as a notification, once a week. A
    /// week with nothing to say (no requests, stops or updates) isn't announced.
    /// </summary>
    private void MaybeWeeklySummary()
    {
        var s = _host.Settings;
        var now = DateTime.Now;
        var monday = WeeklySummary.MondayOf(now);
        if (now < monday.AddHours(9) || s.WeeklySummaryShown == WeeklySummary.Key(monday)) return;
        // The first start with 0.58.0 doesn't announce a week that was mostly before it.
        bool first = s.WeeklySummaryShown is null;
        s.WeeklySummaryShown = WeeklySummary.Key(monday);
        _host.Save();
        if (first || !s.WeeklySummaryNotify) return;
        var last = Usage.Summary(monday.AddDays(-7));
        if (!last.Quiet) _host.RaiseNotify($"Your week with Gufo ({last.Range})", last.Brief + " More under Monitor > Usage.", page: Pages.Usage);
    }

    /// <summary>A check a minute after start (once the servers' state is known), then every 30 minutes.</summary>
    private async Task AppCheckLoopAsync()
    {
        await Task.Delay(TimeSpan.FromMinutes(1));
        while (true)
        {
            MaybeWeeklySummary();
            try { await RunAppCheckAsync(notify: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { }
            catch (Exception e) { App.LogError("Checking apps' saved settings failed (it runs again in 30 minutes)", e); }
            await Task.Delay(TimeSpan.FromMinutes(30));
        }
    }
}
