using System.Net.Http.Headers;
using System.Text.Json;
using GufoManager.Core.Gufo;

namespace GufoManager.Core.Updates;

/// <summary>A Gufo Manager release: its setup program and the setup's .sha256 file.</summary>
public sealed record AppRelease(string Tag, string Name, string Notes, string HtmlUrl, ReleaseAsset Setup, ReleaseAsset? SetupChecksum)
{
    public Version? Version => GufoCli.ParseVersionNumber(Tag);
    public string VersionText => Tag.TrimStart('v', 'V');
}

/// <summary>
/// 0.17.0: Gufo Manager's own updates. Checks GitHub's latest release (no sign-in), at most once a calendar day;
/// downloads the setup program only when asked, and only runs it once its SHA-256 matches the published sum.
/// </summary>
public static class AppUpdate
{
    public const string Repo = "HanYolo1/GufoManager";
    public static string ReleasesPage => $"https://github.com/{Repo}/releases";

    /// <summary>Due when never checked, or last checked on an earlier day (local time).</summary>
    public static bool DueForCheck(DateTimeOffset? lastCheck, DateTimeOffset now) =>
        lastCheck is null || lastCheck.Value.ToLocalTime().Date != now.ToLocalTime().Date || lastCheck > now;

    /// <summary>A release newer than <paramref name="current"/> with a setup program.</summary>
    public static bool IsNewer(AppRelease? r, Version current) => r?.Version is { } v && v > current;

    /// <summary>Reads GitHub's "latest release" answer: null for a draft, a pre-release, or one without a setup program.</summary>
    public static AppRelease? ParseLatest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (r.ValueKind != JsonValueKind.Object) return null;
        if (r.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
        if (r.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) return null;
        ReleaseAsset? setup = null, sum = null;
        if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var asset = new ReleaseAsset(name,
                    a.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "",
                    a.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number ? sz.GetInt64() : 0,
                    GitHubReleases.ParseDigest(a.TryGetProperty("digest", out var dg) ? dg.GetString() : null));
                if (IsSetupName(name)) setup = asset;
                else if (name.EndsWith("-setup.exe.sha256", StringComparison.OrdinalIgnoreCase) && name.StartsWith("GufoManager-", StringComparison.OrdinalIgnoreCase)) sum = asset;
            }
        if (setup is null || !setup.Url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) return null;
        // 0.65.3: the checksum too; without one, the download is refused (ExpectedSha256).
        if (sum is not null && !sum.Url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) sum = null;
        var tag = r.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        if (GufoCli.ParseVersionNumber(tag) is null) return null;
        return new AppRelease(tag,
            r.TryGetProperty("name", out var nm) ? nm.GetString() ?? tag : tag,
            r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
            r.TryGetProperty("html_url", out var h) ? h.GetString() ?? ReleasesPage : ReleasesPage,
            setup, sum);
    }

    public static bool IsSetupName(string name) =>
        name.StartsWith("GufoManager-v", StringComparison.OrdinalIgnoreCase) && name.EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The latest release, or null when there is none or GitHub can't be asked right now (offline, rate limit):
    /// the check stays quiet then.
    /// </summary>
    public static async Task<AppRelease?> LatestAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var resp = await GitHubReleases.Http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            return ParseLatest(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>
    /// The sum to trust for the setup program: the .sha256 file is required; GitHub's own digest, when given,
    /// must agree with it.
    /// </summary>
    public static string ExpectedSha256(AppRelease r, string? checksumFileText)
    {
        var fromFile = checksumFileText is null ? null : ReleaseDownloader.ParseChecksumFile(checksumFileText, r.Setup.Name);
        if (fromFile is null)
            throw new InvalidDataException($"Gufo Manager {r.VersionText} publishes no checksum for {r.Setup.Name}, so the download can't be checked. Not installing it.");
        if (r.Setup.Sha256 is { } api && api != fromFile)
            throw new InvalidDataException("The release's two published checksums disagree. Not installing it.");
        return fromFile;
    }

    /// <summary>Downloads the setup program, checks its SHA-256, removes older downloaded setups, and returns its path.</summary>
    public static async Task<string> DownloadAsync(AppRelease r, string folder, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        string? text = r.SetupChecksum is null ? null : await GitHubReleases.Http.GetStringAsync(r.SetupChecksum.Url, ct).ConfigureAwait(false);
        var expected = ExpectedSha256(r, text);
        var path = await ReleaseDownloader.DownloadAssetAsync(r.Setup, expected, folder, progress, ct).ConfigureAwait(false);
        RemoveOldSetups(folder, keep: r.Setup.Name);
        return path;
    }

    /// <summary>Deletes Gufo Manager setup programs downloaded earlier (never other files).</summary>
    public static void RemoveOldSetups(string folder, string? keep)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var f in Directory.EnumerateFiles(folder, "GufoManager-v*-setup.exe*"))
        {
            var name = Path.GetFileName(f);
            if (keep is not null && (name.Equals(keep, StringComparison.OrdinalIgnoreCase) || name.Equals(keep + ".partial", StringComparison.OrdinalIgnoreCase))) continue;
            try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The setup's arguments: a progress window but no wizard, and Gufo Manager started again afterwards.</summary>
    public const string SetupArguments = "/SILENT /SUPPRESSMSGBOXES /NORESTART /RESTARTAPP=1";
}
