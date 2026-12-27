using System.Globalization;
using GufoManager.Core.Servers;

namespace GufoManager.Core.Models;

/// <summary>
/// 0.41.0, "Bring your own model": a GGUF model the user added from disk, with what goes with it. Servers made from it
/// keep its <see cref="Id"/> (<see cref="ServerProfile.OwnModel"/>), so a change here applies at their next start.
/// Not Gufo's: not in its catalog and not covered by its quality reports.
/// </summary>
public sealed class OwnModel
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The model file (the first part of a split model).</summary>
    public string Path { get; set; } = "";
    /// <summary>The engine new servers use: null for Gufo, else an <see cref="EngineDef.Id"/>.</summary>
    public string? Engine { get; set; }
    /// <summary>Speculative decoding: "off", "mtp" (the file's own MTP block) or "dflash2" (with <see cref="Drafter"/>).</summary>
    public string SpeedUp { get; set; } = OwnModels.Off;
    /// <summary>The DFlash2 drafter file, for SpeedUp "dflash2".</summary>
    public string Drafter { get; set; } = "";
    /// <summary>The vision part (mmproj), or empty.</summary>
    public string Mmproj { get; set; } = "";
    /// <summary>Sampler settings by Gufo's option name ("--temperature" 1.0); filled from the file, editable.</summary>
    public Dictionary<string, double> Sampling { get; set; } = new();
    /// <summary>What the file says it is, when it was added ("qwen4exp · 41 layers · 256 experts · Q8_0").</summary>
    public string Shape { get; set; } = "";
    /// <summary>Gufo refused this file before, so it's worth saying when it no longer does.</summary>
    public bool GufoRefused { get; set; }
    /// <summary>The engine it was moved to Gufo from, so it can go back.</summary>
    public string? MovedFrom { get; set; }
    /// <summary>The user was told that Gufo can run it now (once).</summary>
    public bool ToldGufoRuns { get; set; }
}

/// <summary>A GGUF file found on disk, with its header.</summary>
public sealed record FoundGguf(string Path, GgufInfo Info, long Bytes)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>What a folder scan found: models, DFlash2 drafters and vision parts.</summary>
public sealed record GgufScan(IReadOnlyList<FoundGguf> Models, IReadOnlyList<FoundGguf> Drafters, IReadOnlyList<string> Mmprojs, IReadOnlyList<string> Unreadable);

public static class OwnModels
{
    public const string Off = "off", Mtp = "mtp", DFlash2 = "dflash2";

    public const string Label = "Your model: not in Gufo's catalog, not covered by Gufo's quality reports";

    /// <summary>Set by the app: the saved models (Settings), for building a server's command line.</summary>
    public static Func<IReadOnlyList<OwnModel>> Source { get; set; } = () => Array.Empty<OwnModel>();

    public static OwnModel? Find(string? id) => string.IsNullOrEmpty(id) ? null : Source().FirstOrDefault(m => m.Id == id);

    /// <summary>
    /// The folders "Find models on this PC" looks in: the GGUF folder (Settings), LM Studio's models folder, 0.60.0: the
    /// Hugging Face cache (the HF home in Settings, else the usual ~\.cache\huggingface, where Unsloth Studio and
    /// huggingface-cli download to) and the folders the user added. Only those that exist; a folder inside another once.
    /// </summary>
    public static IReadOnlyList<string> SearchFolders(string ggufDir, string userProfile, string hfHome = "", IEnumerable<string>? added = null)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(ggufDir)) list.Add(ggufDir);
        if (!string.IsNullOrWhiteSpace(userProfile)) list.Add(System.IO.Path.Combine(userProfile, ".lmstudio", "models"));
        if (!string.IsNullOrWhiteSpace(hfHome)) list.Add(System.IO.Path.Combine(hfHome, "hub"));
        if (!string.IsNullOrWhiteSpace(userProfile)) list.Add(System.IO.Path.Combine(userProfile, ".cache", "huggingface", "hub"));
        if (added is not null) list.AddRange(added.Where(a => !string.IsNullOrWhiteSpace(a)));
        var full = list.Select(Full).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return full.Where(f => !full.Any(o => !string.Equals(o, f, StringComparison.OrdinalIgnoreCase) && Inside(f, o))).ToList();
    }

    /// <summary>The full path without a trailing backslash, except a drive's root ("D:\").</summary>
    private static string Full(string p)
    {
        try { var f = System.IO.Path.GetFullPath(p).TrimEnd('\\', '/'); return f.EndsWith(':') ? f + "\\" : f; }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return p; }
    }

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or inside it.</summary>
    public static bool Inside(string path, string folder)
    {
        var p = Full(path); var f = Full(folder);
        return string.Equals(p, f, StringComparison.OrdinalIgnoreCase) || p.StartsWith(f.EndsWith('\\') ? f : f + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 0.60.0: "unsloth/DeepSeek-V4.1-Flash-1214-GGUF" for a file in the Hugging Face cache
    /// (...\models--unsloth--DeepSeek-V4.1-Flash-1214-GGUF\snapshots\&lt;hash&gt;\...), else null.
    /// </summary>
    public static string? HfRepo(string path)
    {
        var parts = path.Split('\\', '/');
        for (int i = 0; i + 1 < parts.Length; i++)
            if (parts[i].StartsWith("models--", StringComparison.Ordinal) && parts[i + 1] == "snapshots")
                return parts[i]["models--".Length..].Replace("--", "/", StringComparison.Ordinal);
        return null;
    }

    /// <summary>
    /// Every *.gguf under the folders (at most <paramref name="depth"/> levels down), sorted into models, drafters and vision
    /// parts. 0.60.0: 6 levels, for the Hugging Face cache (hub\models--x\snapshots\&lt;hash&gt;\UD-Q8_K_XL\file.gguf).
    /// </summary>
    /// <param name="progress">0.65.1: told how many GGUF files have been looked at so far.</param>
    /// <param name="ct">0.65.1: Cancel on the Models page; throws OperationCanceledException between files.</param>
    public static GgufScan Scan(IEnumerable<string> folders, int depth = 6, Action<int>? progress = null, CancellationToken ct = default)
    {
        var models = new List<FoundGguf>(); var drafters = new List<FoundGguf>(); var mmprojs = new List<string>(); var bad = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in folders.SelectMany(f => Files(f, depth, ct)))
        {
            ct.ThrowIfCancellationRequested();
            if (!seen.Add(file)) continue;
            progress?.Invoke(seen.Count);
            if (GgufFiles.IsMmproj(file)) { mmprojs.Add(file); continue; }
            if (!string.Equals(GgufFiles.FirstPart(file), file, StringComparison.OrdinalIgnoreCase)) continue; // later parts of a split model
            GgufInfo info;
            try { info = GgufHeader.Read(file); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { bad.Add(file); continue; }
            var found = new FoundGguf(file, info, GgufFiles.AllParts(file).Sum(SafeLength));
            if (IsVisionPart(info)) mmprojs.Add(file);   // "…-BF16-mmproj.gguf": named in no fixed way, but its header says clip
            else if (IsDrafter(info)) drafters.Add(found);
            else if (!IsMtpOnly(file)) models.Add(found);
        }
        return new GgufScan(models, drafters, mmprojs, bad);
    }

    private static IEnumerable<string> Files(string folder, int depth, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();   // also in folders with no GGUF files, which can be most of a deep tree
        IEnumerable<string> here;
        try { here = Directory.EnumerateFiles(folder, "*.gguf").ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var f in here) yield return f;
        if (depth <= 0) yield break;
        IEnumerable<string> subs;
        try { subs = Directory.EnumerateDirectories(folder).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var d in subs)
            foreach (var f in Files(d, depth - 1, ct)) yield return f;
    }

    private static long SafeLength(string f) { try { return new FileInfo(f).Length; } catch (IOException) { return 0; } }

    /// <summary>
    /// Architectures Gufo runs only with a chat template it knows (seen with Gufo 0.42.0: "Qwen3.8 GGUF chat template
    /// SHA-256 is not a recognized pinned version"). Qwen4 fine-tunes with another template load.
    /// </summary>
    public static readonly IReadOnlySet<string> TemplatePinned = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "qwen35" };

    /// <summary>The 64-digit hex strings in gufo.exe: the template versions it accepts are among them. Read once per file version.</summary>
    public static IReadOnlySet<string> KnownTemplates(string gufoExe)
    {
        try
        {
            var stamp = File.GetLastWriteTimeUtc(gufoExe);
            lock (TemplateCache)
            {
                if (TemplateCache.TryGetValue(gufoExe, out var c) && c.Stamp == stamp) return c.Hashes;
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var bytes = File.ReadAllBytes(gufoExe);
                int run = 0;
                for (int i = 0; i <= bytes.Length; i++)
                {
                    bool hex = i < bytes.Length && (bytes[i] is >= (byte)'0' and <= (byte)'9' or >= (byte)'a' and <= (byte)'f');
                    if (hex) { run++; continue; }
                    if (run == 64) set.Add(System.Text.Encoding.ASCII.GetString(bytes, i - 64, 64));
                    run = 0;
                }
                TemplateCache[gufoExe] = (stamp, set);
                return set;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new HashSet<string>(); }
    }
    private static readonly Dictionary<string, (DateTime Stamp, IReadOnlySet<string> Hashes)> TemplateCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Notes whether Gufo refuses the file. True when a model that runs on another engine because Gufo refused it could
    /// move to Gufo now. A model on another engine by choice is left alone.
    /// </summary>
    public static bool NoteGufoVerdict(OwnModel m, string? problem)
    {
        if (problem is not null) { m.GufoRefused = true; m.ToldGufoRuns = false; }
        return problem is null && m.GufoRefused && m.Engine is not null;
    }

    /// <summary>Why Gufo would refuse this file before loading it, or null: a pinned family whose template Gufo doesn't list.</summary>
    public static string? GufoTemplateProblem(GgufInfo info, IReadOnlySet<string> known) =>
        TemplatePinned.Contains(info.Architecture) && known.Count > 0 && info.ChatTemplateSha256.Length > 0 && !known.Contains(info.ChatTemplateSha256)
            ? "Gufo won't run this file: its built-in chat template was changed (fine-tunes often do), and Gufo runs this model family only with a template it knows. llama.cpp runs it."
            : null;

    /// <summary>A vision part (mmproj): its header's architecture is "clip".</summary>
    public static bool IsVisionPart(GgufInfo info) => info.Architecture is "clip" || info.Values.ContainsKey("clip.has_vision_encoder");

    /// <summary>A DFlash2 drafter: a small model that only drafts for a bigger one.</summary>
    public static bool IsDrafter(GgufInfo info) => info.Architecture is "dflash" or "dflash2";

    /// <summary>A separate MTP file ("mtp-Qwen4-35B-A3B-Q8_0.gguf"): not a model to run on its own.</summary>
    public static bool IsMtpOnly(string path) => System.IO.Path.GetFileName(path).StartsWith("mtp-", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a DFlash2 drafter was made for this model's shape: the same width (embedding length). A drafter for
    /// another model doesn't load, or drafts nothing useful.
    /// </summary>
    public static bool DrafterFits(GgufInfo model, GgufInfo drafter) =>
        IsDrafter(drafter) && model.EmbeddingLength > 0 && drafter.EmbeddingLength == model.EmbeddingLength;

    /// <summary>A new entry for a file: its name, vision part, sampler values from the file, and MTP on when the file has it.</summary>
    public static OwnModel FromFile(FoundGguf f, IEnumerable<OwnModel> existing)
    {
        // The file's name, not the header's: a fine-tune's header usually names its base model ("Qwen4 35B A3B").
        var name = Engines.ModelName(f.Path);
        if (existing.Any(m => m.Name == name)) name = $"{name} ({System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(f.Path))})";
        var baseId = Slug(Engines.ModelName(f.Path));
        var id = baseId;
        for (int n = 2; existing.Any(m => m.Id == id); n++) id = $"{baseId}-{n}";
        return new OwnModel
        {
            Id = id,
            Name = name,
            Path = f.Path,
            SpeedUp = f.Info.HasMtp ? Mtp : Off,
            Mmproj = GgufFiles.Resolve(f.Path).Mmproj ?? "",
            Sampling = new Dictionary<string, double>(f.Info.Sampling),
            Shape = string.Join(" · ", new[] { f.Info.Shape, f.Info.Quant }.Where(s => s.Length > 0)),
        };
    }

    private static string Slug(string name)
    {
        var s = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());
        while (s.Contains("--", StringComparison.Ordinal)) s = s.Replace("--", "-", StringComparison.Ordinal);
        s = s.Trim('-');
        return s.Length == 0 ? "model" : s.Length > 40 ? s[..40].TrimEnd('-') : s;
    }

    /// <summary>The draft for Gufo's --speculative, or null to run without (or when the drafter file is missing).</summary>
    public static ServerArgs.Draft? Draft(OwnModel m) => m.SpeedUp switch
    {
        Mtp => new ServerArgs.Draft("mtp", "", ""),   // Gufo drafts from the file's own MTP block
        DFlash2 when m.Drafter.Length > 0 && File.Exists(m.Drafter) => new ServerArgs.Draft("dflash2", "--dflash-model", m.Drafter),
        _ => null,
    };

    /// <summary>llama.cpp's names for Gufo's sampler options (the rest are the same).</summary>
    private static string LlamaCppOption(string gufoOption) => gufoOption == "--temperature" ? "--temp" : gufoOption;

    /// <summary>The sampler options for the command line, Gufo's names or llama.cpp's; options typed under Extra options win.</summary>
    public static List<string> SamplingArgs(OwnModel m, bool llamaCpp, Func<string, bool> typed)
    {
        var a = new List<string>();
        foreach (var (option, value) in m.Sampling.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var name = llamaCpp ? LlamaCppOption(option) : option;
            if (typed(name)) continue;
            a.Add(name);
            a.Add(Math.Round(value, 4).ToString(CultureInfo.InvariantCulture));
        }
        return a;
    }

    /// <summary>The sampler fields, in the order they show.</summary>
    public static readonly IReadOnlyList<(string Option, string Label)> SamplerFields = new[]
    {
        ("--temperature", "Temperature"), ("--top-k", "Top K"), ("--top-p", "Top P"), ("--min-p", "Min P"),
        ("--repeat-penalty", "Repeat penalty"), ("--presence-penalty", "Presence penalty"),
    };

    /// <summary>"Temperature 1 · Top K 20 · Top P 0.95", or "the engine's defaults".</summary>
    public static string DescribeSampling(IReadOnlyDictionary<string, double> s)
    {
        var parts = SamplerFields.Where(f => s.ContainsKey(f.Option))
            .Select(f => $"{f.Label} {Math.Round(s[f.Option], 4).ToString(CultureInfo.InvariantCulture)}").ToList();
        return parts.Count == 0 ? "the engine's defaults" : string.Join(" · ", parts);
    }
}
