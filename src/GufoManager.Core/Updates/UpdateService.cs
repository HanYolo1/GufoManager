using System.Text.RegularExpressions;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;

namespace GufoManager.Core.Updates;

public sealed record UpdateCheck(GufoVersion? Installed, GufoRelease? Latest, IReadOnlyList<GufoRelease> Releases)
{
    public bool UpdateAvailable =>
        Latest?.Version is { } l && (Installed?.Parsed is not { } i || l > i);
}

public sealed record UpdateProgress(string Step, double? Fraction = null, string? Detail = null);

public sealed record LocalZipCheck(string Path, string? Version, string? ExpectedSha256, string ActualSha256, string Source)
{
    public bool Verified => ExpectedSha256 is not null && ExpectedSha256 == ActualSha256;
    public bool Mismatch => ExpectedSha256 is not null && ExpectedSha256 != ActualSha256;
}

/// <summary>Checks for, installs and rolls back Gufo versions, stopping and restarting servers around the swap.</summary>
public sealed partial class UpdateService
{
    private readonly Func<AppSettings> _settings;
    private readonly GufoCli _cli;
    private readonly ServerManager _servers;
    private readonly GitHubReleases _github;

    public GufoInstaller Installer { get; }

    public UpdateService(Func<AppSettings> settings, GufoCli cli, ServerManager servers, GufoInstaller? installer = null, GitHubReleases? github = null)
    {
        _settings = settings;
        _cli = cli;
        _servers = servers;
        Installer = installer ?? new GufoInstaller(settings);
        _github = github ?? new GitHubReleases();
    }

    public async Task<UpdateCheck> CheckAsync(CancellationToken ct = default)
    {
        var installed = await _cli.GetVersionAsync(ct).ConfigureAwait(false);
        var releases = await _github.ListAsync(_settings().ReleaseRepo, ct).ConfigureAwait(false);
        return new UpdateCheck(installed, GitHubReleases.Latest(releases, _settings().IncludePrereleases), releases);
    }

    /// <summary>Downloads, verifies and installs a release.</summary>
    public async Task<BackupInfo?> InstallReleaseAsync(GufoRelease release, IProgress<UpdateProgress> progress, CancellationToken ct)
    {
        if (Installer.CanUpdateHere() is { } why) throw new InvalidOperationException(why);
        progress.Report(new UpdateProgress($"Downloading {release.Zip?.Name}", 0));
        var dl = new Progress<DownloadProgress>(p => progress.Report(new UpdateProgress(
            $"Downloading {release.Zip?.Name}", p.Total > 0 ? (double)p.Done / p.Total : null,
            $"{p.Done / 1e6:N0} of {p.Total / 1e6:N0} MB")));
        var zip = await ReleaseDownloader.DownloadAsync(release, ReleaseDownloader.DefaultCacheDir, dl, ct).ConfigureAwait(false);
        progress.Report(new UpdateProgress("Download verified (SHA-256 matches the release)", 1));
        return await InstallZipAsync(zip, release.VersionText, progress, ct).ConfigureAwait(false);
    }

    /// <summary>Installs a ZIP that is already on disk (verified by the caller).</summary>
    public async Task<BackupInfo?> InstallZipAsync(string zipPath, string? expectedVersion, IProgress<UpdateProgress> progress, CancellationToken ct)
    {
        EnsureNoAdminGufo();
        if (Installer.CanUpdateHere() is { } why) throw new InvalidOperationException(why);
        progress.Report(new UpdateProgress("Unpacking into a staging folder", 0));
        await Installer.StageAsync(zipPath, new Progress<double>(f => progress.Report(new UpdateProgress("Unpacking into a staging folder", f))), ct).ConfigureAwait(false);

        progress.Report(new UpdateProgress("Testing the new version before switching"));
        var report = await Installer.ValidateStagedAsync(expectedVersion, ct).ConfigureAwait(false);
        foreach (var c in report.Checks) progress.Report(new UpdateProgress("Testing the new version before switching", null, $"{(c.Passed ? "OK  " : "FAIL")} {c.Name}: {c.Detail}"));
        if (!report.Passed) ct.ThrowIfCancellationRequested();   // 0.65.3: a cancel fails the checks; it isn't the new version's fault
        if (!report.Passed) throw new InvalidOperationException("The new version failed its checks, so nothing was changed. Your current Gufo is untouched.");

        var old = await _cli.GetVersionAsync(ct).ConfigureAwait(false);
        // 0.65.4: from here until the servers are back, nothing else starts Gufo.
        using var hold = await _servers.HoldStartsAsync().ConfigureAwait(false);
        var s = _settings();
        var processes = GufoProcesses.InFolder(GufoProcesses.List(), s.GufoDir);
        var wasRunning = s.Servers.Where(p => ServerManager.FindProcess(p, processes) is not null).ToList();
        var outside = OutsideServers.Find(processes, s.Servers);

        progress.Report(new UpdateProgress("Stopping Gufo", null, wasRunning.Count + outside.Count > 0 ? $"Servers to restart afterwards: {string.Join(", ", wasRunning.Select(p => p.Name).Concat(outside.Select(o => o.Describe())))}" : null));
        await ServerManager.StopAllGufoAsync(s.GufoDir).ConfigureAwait(false);

        BackupInfo? backup;
        try
        {
            var log = new Progress<string>(m => progress.Report(new UpdateProgress("Switching versions", null, m)));
            backup = await Installer.ApplyStagedAsync(old?.Version, report.Version ?? expectedVersion, log, ct).ConfigureAwait(false);
        }
        finally
        {
            // Whether the switch worked or was rolled back, bring the servers back.
            foreach (var p in wasRunning)
            {
                var err = hold.Start(p);
                progress.Report(new UpdateProgress("Restarting servers", null, err is null ? $"Started {p.Name}" : $"{p.Name}: {err}"));
            }
            foreach (var o in outside)
            {
                var err = OutsideServers.Restart(s, o);
                progress.Report(new UpdateProgress("Restarting servers", null, err is null ? $"Started the {o.Describe()} again (log: {OutsideServers.LogFileFor(s, o)})" : $"The {o.Describe()}: {err}"));
            }
        }
        progress.Report(new UpdateProgress($"Gufo {report.Version ?? expectedVersion} is installed", 1));
        return backup;
    }

    public async Task RollbackAsync(BackupInfo target, IProgress<UpdateProgress> progress, CancellationToken ct)
    {
        EnsureNoAdminGufo();
        var current = await _cli.GetVersionAsync(ct).ConfigureAwait(false);
        // 0.65.4: from here until the servers are back, nothing else starts Gufo.
        using var hold = await _servers.HoldStartsAsync().ConfigureAwait(false);
        var s = _settings();
        var processes = GufoProcesses.InFolder(GufoProcesses.List(), s.GufoDir);
        var wasRunning = s.Servers.Where(p => ServerManager.FindProcess(p, processes) is not null).ToList();
        var outside = OutsideServers.Find(processes, s.Servers);
        progress.Report(new UpdateProgress("Stopping Gufo"));
        await ServerManager.StopAllGufoAsync(s.GufoDir).ConfigureAwait(false);
        try
        {
            await Installer.RollbackAsync(target, current?.Version,
                new Progress<string>(m => progress.Report(new UpdateProgress("Rolling back", null, m))), ct).ConfigureAwait(false);
        }
        finally
        {
            foreach (var p in wasRunning)
            {
                var err = hold.Start(p);
                progress.Report(new UpdateProgress("Restarting servers", null, err is null ? $"Started {p.Name}" : $"{p.Name}: {err}"));
            }
            foreach (var o in outside)
            {
                var err = OutsideServers.Restart(s, o);
                progress.Report(new UpdateProgress("Restarting servers", null, err is null ? $"Started the {o.Describe()} again (log: {OutsideServers.LogFileFor(s, o)})" : $"The {o.Describe()}: {err}"));
            }
        }
        progress.Report(new UpdateProgress($"Gufo {target.Version} is the current version again", 1));
    }

    /// <summary>
    /// A gufo started from an administrator window can't be stopped from here and would keep
    /// the Gufo folder locked, so the swap would fail halfway: refuse before changing anything.
    /// </summary>
    private static void EnsureNoAdminGufo()
    {
        if (GufoProcesses.List().Any(p => !p.CanRead))
            throw new InvalidOperationException(
                "A Gufo is running as administrator (started from an admin window), and Gufo Manager can't stop it. " +
                "Close it in that window, then try again. Nothing was changed.");
    }

    /// <summary>
    /// Works out what a ZIP chosen by hand should hash to: a .sha256 file next to it, or else
    /// the GitHub release with the same file name.
    /// </summary>
    public async Task<LocalZipCheck> CheckLocalZipAsync(string zipPath, CancellationToken ct)
    {
        var name = Path.GetFileName(zipPath);
        var vm = ZipVersionRegex().Match(name);
        string? version = vm.Success ? vm.Groups[1].Value : null;
        var actual = await ReleaseDownloader.Sha256OfFileAsync(zipPath, ct).ConfigureAwait(false);

        var side = zipPath + ".sha256";
        if (File.Exists(side))
        {
            var exp = ReleaseDownloader.ParseChecksumFile(await File.ReadAllTextAsync(side, ct).ConfigureAwait(false), name);
            if (exp is not null) return new LocalZipCheck(zipPath, version, exp, actual, Path.GetFileName(side));
        }
        try
        {
            var releases = await _github.ListAsync(_settings().ReleaseRepo, ct).ConfigureAwait(false);
            var match = releases.FirstOrDefault(r => r.Zip?.Name.Equals(name, StringComparison.OrdinalIgnoreCase) == true);
            if (match is not null)
            {
                var exp = await ReleaseDownloader.ExpectedSha256Async(match, ct).ConfigureAwait(false);
                return new LocalZipCheck(zipPath, version ?? match.VersionText, exp, actual, $"GitHub release {match.Tag}");
            }
        }
        catch (HttpRequestException) { }
        return new LocalZipCheck(zipPath, version, null, actual, "no published checksum found");
    }

    [GeneratedRegex(@"gufo-v?(\d+\.\d+\.\d+[^-]*?)-windows", RegexOptions.IgnoreCase)]
    private static partial Regex ZipVersionRegex();
}
