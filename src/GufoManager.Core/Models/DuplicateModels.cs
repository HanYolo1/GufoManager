using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace GufoManager.Core.Models;

/// <summary>A folder to look in, and what to call it ("Gufo's models folder", "LM Studio").</summary>
/// <param name="Protected">Files here are never offered for removal (Gufo's own models: Gufo manages them).</param>
public sealed record ModelRoot(string Folder, string Where, bool Protected = false);

/// <summary>One copy of a model file.</summary>
public sealed record ModelCopy(string Path, string Where, long Bytes, bool Keep, string? Why);

/// <summary>One version of a model: its file, where, its size (all parts), its quantization and what uses it.</summary>
public sealed record ModelVariant(string Path, string Where, long Bytes, string Quant, string? UsedBy);

/// <summary>0.55.0: the same model in different versions (quantizations): information only.</summary>
public sealed record VariantGroup(string Model, IReadOnlyList<ModelVariant> Variants);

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
        // The same physical file reached two ways (a folder that is a link or junction to another, a hard link)
        // counts once: deleting "the other copy" would delete the only one.
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in roots)
            foreach (var f in Ggufs(root.Folder, depth))
                if (seen.Add(Full(f.FullName)) && f.Length >= MinBytes && (FileId(f.FullName) is not { } id || ids.Add(id)))
                    files.Add((Full(f.FullName), root, f.Length));

        var groups = new List<DuplicateGroup>();
        foreach (var bySize in files.GroupBy(f => f.Bytes).Where(g => g.Count() > 1))
        {
            foreach (var same in bySize.GroupBy(f => sample(f.Path)).Where(g => g.Key is not null && g.Count() > 1))
            {
                var list = same.ToList();
                // A part of a split model whose set isn't complete in its folder: removing any copy could leave no
                // complete model, so such groups aren't offered.
                if (list.Any(f => Stem(f.Path) is not null && Servers.GgufFiles.AllParts(f.Path).Count != Servers.GgufFiles.Parts(f.Path))) continue;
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

    /// <summary>
    /// 0.55.0: the same model in more than one version, such as a Q8_0 in the GGUF folder and Gufo's UD-Q8_K_XL. Read
    /// from each file's header: the same architecture, layers, experts, trained context and width, and the same name
    /// or base model where the file gives one. Drafters, vision parts and MTP-only files are left out, as are groups
    /// whose files are all the same size (byte copies are <see cref="Find"/>'s). Nothing is offered for removal.
    /// </summary>
    /// <param name="usedBy">Which server or own model uses a file (null: none).</param>
    /// <param name="read">The header reader (GgufHeader.Read; replaced in tests).</param>
    public static List<VariantGroup> Variants(IReadOnlyList<ModelRoot> roots, Func<string, string?> usedBy, Func<string, GgufInfo>? read = null, int depth = 6)
    {
        read ??= GgufHeader.Read;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var found = new List<(string Key, string Model, ModelVariant V)>();
        foreach (var root in roots)
            foreach (var f in Ggufs(root.Folder, depth))
            {
                var path = Full(f.FullName);
                if (Servers.GgufFiles.FirstPart(path) != path || Servers.GgufFiles.IsMmproj(path) || OwnModels.IsMtpOnly(path) || !seen.Add(path)) continue;
                var parts = Servers.GgufFiles.AllParts(path);
                long bytes = parts.Sum(p => { try { return new FileInfo(p).Length; } catch (IOException) { return 0L; } });
                if (bytes < MinBytes) continue;
                GgufInfo info;
                try { info = read(path); }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { continue; }
                if (OwnModels.IsVisionPart(info) || OwnModels.IsDrafter(info) || info.Layers <= 0) continue;
                var name = new[] { "general.basename", "general.base_model.0.name" }.Select(k => info.Values.GetValueOrDefault(k)).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
                           ?? info.Name;
                var key = string.Join("|", info.Architecture, info.Layers, info.Experts, info.ContextLength, info.EmbeddingLength, name.Trim().ToLowerInvariant());
                var label = (name.Length > 0 ? name.Trim() + " · " : "") + info.Shape;
                found.Add((key, label, new ModelVariant(path, root.Where, bytes, info.Quant.Length > 0 ? info.Quant : "unknown quantization", usedBy(path))));
            }
        return found.GroupBy(x => x.Key)
            .Where(g => g.Count() > 1 && g.Select(x => x.V.Bytes).Distinct().Count() > 1)
            .Select(g => new VariantGroup(g.First().Model, g.Select(x => x.V).OrderByDescending(v => v.Bytes).ToList()))
            .OrderByDescending(g => g.Variants.Sum(v => v.Bytes))
            .ToList();
    }

    /// <summary>The sections for the information window: one per model, one line per version.</summary>
    public static List<Util.SummarySection> Describe(IEnumerable<VariantGroup> groups) =>
        groups.Select(g => new Util.SummarySection(g.Model, string.Join("\n", g.Variants.Select(v =>
            $"{v.Quant}, {Util.Format.Size(v.Bytes)}, in {v.Where}" + (v.UsedBy is { } u ? $" (used by {u})" : " (not used by a server or your models)") + $"\n   {v.Path}"))))
        .ToList();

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
            if (FileId(a) is { } ia && ia == FileId(b)) return false;                         // nor is one file reached two ways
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

    /// <summary>The file's identity on its volume (serial and file index), the same for every path to it; null when Windows won't say.</summary>
    public static string? FileId(string path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            return GetFileInformationByHandle(fs.SafeFileHandle, out var info)
                ? $"{info.VolumeSerialNumber:X8}-{info.FileIndexHigh:X8}{info.FileIndexLow:X8}" : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, out ByHandleFileInformation info);
}
