using GufoManager.Core.Updates;

namespace GufoManager.Tests;

/// <summary>0.17.0: Gufo Manager's own update check.</summary>
public class AppUpdateTests
{
    private const string Sum = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static string Release(string tag = "v0.18.0", bool draft = false, bool pre = false, string? digest = "sha256:" + Sum,
                                  string setupUrl = "https://github.com/HanYolo1/GufoManager/releases/download/v0.18.0/GufoManager-v0.18.0-setup.exe",
                                  string sumUrl = "https://github.com/x/sum") => $$"""
        {"tag_name":"{{tag}}","name":"{{tag}}: something","draft":{{(draft ? "true" : "false")}},"prerelease":{{(pre ? "true" : "false")}},
         "body":"notes","html_url":"https://github.com/HanYolo1/GufoManager/releases/tag/{{tag}}",
         "assets":[
          {"name":"GufoManager-v0.18.0-win-x64.zip","browser_download_url":"https://github.com/x/zip","size":10,"digest":null},
          {"name":"GufoManager-v0.18.0-setup.exe","browser_download_url":"{{setupUrl}}","size":45000000,"digest":{{(digest is null ? "null" : $"\"{digest}\"")}}},
          {"name":"GufoManager-v0.18.0-setup.exe.sha256","browser_download_url":"{{sumUrl}}","size":100}
         ]}
        """;

    [Fact]
    public void ReadsTheLatestRelease()
    {
        var r = AppUpdate.ParseLatest(Release())!;
        Assert.Equal("0.18.0", r.VersionText);
        Assert.Equal(new Version(0, 18, 0), r.Version);
        Assert.Equal("GufoManager-v0.18.0-setup.exe", r.Setup.Name);
        Assert.Equal(Sum, r.Setup.Sha256);
        Assert.Equal("GufoManager-v0.18.0-setup.exe.sha256", r.SetupChecksum!.Name);
    }

    [Fact]
    public void A_checksum_from_anywhere_but_GitHub_isnt_used()
    {
        var r = AppUpdate.ParseLatest(Release(sumUrl: "https://github.com.evil.example/x/sum"))!;
        Assert.Null(r.SetupChecksum);
        Assert.Throws<InvalidDataException>(() => AppUpdate.ExpectedSha256(r, null));
    }

    [Fact]
    public void IgnoresDraftsPrereleasesAndOddReleases()
    {
        Assert.Null(AppUpdate.ParseLatest(Release(draft: true)));
        Assert.Null(AppUpdate.ParseLatest(Release(pre: true)));
        Assert.Null(AppUpdate.ParseLatest(Release(tag: "nightly")));
        Assert.Null(AppUpdate.ParseLatest(Release(setupUrl: "https://example.com/GufoManager-v0.18.0-setup.exe")));
        Assert.Null(AppUpdate.ParseLatest("""{"tag_name":"v0.18.0","assets":[]}"""));
        Assert.Null(AppUpdate.ParseLatest("[]"));
    }

    [Fact]
    public void OnlyNewerVersionsAreOffered()
    {
        var r = AppUpdate.ParseLatest(Release())!;
        Assert.True(AppUpdate.IsNewer(r, new Version(0, 17, 0)));
        Assert.False(AppUpdate.IsNewer(r, new Version(0, 18, 0)));
        Assert.False(AppUpdate.IsNewer(r, new Version(1, 0, 0)));
        Assert.False(AppUpdate.IsNewer(null, new Version(0, 17, 0)));
    }

    [Fact]
    public void ChecksAtMostOnceADay()
    {
        var now = new DateTimeOffset(2026, 12, 7, 15, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 7, 15, 0, 0)));
        Assert.True(AppUpdate.DueForCheck(null, now));
        Assert.False(AppUpdate.DueForCheck(now.AddHours(-5), now));
        Assert.True(AppUpdate.DueForCheck(now.AddDays(-1), now));
        Assert.True(AppUpdate.DueForCheck(now.AddHours(3), now));   // a clock set back: check again
    }

    [Fact]
    public void TheChecksumFileIsRequiredAndMustAgreeWithGitHub()
    {
        var r = AppUpdate.ParseLatest(Release())!;
        Assert.Equal(Sum, AppUpdate.ExpectedSha256(r, $"{Sum}  GufoManager-v0.18.0-setup.exe\n"));
        Assert.Throws<InvalidDataException>(() => AppUpdate.ExpectedSha256(r, null));
        Assert.Throws<InvalidDataException>(() => AppUpdate.ExpectedSha256(r, "not a checksum"));
        Assert.Throws<InvalidDataException>(() => AppUpdate.ExpectedSha256(r, new string('f', 64) + "  GufoManager-v0.18.0-setup.exe"));
        var noDigest = AppUpdate.ParseLatest(Release(digest: null))!;
        Assert.Equal(Sum, AppUpdate.ExpectedSha256(noDigest, Sum));
    }

    [Fact]
    public void RemovesOnlyOldSetups()
    {
        var dir = Directory.CreateTempSubdirectory("gm-appupdate").FullName;
        try
        {
            foreach (var f in new[] { "GufoManager-v0.16.0-setup.exe", "GufoManager-v0.17.0-setup.exe.partial", "GufoManager-v0.18.0-setup.exe", "gufo-v0.41.0-windows-x86_64.zip", "notes.txt" })
                File.WriteAllText(Path.Combine(dir, f), "x");
            AppUpdate.RemoveOldSetups(dir, keep: "GufoManager-v0.18.0-setup.exe");
            Assert.Equal(new[] { "GufoManager-v0.18.0-setup.exe", "gufo-v0.41.0-windows-x86_64.zip", "notes.txt" },
                         Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void SetupStartsTheAppAgainWithoutTheWizard()
    {
        Assert.Contains("/SILENT", AppUpdate.SetupArguments);
        Assert.Contains("/RESTARTAPP=1", AppUpdate.SetupArguments);
        var iss = File.ReadAllText(Path.Combine(RepoRoot(), "installer", "GufoManager.iss"));
        Assert.Contains("Check: RestartApp", iss);
        Assert.Contains("{param:RESTARTAPP|0}", iss);
    }

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "GufoManager.sln"))) return d.FullName;
        throw new DirectoryNotFoundException("GufoManager.sln not found");
    }
}
