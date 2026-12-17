using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace GufoManager.Core.Updates;

public sealed record DownloadProgress(long Done, long Total);

/// <summary>Downloads a release ZIP (resuming partial downloads) and checks its SHA-256.</summary>
public static class ReleaseDownloader
{
    public static string DefaultCacheDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GufoManager", "downloads");

    /// <summary>The checksum to trust: GitHub's asset digest and the published .sha256 file, which must agree.</summary>
    public static async Task<string> ExpectedSha256Async(GufoRelease r, CancellationToken ct)
    {
        if (r.Zip is null) throw new InvalidOperationException($"Release {r.Tag} has no Windows build.");
        string? fromFile = null;
        if (r.ZipChecksumFile is not null)
        {
            var text = await GitHubReleases.Http.GetStringAsync(r.ZipChecksumFile.Url, ct).ConfigureAwait(false);
            fromFile = ParseChecksumFile(text, r.Zip.Name);
        }
        var fromApi = r.Zip.Sha256;
        if (fromApi is not null && fromFile is not null && fromApi != fromFile)
            throw new InvalidDataException("The release's two published checksums disagree. Not installing it.");
        return fromApi ?? fromFile ?? throw new InvalidDataException(
            $"Release {r.Tag} publishes no checksum for {r.Zip.Name}, so the download can't be verified.");
    }

    /// <summary>Reads "&lt;sha256&gt;  &lt;file name&gt;" lines; with one bare hash, returns that.</summary>
    public static string? ParseChecksumFile(string text, string fileName)
    {
        string? only = null; int count = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var parts = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            var hash = parts[0].ToLowerInvariant();
            if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) continue;
            count++; only = hash;
            if (parts.Length > 1 && parts[1].TrimStart('*').Trim().Equals(fileName, StringComparison.OrdinalIgnoreCase)) return hash;
        }
        return count == 1 ? only : null;
    }

    public static async Task<string> Sha256OfFileAsync(string path, CancellationToken ct = default)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
        var hash = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>Downloads the release's ZIP into <paramref name="cacheDir"/> and returns its verified path.</summary>
    public static async Task<string> DownloadAsync(GufoRelease r, string cacheDir, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        var asset = r.Zip ?? throw new InvalidOperationException($"Release {r.Tag} has no Windows build.");
        var expected = await ExpectedSha256Async(r, ct).ConfigureAwait(false);
        return await DownloadAssetAsync(asset, expected, cacheDir, progress, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 0.59.4: where a release file is saved. The name comes from GitHub's API, so it must be a plain file name: no
    /// folder parts, no "..", no characters Windows can't take, a .zip or .exe, and the path must stay in the folder.
    /// </summary>
    public static string SafeDownloadPath(string folder, string name)
    {
        bool plain = name.Length is > 0 and <= 200 && name == Path.GetFileName(name) && !name.Contains("..", StringComparison.Ordinal) &&
            name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.Trim() == name && !name.EndsWith('.') &&
            (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var dest = plain ? Path.GetFullPath(Path.Combine(root, name)) : "";
        if (!plain || !dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"The release file \"{name}\" doesn't have a plain .zip or .exe name, so it wasn't downloaded.");
        return dest;
    }

    /// <summary>Downloads one release file into <paramref name="cacheDir"/> (resuming a partial download) and returns its path once its SHA-256 is <paramref name="expected"/>.</summary>
    public static async Task<string> DownloadAssetAsync(ReleaseAsset asset, string expected, string cacheDir, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        var dest = SafeDownloadPath(cacheDir, asset.Name);
        Directory.CreateDirectory(cacheDir);

        if (File.Exists(dest) && await Sha256OfFileAsync(dest, ct).ConfigureAwait(false) == expected)
        {
            progress?.Report(new DownloadProgress(asset.Size, asset.Size));
            return dest;
        }

        var partial = dest + ".partial";
        for (int attempt = 0; attempt < 2; attempt++)
        {
            long have = File.Exists(partial) ? new FileInfo(partial).Length : 0;
            if (asset.Size > 0 && have > asset.Size) { File.Delete(partial); have = 0; }

            using var req = new HttpRequestMessage(HttpMethod.Get, asset.Url);
            if (have > 0) req.Headers.Range = new RangeHeaderValue(have, null);
            using var resp = await GitHubReleases.Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) { File.Delete(partial); continue; }
            resp.EnsureSuccessStatusCode();
            bool resumed = have > 0 && resp.StatusCode == HttpStatusCode.PartialContent;
            if (!resumed) have = 0;
            long total = asset.Size > 0 ? asset.Size : have + (resp.Content.Headers.ContentLength ?? 0);

            await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var fs = new FileStream(partial, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true))
            {
                var buf = new byte[1 << 20];
                long done = have; var lastReport = DateTime.MinValue;
                int n;
                while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    done += n;
                    if (DateTime.UtcNow - lastReport > TimeSpan.FromMilliseconds(250))
                    {
                        progress?.Report(new DownloadProgress(done, total));
                        lastReport = DateTime.UtcNow;
                    }
                }
                progress?.Report(new DownloadProgress(done, total));
            }

            var actual = await Sha256OfFileAsync(partial, ct).ConfigureAwait(false);
            if (actual == expected)
            {
                File.Move(partial, dest, overwrite: true);
                return dest;
            }
            // A corrupt partial file: start once more from scratch.
            File.Delete(partial);
        }
        throw new InvalidDataException($"The download of {asset.Name} doesn't match its published checksum.");
    }
}
