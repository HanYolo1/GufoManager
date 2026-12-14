using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace GufoManager.Core.Models;

/// <summary>A folder to look in, and what to call it ("Gufo's models folder", "LM Studio").</summary>
/// <param name="Protected">Files here are never offered for removal (Gufo's own models: Gufo manages them).</param>
public sealed record ModelRoot(string Folder, string Where, bool Protected = false);

/// <summary>One copy of a model file.</summary>
public sealed record ModelCopy(string Path, string Where, long Bytes, bool Keep, string? Why);

/// <summary>Copies of the same file: one or more kept, the rest can go.</summary>
public sealed record DuplicateGroup(string Name, long Bytes, IReadOnlyList<ModelCopy> Copies)
{
    public ModelCopy Kept => Copies.First(c => c.Keep);
    public IEnumerable<ModelCopy> Extra => Copies.Where(c => !c.Keep);
}

/// <summary>
/// 0.51.0: finds the same model file (GGUF) in more than one place: Gufo's models folder, the GGUF folder and LM
/// Studio's models folder. Files count as the same when their size and three 1 MB samples (start, middle, end) match;
/// before one is removed, <see cref="SameBytes"/> compares them in full. A copy Gufo manages, one a server or one of
/// your models uses, or the first one found is kept; only the others are offered. Nothing is deleted here.
/// </summary>
public static partial class DuplicateModels
{
    public const int SampleBytes = 1 << 20;
    /// <summary>Files smaller than this aren't worth listing (tokenizers, tiny test files).</summary>
    public const long MinBytes = 100L << 20;

    public static List<DuplicateGroup> Find(IReadOnlyList<ModelRoot> roots, IReadOnlySet<string> inUse, Func<string, string?>? sample = null, int depth = 6)
    {
        sample ??= Sample;
        var files = new List<(string Path, ModelRoot Root, long Bytes)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
            foreach (var f in Ggufs(root.Folder, depth))
                if (seen.Add(Full(f.FullName)) && f.Length >= MinBytes)
                    files.Add((Full(f.FullName), root, f.Length));

        var groups = new List<DuplicateGroup>();
        foreach (var bySize in files.GroupBy(f => f.Bytes).Where(g => g.Count() > 1))
        {
            foreach (var same in bySize.GroupBy(f => sample(f.Path)).Where(g => g.Key is not null && g.Count() > 1))
            {
                var list = same.ToList();
                string? Why((string Path, ModelRoot Root, long Bytes) f) =>
                    f.Root.Protected ? $"{f.Root.Where} (Gufo manages it)"
                    : InUse(f.Path, inUse) ? "used by a server or one of your models" : null;
                var copies = list.Select(f => (f, why: Why(f))).ToList();
                // Keep every copy that's in use; when none is, the first in the roots' order.
                if (copies.All(c => c.why is null)) copies[0] = (copies[0].f, "kept: the first copy found");
                groups.Add(new DuplicateGroup(Path.GetFileName(list[0].Path), list[0].Bytes,
                    copies.Select(c => new ModelCopy(c.f.Path, c.f.Root.Where, c.f.Bytes, c.why is not null, c.why)).ToList()));
            }
        }
        return groups.Where(g => g.Extra.Any()).OrderByDescending(g => g.Bytes * g.Extra.Count()).ToList();
    }

    /// <summary>Whether a file is in use: listed itself, or another part of a split model that is.</summary>
    public static bool InUse(string path, IReadOnlySet<string> inUse)
    {
        if (inUse.Contains(Full(path))) return true;
        var stem = Stem(path);
        return stem is not null && inUse.Any(u => Stem(u) is { } s && s.Equals(stem, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A split model's name without its part number ("...\model-00002-of-00003.gguf" → "...\model"), else null.</summary>
    public static string? Stem(string path)
    {
        var m = SplitPart().Match(path);
        return m.Success ? Full(path)[..^m.Length] : null;
    }

    [GeneratedRegex(@"-\d{5}-of-\d{5}\.gguf$", RegexOptions.IgnoreCase)]
    private static partial Regex SplitPart();

    /// <summary>SHA-256 of three 1 MB samples (start, middle, end); null when the file can't be read.</summary>
    public static string? Sample(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
            using var sha = SHA256.Create();
            var buf = new byte[SampleBytes];
            foreach (var at in new[] { 0L, Math.Max(0, fs.Length / 2 - SampleBytes / 2), Math.Max(0, fs.Length - SampleBytes) })
            {
                fs.Position = at;
                int n = fs.ReadAtLeast(buf, Math.Min(SampleBytes, (int)Math.Min(int.MaxValue, fs.Length - at)), throwOnEndOfStream: false);
                sha.TransformBlock(buf, 0, n, null, 0);
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return Convert.ToHexString(sha.Hash!);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Whether two files have exactly the same bytes (read in full; checked before one is removed).</summary>
    public static bool SameBytes(string a, string b, CancellationToken ct = default)
    {
        try
        {
            if (Full(a).Equals(Full(b), StringComparison.OrdinalIgnoreCase)) return false;   // the same file twice is no duplicate
            using var fa = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20);
            using var fb = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20);
            if (fa.Length != fb.Length) return false;
            var ba = new byte[4 << 20];
            var bb = new byte[4 << 20];
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                int na = fa.ReadAtLeast(ba, ba.Length, throwOnEndOfStream: false);
                int nb = fb.ReadAtLeast(bb, bb.Length, throwOnEndOfStream: false);
                if (na != nb || !ba.AsSpan(0, na).SequenceEqual(bb.AsSpan(0, nb))) return false;
                if (na == 0) return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static IEnumerable<FileInfo> Ggufs(string folder, int depth)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return Enumerable.Empty<FileInfo>();
        var opts = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = depth, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        try { return new DirectoryInfo(folder).EnumerateFiles("*.gguf", opts).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Enumerable.Empty<FileInfo>(); }
    }

    private static string Full(string p) => Path.GetFullPath(p);
}
