using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using GufoManager.Core.Gufo;

namespace GufoManager.Core.Updates;

public sealed record ReleaseAsset(string Name, string Url, long Size, string? Sha256);

public sealed record GufoRelease(
    string Tag, string Name, DateTimeOffset? Published, bool Prerelease, string Notes, string HtmlUrl,
    ReleaseAsset? Zip, ReleaseAsset? ZipChecksumFile)
{
    public Version? Version => GufoCli.ParseVersionNumber(Tag);
    public string VersionText => Tag.TrimStart('v', 'V');

    /// <summary>Release notes lines flagged as breaking changes (under a BREAKING CHANGES heading).</summary>
    public IReadOnlyList<string> BreakingChanges => GitHubReleases.ExtractBreaking(Notes);
}

/// <summary>Reads Gufo releases from GitHub (public API, no sign-in).</summary>
public sealed partial class GitHubReleases
{
    public static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GufoManager", "1.0"));
        return h;
    }

    public async Task<List<GufoRelease>> ListAsync(string repo, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases?per_page=15");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
        if ((int)resp.StatusCode == 403 || (int)resp.StatusCode == 429)
            throw new HttpRequestException("GitHub is limiting requests from this network right now. Try again in an hour.");
        resp.EnsureSuccessStatusCode();
        return Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    public static List<GufoRelease> Parse(string json)
    {
        var list = new List<GufoRelease>();
        using var doc = JsonDocument.Parse(json);
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) continue;
            ReleaseAsset? zip = null, sum = null;
            if (r.TryGetProperty("assets", out var assets))
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.GetProperty("name").GetString() ?? "";
                    var asset = new ReleaseAsset(
                        name,
                        a.GetProperty("browser_download_url").GetString() ?? "",
                        a.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0,
                        ParseDigest(a.TryGetProperty("digest", out var dg) ? dg.GetString() : null));
                    if (WindowsZipRegex().IsMatch(name)) zip = asset;
                    else if (name.EndsWith("-windows-x86_64.zip.sha256", StringComparison.OrdinalIgnoreCase)) sum = asset;
                }
            }
            list.Add(new GufoRelease(
                r.GetProperty("tag_name").GetString() ?? "",
                r.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                r.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(p.GetString(), out var pub) ? pub : null,
                r.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True,
                r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
                r.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "",
                zip, sum));
        }
        return list;
    }

    /// <summary>The newest release with a Windows build.</summary>
    public static GufoRelease? Latest(IEnumerable<GufoRelease> releases, bool includePrereleases) =>
        releases.Where(r => r.Zip is not null && (includePrereleases || !r.Prerelease) && r.Version is not null)
                .OrderByDescending(r => r.Version).ThenByDescending(r => r.Published).FirstOrDefault();

    public static string? ParseDigest(string? digest)
    {
        if (string.IsNullOrEmpty(digest)) return null;
        const string prefix = "sha256:";
        return digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? digest[prefix.Length..].ToLowerInvariant() : null;
    }

    public static List<string> ExtractBreaking(string notes)
    {
        var result = new List<string>();
        bool inSection = false;
        foreach (var raw in notes.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith('#'))
            {
                inSection = line.Contains("BREAKING", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (inSection && line.TrimStart().StartsWith('*'))
                result.Add(CleanMarkdown(line.TrimStart().TrimStart('*').Trim()));
        }
        return result;
    }

    /// <summary>Strips links and emphasis so release notes read as plain text.</summary>
    public static string CleanMarkdown(string s)
    {
        s = LinkRegex().Replace(s, "$1");
        s = s.Replace("**", "").Replace("`", "");
        s = EmptyParensRegex().Replace(s, "");
        return s.Trim();
    }

    public static string NotesAsText(string notes)
    {
        var lines = notes.Split('\n').Select(l => l.TrimEnd('\r'));
        var outp = new List<string>();
        foreach (var l in lines)
        {
            var t = l.TrimStart();
            if (t.StartsWith('#')) { var h = CleanMarkdown(t.TrimStart('#').Trim()); outp.Add(""); outp.Add(h.ToUpperInvariant()); continue; }
            if (t.StartsWith('*')) { outp.Add("  • " + CleanMarkdown(t.TrimStart('*').Trim())); continue; }
            outp.Add(CleanMarkdown(l));
        }
        return string.Join("\r\n", outp).Trim();
    }

    /// <summary>
    /// The release notes as display lines, marking headings and the lines of a BREAKING CHANGES
    /// section (so they can be highlighted).
    /// </summary>
    public static List<NoteLine> NoteLines(string? notes)
    {
        var result = new List<NoteLine>();
        bool inBreaking = false;
        foreach (var raw in (notes ?? "").Split('\n').Select(l => l.TrimEnd('\r')))
        {
            var t = raw.TrimStart();
            if (t.StartsWith('#'))
            {
                var h = CleanMarkdown(t.TrimStart('#').Trim());
                inBreaking = h.Contains("BREAKING", StringComparison.OrdinalIgnoreCase);
                if (result.Count > 0) result.Add(new NoteLine("", false, false));
                result.Add(new NoteLine(h, true, inBreaking));
                continue;
            }
            if (t.Length == 0) continue;   // spacing comes from the blank line before each heading
            var text = t.StartsWith('*') || t.StartsWith('-') ? "\u2022 " + CleanMarkdown(t[1..].Trim()) : CleanMarkdown(raw);
            result.Add(new NoteLine(text, false, inBreaking));
        }
        while (result.Count > 0 && result[^1].Text.Length == 0) result.RemoveAt(result.Count - 1);
        return result;
    }

    [GeneratedRegex(@"^gufo-v?\d[^/\\]*-windows-x86_64\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex WindowsZipRegex();
    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex LinkRegex();
    [GeneratedRegex(@"\(\s*\)")]
    private static partial Regex EmptyParensRegex();
}

public sealed record NoteLine(string Text, bool IsHeading, bool IsBreaking);
