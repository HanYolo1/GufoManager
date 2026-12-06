using GufoManager.Core.Util;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Updates;

namespace GufoManager.App.ViewModels;

/// <summary>The Updates tab: Gufo's version, new releases, installing them, and rolling back.</summary>
public sealed partial class UpdatesViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly ConsoleBuffer _log = new(1000);
    private CancellationTokenSource? _cts;

    public ObservableCollection<BackupInfo> Backups { get; } = new();

    [ObservableProperty] private string _installedText = "Checking...";
    [ObservableProperty] private string _latestText = "Not checked yet.";
    [ObservableProperty] private string _notesText = "";
    [ObservableProperty] private string _breakingText = "";
    [ObservableProperty] private bool _hasBreaking;
    [ObservableProperty] private bool _updateAvailable;
    [ObservableProperty] private string _updateButtonText = "Update";
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private string _stepText = "";
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private bool _progressIndeterminate;
    [ObservableProperty] private string _logText = "";
    [ObservableProperty] private GufoRelease? _latest;
    [ObservableProperty] private bool _gufoMissing;

    // ---- the status card and release notes
    [ObservableProperty] private string _cardTitle = "Checking...";
    [ObservableProperty] private string _cardDetail = "";
    [ObservableProperty] private StatusTone _cardTone = StatusTone.Off;
    /// <summary>For the status line: "Gufo 0.40.0, up to date", "Gufo 0.41.0 available", "Gufo not installed".</summary>
    [ObservableProperty] private string _statusShort = "";
    [ObservableProperty] private string _notesTitle = "Release notes";
    [ObservableProperty] private List<NoteLine> _notes = new();
    /// <summary>"What happened" is shown from the start of an update or rollback until the next check.</summary>
    [ObservableProperty] private bool _showLog;
    private string? _installedVersion;
    private DateTime? _checkedAt;

    /// <summary>Raised after Gufo changed (update or rollback), so other tabs refresh.</summary>
    public event Action? GufoChanged;

    public string GufoDir => _host.Settings.GufoDir;
    public string BackupRoot => _host.Settings.BackupRoot;

    public UpdatesViewModel(AppHost host) => _host = host;

    partial void OnBusyChanged(bool value)
    {
        CheckCommand.NotifyCanExecuteChanged();
        UpdateCommand.NotifyCanExecuteChanged();
        InstallFromZipCommand.NotifyCanExecuteChanged();
        RollbackCommand.NotifyCanExecuteChanged();
        UpdateExtensionsCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
    }

    partial void OnUpdateAvailableChanged(bool value) => UpdateCommand.NotifyCanExecuteChanged();

    public async Task LoadInstalledAsync()
    {
        var v = await _host.Cli.GetVersionAsync();
        GufoMissing = v is null;
        InstalledText = v is null
            ? (_host.Cli.Exists ? $"gufo.exe at {_host.Settings.GufoExe} didn't report a version." : $"Not installed (no gufo.exe in {GufoDir}).")
            : $"Gufo {v.Version}" + (v.Commit is { Length: >= 7 } c ? $"  (build {c[..7]})" : "");
        _installedVersion = v?.Version;
        LoadBackups();
        UpdateCard();
        OnPropertyChanged(nameof(GufoDir));
    }

    private void LoadBackups()
    {
        Backups.Clear();
        foreach (var b in _host.Updates.Installer.ListBackups()) Backups.Add(b);
    }

    private bool NotBusy() => !Busy;

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task Check() => CheckForUpdatesAsync(quiet: false);

    /// <summary>Checks GitHub for a newer release. Quiet mode reports problems only in the panel, and news as a notification.</summary>
    public async Task CheckForUpdatesAsync(bool quiet)
    {
        if (Busy) return;
        Busy = true;
        try
        {
            StepText = "Checking GitHub for new Gufo releases...";
            ShowLog = false;
            var check = await _host.Updates.CheckAsync();
            GufoMissing = check.Installed is null;
            Latest = check.Latest;
            UpdateAvailable = check.UpdateAvailable;
            if (check.Latest is null) { LatestText = "No Windows release found."; return; }
            var r = check.Latest;
            var date = r.Published?.ToLocalTime().ToString("d MMM yyyy") ?? "";
            LatestText = check.UpdateAvailable
                ? $"Gufo {r.VersionText} is available (released {date})."
                : $"You have the latest version ({r.VersionText}, released {date}).";
            UpdateButtonText = GufoMissing ? $"Install Gufo {r.VersionText}" : $"Update to {r.VersionText}";
            NotesText = GitHubReleases.NotesAsText(r.Notes);
            Notes = GitHubReleases.NoteLines(r.Notes);
            NotesTitle = $"What's new in {r.VersionText}" + (date.Length > 0 ? $"  ·  released {date}" : "");
            var breaking = r.BreakingChanges;
            // Only worth a warning when it is about a release you don't have yet.
            HasBreaking = check.UpdateAvailable && breaking.Count > 0;
            BreakingText = HasBreaking ? "This release has breaking changes:\n" + string.Join("\n", breaking.Select(b => "  • " + b)) : "";
            StepText = "";
            _checkedAt = DateTime.Now;
            if (check.UpdateAvailable && quiet) _host.RaiseNotify("Gufo update available", $"Gufo {r.VersionText} is out. Open Gufo Manager > Updates to install it.");
        }
        catch (Exception e)
        {
            StepText = "Couldn't check for updates: " + e.Message;
            if (!quiet) Shell.Error(StepText);
        }
        finally { Busy = false; UpdateCard(); }
    }

    /// <summary>One line on where things stand: "You're up to date" and when that was checked.</summary>
    private void UpdateCard()
    {
        var installed = _installedVersion;
        var checkedText = _checkedAt is { } at ? $"checked {at:HH:mm}" : "not checked yet";
        if (installed is null)
        {
            CardTone = StatusTone.Bad;
            CardTitle = "Gufo isn't installed";
            CardDetail = Latest is { } l ? $"Gufo {l.VersionText} is ready to install  ·  {checkedText}" : $"Expected in {GufoDir}  ·  {checkedText}";
        }
        else if (UpdateAvailable && Latest is { } l)
        {
            CardTone = StatusTone.Busy;
            CardTitle = $"Gufo {l.VersionText} is available";
            CardDetail = $"You have {installed}  ·  {checkedText}";
        }
        else if (_checkedAt is null)
        {
            CardTone = StatusTone.Off;
            CardTitle = $"Gufo {installed}";
            CardDetail = Busy ? "Checking for updates..." : "Not checked for updates yet";
        }
        else
        {
            CardTone = StatusTone.Good;
            CardTitle = "You're up to date";
            CardDetail = $"Gufo {installed}  ·  {checkedText}";
        }
        StatusShort = installed is null ? "Gufo not installed"
            : UpdateAvailable && Latest is { } nl ? $"Gufo {nl.VersionText} available (you have {installed})"
            : _checkedAt is null ? $"Gufo {installed}"
            : $"Gufo {installed}, up to date";
    }

    private bool CanUpdate() => !Busy && UpdateAvailable && Latest is not null;

    [RelayCommand(CanExecute = nameof(CanUpdate))]
    private async Task UpdateAsync()
    {
        var r = Latest!;
        var msg = GufoMissing
            ? $"Install Gufo {r.VersionText} into {GufoDir}?\n\n" +
              "Gufo Manager downloads it from GitHub, checks its SHA-256, and tests it in a staging folder before putting it in place."
            : $"Update to Gufo {r.VersionText}?\n\n" +
              "Gufo Manager downloads it, checks its SHA-256, and tests it in a staging folder first. " +
              "Only then are running servers and downloads stopped, the folders swapped, and the servers started again. " +
              $"The current version is kept in {BackupRoot} so you can roll back.";
        if (HasBreaking) msg += "\n\n" + BreakingText;
        if (await NotEnoughSpaceAsync(r.Zip?.Size ?? 0, GufoManager.Core.Updates.ReleaseDownloader.DefaultCacheDir)) return;
        msg += await OutsideWarningAsync();
        if (!Shell.Confirm(msg, "Update Gufo")) return;
        await RunAsync($"Gufo {r.VersionText}", (p, ct) => _host.Updates.InstallReleaseAsync(r, p, ct));
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task InstallFromZipAsync()
    {
        var zip = Shell.PickFile("Choose a Gufo Windows release ZIP", "Gufo release (*.zip)|*.zip",
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads");
        if (zip is null) return;
        Busy = true;
        LocalZipCheck check;
        try
        {
            StepText = "Checking the ZIP's SHA-256...";
            ProgressIndeterminate = true;
            check = await _host.Updates.CheckLocalZipAsync(zip, CancellationToken.None);
        }
        catch (Exception e) { Shell.Error("Couldn't read the ZIP: " + ErrorHints.Explain(e)); Busy = false; ProgressIndeterminate = false; return; }
        finally { ProgressIndeterminate = false; }
        Busy = false;

        if (check.Mismatch)
        {
            Shell.Error($"This ZIP does NOT match its published checksum ({check.Source}). It may be damaged or altered. Not installing it.\n\nExpected {check.ExpectedSha256}\nGot      {check.ActualSha256}");
            return;
        }
        var verified = check.Verified
            ? $"Its SHA-256 matches {check.Source}."
            : "No published checksum was found for it (no .sha256 file beside it, and no GitHub release with this file name), so it can't be verified. Only continue if you trust where it came from.";
        if (await NotEnoughSpaceAsync(new FileInfo(zip).Length, null)) return;
        if (!Shell.Confirm($"Install {Path.GetFileName(zip)}{(check.Version is null ? "" : $" (Gufo {check.Version})")}?\n\n{verified}\n\n" +
                           "It's tested in a staging folder first; the current version is kept for rollback." + await OutsideWarningAsync(), "Install from ZIP")) return;
        await RunAsync(Path.GetFileName(zip), (p, ct) => _host.Updates.InstallZipAsync(zip, check.Version, p, ct));
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task RollbackAsync(BackupInfo? b)
    {
        if (b is null) return;
        if (!Shell.Confirm($"Go back to Gufo {b.Version} (saved {b.Created:d MMM HH:mm})?\n\nRunning servers are stopped and started again. The current version is kept as a backup." +
                           await OutsideWarningAsync(), "Roll back Gufo")) return;
        await RunAsync($"rollback to {b.Version}", async (p, ct) => { await _host.Updates.RollbackAsync(b, p, ct); return null; });
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task UpdateExtensionsAsync()
    {
        Busy = true;
        try
        {
            ClearLog("> gufo extension update");
            ShowLog = true;
            StepText = "Updating extensions installed from the registry...";
            ProgressIndeterminate = true;
            var r = await Task.Run(() => _host.Cli.RunAsync(new[] { "extension", "update" }, AppendLog));
            StepText = r.Ok ? "Extensions are up to date." : $"gufo extension update failed (exit code {r.ExitCode}); see below.";
        }
        catch (Exception e) { StepText = ErrorHints.Explain(e); }
        finally { ProgressIndeterminate = false; Busy = false; }
    }

    /// <summary>Says so (and returns true) if the drives are too full for an update; nothing is changed then.</summary>
    private async Task<bool> NotEnoughSpaceAsync(long zipBytes, string? cacheDir)
    {
        var s = _host.Settings;
        var current = await Task.Run(() => DiskSpace.FolderBytes(s.GufoDir));
        var msg = DiskSpace.CheckUpdate(zipBytes, current, s.GufoDir, DiskSpace.FreeBytes(s.GufoDir),
            cacheDir, cacheDir is null ? null : DiskSpace.FreeBytes(cacheDir));
        if (msg is null) return false;
        Shell.Error(msg);
        return true;
    }

    private bool CanCancel() => Busy && _cts is not null;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => _cts?.Cancel();

    [RelayCommand] private void OpenBackups() => Shell.OpenFolder(BackupRoot);
    [RelayCommand] private void OpenGufoFolder() => Shell.OpenFolder(GufoDir);

    [RelayCommand]
    private void OpenReleasePage()
    {
        var url = Latest?.HtmlUrl;
        Shell.OpenUrl(string.IsNullOrEmpty(url) ? $"https://github.com/{_host.Settings.ReleaseRepo}/releases" : url);
    }

    /// <summary>"This also stops N servers started by other apps..." for a confirmation, or "".</summary>
    private async Task<string> OutsideWarningAsync()
    {
        var s = _host.Settings;
        var outside = await Task.Run(() => OutsideServers.Find(GufoProcesses.InFolder(GufoProcesses.List(), s.GufoDir), s.Servers));
        return OutsideServers.Warning(outside, s) is { } w ? "\n\n" + w : "";
    }

    private async Task RunAsync(string what, Func<IProgress<UpdateProgress>, CancellationToken, Task<BackupInfo?>> work)
    {
        Busy = true;
        // The update stops and restarts servers itself; the crash restart must not race it.
        _host.PauseAutoRestart = true;
        _cts = new CancellationTokenSource();
        CancelCommand.NotifyCanExecuteChanged();
        ClearLog($"{DateTime.Now:HH:mm:ss}  Installing {what}");
        ShowLog = true;
        var progress = new Progress<UpdateProgress>(p =>
        {
            StepText = p.Step;
            if (p.Fraction is { } f) { ProgressIndeterminate = false; ProgressValue = f * 100; } else ProgressIndeterminate = true;
            if (p.Detail is not null && !p.Step.StartsWith("Downloading", StringComparison.Ordinal) && !p.Step.StartsWith("Unpacking", StringComparison.Ordinal))
                AppendLog(p.Detail + "\n");
            else if (p.Fraction is null || p.Fraction >= 1) AppendLog($"{DateTime.Now:HH:mm:ss}  {p.Step}\n");
        });
        try
        {
            await work(progress, _cts.Token);
            AppendLog($"{DateTime.Now:HH:mm:ss}  Done.\n");
            _host.RaiseNotify("Gufo updated", StepText);
        }
        catch (OperationCanceledException)
        {
            StepText = "Cancelled. Nothing was changed.";
            AppendLog("Cancelled.\n");
        }
        catch (Exception e)
        {
            StepText = "Not installed: " + ErrorHints.Explain(e);
            AppendLog("ERROR: " + e.Message + "\n");
            Shell.Error(StepText);
        }
        finally
        {
            ProgressIndeterminate = false;
            _cts.Dispose(); _cts = null;
            Busy = false;
            _host.PauseAutoRestart = false;
            await LoadInstalledAsync();
            if (Latest is not null)
            {
                var v = await _host.Cli.GetVersionAsync();
                UpdateAvailable = Latest.Version is { } lv && (v?.Parsed is not { } iv || lv > iv);
                if (!UpdateAvailable) HasBreaking = false;
            }
            UpdateCard();
            GufoChanged?.Invoke();
        }
    }

    private void ClearLog(string first) { _log.Clear(); _log.AppendLine(first); LogText = _log.Text; }

    private void AppendLog(string text)
    {
        System.Windows.Application.Current.Dispatcher.BeginInvoke(() => { _log.Append(text); LogText = _log.Text; });
    }
}
