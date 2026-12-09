using System.Security.Cryptography;
using System.Text.Json;
using GufoManager.Core.Servers;

namespace GufoManager.Core.Models;

/// <summary>One file of an experimental model: where it is in the repository, its size and its SHA-256.</summary>
public sealed record ExperimentalFile(string Path, long Bytes, string Sha256)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// A model that isn't in Gufo's catalog but was tested to load with a Gufo version (0.26.0). Not provided
/// or supported by Gufo, and not covered by Gufo's quality reports. Its files go into the folder of the
/// user's own GGUF files, and it runs as a hand-picked GGUF on a server of its own.
/// </summary>
public sealed record ExperimentalModel(
    string Id, string Name, string Description, ServerKind Kind, string Repo, string Revision, string Folder,
    IReadOnlyList<ExperimentalFile> Files, int Context, bool Mtp, string TestedWith, string Tested, string Notes,
    string SupersededBy = "")
{
    /// <summary>
    /// Gufo's own build of the same model when the catalog has it (0.29.0): then this entry isn't offered any more,
    /// and a copy already downloaded only says so. Null when it has none or the catalog lacks it.
    /// </summary>
    public Gufo.CatalogModel? OfficialIn(Gufo.ModelCatalog? catalog) =>
        SupersededBy.Length == 0 ? null : catalog?.Find(SupersededBy);

    public long Bytes => Files.Sum(f => f.Bytes);
    public string Url(ExperimentalFile f) => $"https://huggingface.co/{Repo}/resolve/{Revision}/{f.Path}";
    public string PageUrl => $"https://huggingface.co/{Repo}/tree/{Revision}";
    public string Dir(string ggufDir) => System.IO.Path.Combine(ggufDir, Folder);
    public string FilePath(string ggufDir, ExperimentalFile f) => System.IO.Path.Combine(Dir(ggufDir), f.Name);
    /// <summary>What a server's model is set to: the first file (Gufo finds the other parts of a split file).</summary>
    public string ModelPath(string ggufDir) => FilePath(ggufDir, Files[0]);
}

public enum ExperimentalState { NotDownloaded, Partial, Downloaded }

/// <summary>The list of experimental models (experimental-models.json, built into the app) and their files on disk.</summary>
public static class ExperimentalModels
{
    public const string Label = "Experimental: not in Gufo's catalog, not covered by Gufo's quality reports";

    private sealed record FileDto(string Path, long Bytes, string Sha256);
    private sealed record ModelDto(string Id, string Name, string Description, string Kind, string Repo, string Revision, string Folder,
        List<FileDto> Files, int Context, bool Mtp, string TestedWith, string Tested, string? Notes, string? SupersededBy = null);
    private sealed record ListDto(string? About, List<ModelDto> Models);

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip };

    private static readonly Lazy<IReadOnlyList<ExperimentalModel>> BuiltIn = new(() =>
    {
        using var s = typeof(ExperimentalModels).Assembly.GetManifestResourceStream("GufoManager.Core.Models.experimental-models.json")
            ?? throw new InvalidOperationException("experimental-models.json isn't built into the app");
        using var r = new StreamReader(s);
        return Parse(r.ReadToEnd());
    });

    /// <summary>The entries built into this version of Gufo Manager.</summary>
    public static IReadOnlyList<ExperimentalModel> All => BuiltIn.Value;

    /// <summary>Reads the list, checking each entry so a mistake in the file fails loudly (and in the tests).</summary>
    public static IReadOnlyList<ExperimentalModel> Parse(string json)
    {
        var dto = JsonSerializer.Deserialize<ListDto>(json, Json) ?? throw new FormatException("empty list");
        var list = new List<ExperimentalModel>();
        foreach (var m in dto.Models ?? new())
        {
            if (string.IsNullOrWhiteSpace(m.Id) || string.IsNullOrWhiteSpace(m.Name)) throw new FormatException("an entry has no id or name");
            if (ServerKinds.Parse(m.Kind) is not { } kind) throw new FormatException($"{m.Id}: unknown kind {m.Kind}");
            if (string.IsNullOrWhiteSpace(m.Repo) || !System.Text.RegularExpressions.Regex.IsMatch(m.Revision ?? "", "^[0-9a-f]{40}$"))
                throw new FormatException($"{m.Id}: needs a repository and a full commit revision");
            if (string.IsNullOrWhiteSpace(m.Folder) || m.Folder.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || m.Folder.Contains(".."))
                throw new FormatException($"{m.Id}: bad folder name");
            if (m.Files is not { Count: > 0 }) throw new FormatException($"{m.Id}: no files");
            foreach (var f in m.Files)
            {
                if (f.Bytes <= 0 || !System.Text.RegularExpressions.Regex.IsMatch(f.Sha256 ?? "", "^[0-9a-f]{64}$"))
                    throw new FormatException($"{m.Id}: {f.Path} needs its size and SHA-256");
                if (!f.Path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) || f.Path.Contains(".."))
                    throw new FormatException($"{m.Id}: {f.Path} isn't a GGUF file in the repository");
            }
            list.Add(new ExperimentalModel(m.Id, m.Name, m.Description ?? "", kind, m.Repo, m.Revision!, m.Folder,
                m.Files.Select(f => new ExperimentalFile(f.Path, f.Bytes, f.Sha256)).ToList(), m.Context, m.Mtp,
                m.TestedWith ?? "", m.Tested ?? "", m.Notes ?? "", m.SupersededBy?.Trim() ?? ""));
        }
        if (list.GroupBy(m => m.Id, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) throw new FormatException("two entries share an id");
        return list;
    }

    /// <summary>Whether its files are all there with the right sizes (the SHA-256 is checked after a download and on request).</summary>
    public static ExperimentalState State(ExperimentalModel m, string ggufDir)
    {
        int whole = 0, any = 0;
        foreach (var f in m.Files)
        {
            var path = m.FilePath(ggufDir, f);
            var fi = new FileInfo(path);
            if (fi.Exists && fi.Length == f.Bytes) whole++;
            if (fi.Exists || File.Exists(path + PartSuffix)) any++;
        }
        return whole == m.Files.Count ? ExperimentalState.Downloaded : any > 0 ? ExperimentalState.Partial : ExperimentalState.NotDownloaded;
    }

    /// <summary>The experimental model a server's model path points at, if any.</summary>
    public static ExperimentalModel? ForModelPath(string model, string ggufDir, IEnumerable<ExperimentalModel>? list = null)
    {
        if (!ServerArgs.IsGgufPath(model)) return null;
        var full = Normalize(model);
        return (list ?? All).FirstOrDefault(m => m.Files.Any(f => string.Equals(Normalize(m.FilePath(ggufDir, f)), full, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// The experimental model a GGUF path is one of the files of, by file name wherever the file is (for labels:
    /// the file names carry the repository's quantization, so they don't clash with Gufo's own files).
    /// </summary>
    public static ExperimentalModel? ForFileName(string model, IEnumerable<ExperimentalModel>? list = null)
    {
        if (!ServerArgs.IsGgufPath(model)) return null;
        var name = System.IO.Path.GetFileName(model.Trim());
        return (list ?? All).FirstOrDefault(m => m.Files.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)));
    }

    private static string Normalize(string p)
    {
        try { return System.IO.Path.GetFullPath(p.Trim()); } catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return p.Trim(); }
    }

    public const string PartSuffix = ".part";

    /// <summary>Progress of a download or check: bytes done and in all, and the file it's on.</summary>
    public readonly record struct Progress(long Done, long Total, string File, bool Checking);

    /// <summary>
    /// Downloads the model's files from Hugging Face at the pinned revision into its folder, resuming an
    /// unfinished file, and checks each against its SHA-256 before it gets its real name. A file that's
    /// already there is checked instead of downloaded again. Throws on a wrong size or SHA-256 (the bad file
    /// is deleted) and on cancelling (the unfinished file is kept, to resume).
    /// </summary>
    public static async Task DownloadAsync(ExperimentalModel m, string ggufDir, HttpClient http, IProgress<Progress>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(m.Dir(ggufDir));
        long before = 0;
        foreach (var f in m.Files)
        {
            var target = m.FilePath(ggufDir, f);
            var fi = new FileInfo(target);
            if (fi.Exists && fi.Length == f.Bytes)
            {
                var have = await HashFileAsync(target, b => progress?.Report(new(before + b, m.Bytes, f.Name, true)), ct);
                if (have == f.Sha256) { before += f.Bytes; continue; }
                File.Delete(target);
            }
            else if (fi.Exists) File.Delete(target);

            var part = target + PartSuffix;
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long done = 0;
            if (File.Exists(part))
            {
                if (new FileInfo(part).Length > f.Bytes) File.Delete(part);
                else done = await HashIntoAsync(part, sha, b => progress?.Report(new(before + b, m.Bytes, f.Name, true)), ct);
            }
            using (var req = new HttpRequestMessage(HttpMethod.Get, m.Url(f)))
            {
                if (done > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(done, null);
                using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                if (done > 0 && resp.StatusCode == System.Net.HttpStatusCode.OK)
                {
                    // The server sent the whole file: start again.
                    done = 0; sha.GetHashAndReset();
                    File.Delete(part);
                }
                resp.EnsureSuccessStatusCode();
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var dst = new FileStream(part, FileMode.Append, FileAccess.Write, FileShare.Read, 1 << 20, useAsync: true);
                var buf = new byte[1 << 20];
                int n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    if (done + n > f.Bytes) throw new InvalidDataException($"{f.Name} is bigger than the {f.Bytes:N0} bytes it should be.");
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    sha.AppendData(buf, 0, n);
                    done += n;
                    progress?.Report(new(before + done, m.Bytes, f.Name, false));
                }
            }
            var got = Convert.ToHexStringLower(sha.GetHashAndReset());
            if (done != f.Bytes || got != f.Sha256)
            {
                File.Delete(part);
                throw new InvalidDataException(done != f.Bytes
                    ? $"{f.Name} stopped at {done:N0} of {f.Bytes:N0} bytes. Download it again."
                    : $"{f.Name} doesn't match its published SHA-256 and was deleted.\nExpected {f.Sha256}\nGot      {got}");
            }
            File.Move(part, target, overwrite: true);
            before += f.Bytes;
        }
    }

    /// <summary>Checks every file against its SHA-256. Returns the problems (empty: all fine).</summary>
    public static async Task<List<string>> CheckAsync(ExperimentalModel m, string ggufDir, IProgress<Progress>? progress, CancellationToken ct)
    {
        var problems = new List<string>();
        long before = 0;
        foreach (var f in m.Files)
        {
            var path = m.FilePath(ggufDir, f);
            var fi = new FileInfo(path);
            if (!fi.Exists) problems.Add($"{f.Name} is missing");
            else if (fi.Length != f.Bytes) problems.Add($"{f.Name} has {fi.Length:N0} bytes, not {f.Bytes:N0}");
            else if (await HashFileAsync(path, b => progress?.Report(new(before + b, m.Bytes, f.Name, true)), ct) != f.Sha256)
                problems.Add($"{f.Name} doesn't match its published SHA-256");
            before += f.Bytes;
        }
        return problems;
    }

    public static async Task<string> HashFileAsync(string path, Action<long>? onBytes, CancellationToken ct)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await HashIntoAsync(path, sha, onBytes, ct);
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    private static async Task<long> HashIntoAsync(string path, IncrementalHash sha, Action<long>? onBytes, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
        var buf = new byte[1 << 20];
        long total = 0;
        int n;
        while ((n = await fs.ReadAsync(buf, ct)) > 0)
        {
            sha.AppendData(buf, 0, n);
            total += n;
            if ((total & ((1 << 28) - 1)) < n) onBytes?.Invoke(total);   // about every 256 MB
        }
        onBytes?.Invoke(total);
        return total;
    }

    /// <summary>Deletes the model's files (and unfinished ones) and its folder if that's left empty.</summary>
    public static void Remove(ExperimentalModel m, string ggufDir)
    {
        foreach (var f in m.Files)
        {
            var p = m.FilePath(ggufDir, f);
            if (File.Exists(p)) File.Delete(p);
            if (File.Exists(p + PartSuffix)) File.Delete(p + PartSuffix);
        }
        var dir = m.Dir(ggufDir);
        if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
    }
}
