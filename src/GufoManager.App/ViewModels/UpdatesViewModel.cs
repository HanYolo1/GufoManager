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
    private List<NoteLine> _allNotes = new();
    private List<NoteLine> _forYou = new();
    /// <summary>Off: only the lines that mention the user's servers (when there are any); on: the full notes.</summary>
    [ObservableProperty] private bool _showAllNotes;
    [ObservableProperty] private string _forYouText = "";
    [ObservableProperty] private bool _hasForYou;
    partial void OnShowAllNotesChanged(bool value) => ShowNotes();

    private void ShowNotes()
    {
        if (ShowAllNotes || _forYou.Count == 0) { Notes = _allNotes; return; }
        Notes = new List<NoteLine> { new("What changed for you", true, false) }.Concat(_forYou).ToList();
    }

    private UsedSetup CurrentSetup()
    {
        var servers = _host.Settings.Servers.Where(p => !string.IsNullOrWhiteSpace(p.Model)).ToList();
        return new UsedSetup(UsedOptions(), servers.Select(p => p.Model!).Distinct().ToList(), servers.Select(p => p.Kind).Distinct().ToList());
    }
    /// <summary>"What happened" is shown from the start of an update or rollback until the next check.</summary>
    [ObservableProperty] private bool _showLog;
    private string? _installedVersion;
    public string? InstalledVersion => _installedVersion;
    private DateTime? _checkedAt;

    /// <summary>Raised after Gufo changed (update or rollback), so other tabs refresh.</summary>
    public event Action? GufoChanged;

    /// <summary>Raised after a new Gufo was installed, with the backup of the version it replaced (for the speed check).</summary>
    public event Action<BackupInfo>? GufoInstalled;

    // ---- A clear slowdown found by the speed check after an update, with the offer to go back
    [ObservableProperty] private string _speedDropText = "";
    [ObservableProperty] private BackupInfo? _speedDropBackup;
    public bool HasSpeedDrop => SpeedDropText.Length > 0;
    private BackupInfo? _pendingInstalled;
    partial void OnSpeedDropTextChanged(string value) => OnPropertyChanged(nameof(HasSpeedDrop));

    public void ShowSpeedDrop(string text, BackupInfo previous) { SpeedDropBackup = previous; SpeedDropText = text; }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task RollBackAfterSlowdown()
    {
        if (SpeedDropBackup is not { } b) return;
        await RollbackAsync(b);
        if ((await _host.Cli.GetVersionAsync())?.Version == b.Version) SpeedDropText = "";   // gone back
    }

    [RelayCommand] private void DismissSpeedDrop() => SpeedDropText = "";

    public string GufoDir => _host.Settings.GufoDir;
    public string BackupRoot => _host.Settings.BackupRoot;

    public UpdatesViewModel(AppHost host)
    {
        _host = host;
        LoadKnownGood(); // shown at once; Gufo's version check can take a while
    }

    partial void OnBusyChanged(bool value)
    {
        CheckCommand.NotifyCanExecuteChanged();
        UpdateCommand.NotifyCanExecuteChanged();
        InstallFromZipCommand.NotifyCanExecuteChanged();
        RollbackCommand.NotifyCanExecuteChanged();
        MarkKnownGoodCommand.NotifyCanExecuteChanged();
        ReturnToKnownGoodCommand.NotifyCanExecuteChanged();
        UpdateExtensionsCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        CheckOptionsCommand.NotifyCanExecuteChanged();
    }

    partial void OnUpdateAvailableChanged(bool value) => UpdateCommand.NotifyCanExecuteChanged();

    public async Task LoadInstalledAsync()
    {
        var v = await _host.Cli.GetVersionAsync();
        GufoMissing = v is null;
        _installedVersion = v?.Version;
        _ = RefreshChangesAsync();
        LoadBackups();
        LoadKnownGood();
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
    private async Task Check()
    {
        // Check now looks for both (0.31.1): before, Gufo Manager looked for its own updates only once a day.
        await CheckForUpdatesAsync(quiet: false);
        await CheckAppUpdateAsync(force: true);
    }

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
            var date = r.Published?.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture) ?? "";
            LatestText = check.UpdateAvailable
                ? $"Gufo {r.VersionText} is available (released {date})."
                : $"You have the latest version ({r.VersionText}, released {date}).";
            UpdateButtonText = GufoMissing ? $"Install Gufo {r.VersionText}" : $"Update to {r.VersionText}";
            NotesText = GitHubReleases.NotesAsText(r.Notes);
            _allNotes = GitHubReleases.NoteLines(r.Notes);
            _forYou = ReleaseRelevance.ForYou(_allNotes, await Task.Run(CurrentSetup));
            HasForYou = _forYou.Count > 0;
            ForYouText = HasForYou
                ? (_forYou.Count == 1 ? "1 change mentions" : $"{_forYou.Count} changes mention") + " your servers' options, models or kinds of server."
                : "None of the changes mention your servers' options, models or kinds of server.";
            ShowNotes();
            NotesTitle = $"What's new in {r.VersionText}" + (date.Length > 0 ? $"  ·  released {date}" : "");
            var breaking = r.BreakingChanges;
            // Only worth a warning when it is about a release you don't have yet.
            HasBreaking = check.UpdateAvailable && breaking.Count > 0;
            var hits = HasBreaking ? UpdatePolicy.BreakingHits(breaking, await Task.Run(UsedOptions)) : Array.Empty<string>();
            BreakingText = !HasBreaking ? "" : "This release has breaking changes:\n" + string.Join("\n", breaking.Select(b => "  • " + b)) +
                (hits.Count == 0 ? "" : "\n\nThese mention options your servers use, so check them before updating:\n" + string.Join("\n", hits.Select(b => "  • " + b)));
            StepText = "";
            _checkedAt = DateTime.Now;
            HeldBack = check.UpdateAvailable && UpdatePolicy.HeldBack(_host.Settings.PinnedGufoVersion, r);
            if (check.UpdateAvailable && quiet && !HeldBack) _host.RaiseNotify("Gufo update available", $"Gufo {r.VersionText} is out. Open Gufo Manager > Updates to install it.", page: Pages.Updates);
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
        else if (HeldBack && Latest is { } hl)
        {
            CardTone = StatusTone.Good;
            CardTitle = $"Staying on Gufo {installed}";
            CardDetail = $"Pinned  ·  {hl.VersionText} is available but not offered  ·  {checkedText}";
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
        PinButtonText = _host.Settings.PinnedGufoVersion is { Length: > 0 } pin ? $"Allow updates again (staying on {pin})" : "Stay on this version";
        CanPin = installed is not null || _host.Settings.PinnedGufoVersion is not null;
        ScheduleText = _host.Settings.ScheduledUpdate is { } sch
            ? $"Gufo {sch.Tag.TrimStart('v', 'V')} installs {(sch.NotBefore.Date == DateTime.Today ? "today" : "tonight")} at {sch.NotBefore:HH:mm}, once no server is answering a request or has an app connected."
            : "";
        ShowUpdateButton = UpdateAvailable && !HeldBack;
        CanScheduleTonight = UpdateAvailable && !HeldBack && !GufoMissing && _host.Settings.ScheduledUpdate is null;
        StatusShort = installed is null ? "Gufo not installed"
            : HeldBack ? $"Gufo {installed} (pinned)"
            : UpdateAvailable && Latest is { } nl ? $"Gufo {nl.VersionText} available (you have {installed})"
            : _checkedAt is null ? $"Gufo {installed}"
            : $"Gufo {installed}, up to date";
    }

    // ---- v0.7: pinning, installing tonight, checking the servers' options
    /// <summary>A newer release exists but the user pinned the installed version.</summary>
    [ObservableProperty] private bool _heldBack;
    [ObservableProperty] private string _pinButtonText = "Stay on this version";
    [ObservableProperty] private bool _canPin;
    [ObservableProperty] private string _scheduleText = "";
    [ObservableProperty] private bool _canScheduleTonight;
    [ObservableProperty] private bool _showUpdateButton;
    /// <summary>The last option check: fine, or which options Gufo doesn't list.</summary>
    [ObservableProperty] private string _optionsText = "";
    [ObservableProperty] private bool _optionsProblem;
    partial void OnHeldBackChanged(bool value) => UpdateCard();

    [RelayCommand]
    private void Pin()
    {
        var s = _host.Settings;
        if (s.PinnedGufoVersion is { Length: > 0 })
        {
            s.PinnedGufoVersion = null;
            HeldBack = false;
        }
        else
        {
            if (_installedVersion is null) return;
            if (!Shell.Confirm($"Stay on Gufo {_installedVersion}?\n\nNewer releases are still listed here, but Gufo Manager won't offer or announce them " +
                               "until you allow updates again. Rollback and Install from ZIP still work.", "Stay on this version")) return;
            s.PinnedGufoVersion = _installedVersion;
            if (s.ScheduledUpdate is not null) s.ScheduledUpdate = null;
            HeldBack = UpdateAvailable && UpdatePolicy.HeldBack(s.PinnedGufoVersion, Latest);
        }
        _host.Save();
        UpdateCard();
    }

    [RelayCommand]
    private async Task ScheduleTonight()
    {
        if (Latest is not { } r || !UpdateAvailable) return;
        var at = UpdatePolicy.NextNight(DateTime.Now);
        var msg = $"Install Gufo {r.VersionText} at {at:HH:mm} {(at.Date == DateTime.Today ? "today" : "tonight")}?\n\n" +
                  "Gufo Manager must be running then (it can be in the notification area). It waits until no server is answering a request " +
                  "and no app is connected, then downloads and tests the new version, stops the servers, swaps the folders and starts them again. " +
                  $"The current version is kept in {BackupRoot} for rollback; a notification says how it went.";
        if (HasBreaking) msg += "\n\n" + BreakingText;
        msg += await OutsideWarningAsync();
        if (!Shell.Confirm(msg, "Install tonight")) return;
        _host.Settings.ScheduledUpdate = new ScheduledUpdate(r.Tag, at);
        _host.Save();
        UpdateCard();
    }

    [RelayCommand]
    private void CancelSchedule()
    {
        _host.Settings.ScheduledUpdate = null;
        _host.Save();
        UpdateCard();
    }

    /// <summary>Called about once a minute: installs a scheduled update once it's due and nothing is busy.</summary>
    public async Task RunScheduledIfDueAsync(bool anyRequestOpen, bool anyAppConnected)
    {
        var s = _host.Settings;
        if (Busy || !UpdatePolicy.Due(s.ScheduledUpdate, DateTime.Now, anyRequestOpen, anyAppConnected)) return;
        var tag = s.ScheduledUpdate!.Tag;
        // Cleared first: a failed install isn't retried every minute (the notification says what happened).
        s.ScheduledUpdate = null;
        _host.Save();
        UpdateCard();
        GufoRelease? release;
        try { release = (await _host.Updates.CheckAsync()).Releases.FirstOrDefault(x => x.Tag == tag); }
        catch (Exception e) { _host.RaiseNotify("Gufo update not installed", $"Couldn't reach GitHub for Gufo {tag}: {ErrorHints.Explain(e)}", problem: true, page: Pages.Updates); return; }
        if (release is null) { _host.RaiseNotify("Gufo update not installed", $"Gufo {tag} is no longer on GitHub's release list.", problem: true, page: Pages.Updates); return; }
        var installed = (await _host.Cli.GetVersionAsync())?.Parsed;
        if (installed is not null && release.Version is { } rv && rv <= installed) return;
        if (UpdatePolicy.HeldBack(s.PinnedGufoVersion, release)) return;
        await RunAsync($"Gufo {release.VersionText} (scheduled)", (p, ct) => _host.Updates.InstallReleaseAsync(release, p, ct), quiet: true);
    }

    /// <summary>The long options every server uses now (for breaking changes and the option check).</summary>
    private List<string> UsedOptions() =>
        _host.Settings.Servers.Where(p => !string.IsNullOrWhiteSpace(p.Model))
            .SelectMany(p => UpdatePolicy.UsedOptions(_host.Servers.ArgumentsFor(p))).Distinct().ToList();

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task CheckOptions() => CheckOptionsAsync(notify: false);

    /// <summary>
    /// Checks each server's options against `gufo serve &lt;kind&gt; --help` of the installed Gufo (run after every
    /// update and rollback, and from Settings > Updates), so an option a new version dropped shows before a start fails.
    /// </summary>
    public async Task CheckOptionsAsync(bool notify)
    {
        if (!_host.Cli.Exists) { OptionsText = ""; return; }
        var problems = new List<OptionProblem>();
        var helps = new Dictionary<string, HashSet<string>>();
        try
        {
            foreach (var p in _host.Settings.Servers.Where(p => !string.IsNullOrWhiteSpace(p.Model)).ToList())
            {
                var args = await Task.Run(() => _host.Servers.ArgumentsFor(p));
                var cmd = UpdatePolicy.HelpCommandFor(args);
                var key = string.Join(" ", cmd);
                if (!helps.TryGetValue(key, out var listed))
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    var r = await _host.Cli.RunAsync(cmd, null, cts.Token);
                    helps[key] = listed = UpdatePolicy.HelpOptions(r.Output);
                }
                problems.AddRange(UpdatePolicy.Unknown(UpdatePolicy.UsedOptions(args), listed).Select(o => new OptionProblem(p.Name, o)));
            }
        }
        catch (Exception e) { OptionsText = "Couldn't check the servers' options: " + ErrorHints.Explain(e); OptionsProblem = false; return; }
        var version = _installedVersion is null ? "this Gufo" : $"Gufo {_installedVersion}";
        OptionsProblem = problems.Count > 0;
        OptionsText = problems.Count == 0
            ? $"All your servers' options work with {version} (checked {DateTime.Now:HH:mm})."
            : $"{version} doesn't list these options your servers use, so they may not start:\n{UpdatePolicy.Describe(problems)}\n" +
              "Change them on each server's Settings page (Extra options), or roll back.";
        if (notify && problems.Count > 0) _host.RaiseNotify("Check your server options", $"{version} doesn't list some options your servers use. See Settings > Updates.", problem: true, page: Pages.Updates);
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

    private async Task RunAsync(string what, Func<IProgress<UpdateProgress>, CancellationToken, Task<BackupInfo?>> work, bool quiet = false)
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
            var previous = await work(progress, _cts.Token);
            AppendLog($"{DateTime.Now:HH:mm:ss}  Done.\n");
            _host.RaiseNotify("Gufo updated", StepText, page: Pages.Updates);
            if (previous is not null) { SpeedDropText = ""; _pendingInstalled = previous; }
        }
        catch (UpdateUndoneException)
        {
            StepText = "Cancelled. The previous Gufo is back. Servers that were running were stopped and started again; the log below has the details.";
            AppendLog("Cancelled.\n");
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
            if (quiet) _host.RaiseNotify("Gufo update not installed", StepText, problem: true, page: Pages.Updates); else Shell.Error(StepText);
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
            if (_pendingInstalled is { } installed) { _pendingInstalled = null; GufoInstalled?.Invoke(installed); }
            await CheckOptionsAsync(notify: true);
        }
    }

    private void ClearLog(string first) { _log.Clear(); _log.AppendLine(first); LogText = _log.Text; }

    private void AppendLog(string text)
    {
        System.Windows.Application.Current.Dispatcher.BeginInvoke(() => { _log.Append(text); LogText = _log.Text; });
    }
}
