using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Settings;
using GufoManager.Core.Updates;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>0.17.0: Gufo Manager's own updates, shown on Settings > Updates above Gufo's.</summary>
public sealed partial class UpdatesViewModel
{
    [ObservableProperty] private AppRelease? _appRelease;
    [ObservableProperty] private string _appUpdateTitle = "";
    [ObservableProperty] private string _appUpdateStep = "";
    [ObservableProperty] private bool _appUpdateBusy;

    public bool AppUpdateAvailable => AppRelease is not null;
    /// <summary>What Check now found for Gufo Manager itself when there's no update card to show it (0.31.1).</summary>
    [ObservableProperty] private string _appCheckNote = "";

    /// <summary>The version this copy reports. A test copy may pretend to be older (GUFOMANAGER_TEST_VERSION) to see the offer.</summary>
    public static Version CurrentAppVersion =>
        SettingsStore.TestRoot is not null && Version.TryParse(Environment.GetEnvironmentVariable("GUFOMANAGER_TEST_VERSION"), out var v) ? v
        : typeof(UpdatesViewModel).Assembly.GetName().Version is { } a ? new Version(a.Major, a.Minor, a.Build) : new Version(0, 0, 0);

    partial void OnAppReleaseChanged(AppRelease? value)
    {
        OnPropertyChanged(nameof(AppUpdateAvailable));
        AppUpdateTitle = value is null ? "" : $"Gufo Manager {value.VersionText} is available (you have {CurrentAppVersion.ToString(3)}).";
        InstallAppUpdateCommand.NotifyCanExecuteChanged();
    }

    partial void OnAppUpdateBusyChanged(bool value) => InstallAppUpdateCommand.NotifyCanExecuteChanged();

    /// <summary>
    /// Looks for a newer Gufo Manager when the setting is on and it hasn't looked today (or always, with <paramref name="force"/>).
    /// Quiet: no answer (offline, rate limit) changes nothing. Each new version is announced once.
    /// </summary>
    public async Task CheckAppUpdateAsync(bool force = false)
    {
        var s = _host.Settings;
        if (!force && (!s.CheckForAppUpdates || !AppUpdate.DueForCheck(s.AppUpdateCheckedAt, DateTimeOffset.Now))) return;
        var latest = await AppUpdate.LatestAsync();
        if (latest is null)   // couldn't ask: try again another day
        {
            if (force) AppCheckNote = "Couldn't reach GitHub to check for a newer Gufo Manager.";
            return;
        }
        s.AppUpdateCheckedAt = DateTimeOffset.Now;
        AppRelease = AppUpdate.IsNewer(latest, CurrentAppVersion) ? latest : null;
        AppCheckNote = AppRelease is null ? $"Gufo Manager {CurrentAppVersion.ToString(3)} is the latest version." : "";
        if (AppRelease is { } r && s.AppUpdateAnnounced != r.VersionText)
        {
            s.AppUpdateAnnounced = r.VersionText;
            _host.RaiseNotify("Gufo Manager update available", $"Gufo Manager {r.VersionText} is out. Open Gufo Manager > Updates to install it.", page: Pages.Updates);
        }
        _host.Save();
    }

    private bool CanInstallAppUpdate() => AppRelease is not null && !AppUpdateBusy;

    [RelayCommand(CanExecute = nameof(CanInstallAppUpdate))]
    private async Task InstallAppUpdate()
    {
        if (AppRelease is not { } r) return;
        var size = Format.Size(r.Setup.Size);
        if (!Shell.Confirm($"Download Gufo Manager {r.VersionText}{(size.Length > 0 ? $" ({size})" : "")}, check it against its published checksum, and install it?\n\n" +
                           "Gufo Manager closes for the upgrade and starts again afterwards. Your servers keep running, and your settings are backed up first.",
                           "Update Gufo Manager")) return;
        AppUpdateBusy = true;
        try
        {
            AppUpdateStep = "Downloading...";
            var folder = Path.Combine(_host.Store.Machine.AppData, "downloads");
            var progress = new Progress<DownloadProgress>(p =>
                AppUpdateStep = p.Total > 0 ? $"Downloading... {p.Done * 100 / p.Total}%" : "Downloading...");
            var setup = await AppUpdate.DownloadAsync(r, folder, progress, CancellationToken.None);
            if (SettingsStore.TestRoot is not null)
            {
                // A test copy never upgrades the installed app.
                AppUpdateStep = $"Checked: {Path.GetFileName(setup)} matches its checksum. A test copy doesn't run it.";
                Shell.OpenFolder(folder);
                return;
            }
            AppUpdateStep = "Starting the setup program...";
            Process.Start(new ProcessStartInfo(setup, AppUpdate.SetupArguments) { UseShellExecute = true });
            // The setup closes Gufo Manager itself (--quit) and starts the new version.
        }
        catch (Exception e)
        {
            AppUpdateStep = "Not installed: " + ErrorHints.Explain(e);
        }
        finally { AppUpdateBusy = false; }
    }

    [RelayCommand]
    private void OpenAppReleasePage() => Shell.OpenUrl(AppRelease?.HtmlUrl is { Length: > 0 } u ? u : AppUpdate.ReleasesPage);
}
