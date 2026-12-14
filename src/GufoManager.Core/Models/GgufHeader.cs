using System.Globalization;
using System.Text;

namespace GufoManager.Core.Models;

/// <summary>
/// 0.41.0: what a GGUF file says about itself, read from its header (metadata and tensor list, never the weights).
/// Used by "Bring your own model" to recognise a model by its contents rather than its file name.
/// </summary>
/// <param name="Architecture">general.architecture, e.g. "qwen4moe" (empty when missing).</param>
/// <param name="Name">general.name, or empty.</param>
/// <param name="Layers">{arch}.block_count, 0 when missing.</param>
/// <param name="Experts">{arch}.expert_count, 0 for a dense model.</param>
/// <param name="ContextLength">{arch}.context_length: the longest context it was trained for, 0 when missing.</param>
/// <param name="MtpLayers">{arch}.nextn_predict_layers, or the number of MTP ("nextn") blocks found in its tensors.</param>
/// <param name="FileType">general.file_type (llama.cpp's quantization id), -1 when missing.</param>
/// <param name="EmbeddingLength">{arch}.embedding_length: the model's width, which a DFlash2 drafter must match.</param>
/// <param name="Sampling">Sampler values the file recommends (general.sampling.*), by Gufo's option name.</param>
/// <param name="Values">Every scalar metadata value, as text, for "Show details".</param>
public sealed record GgufInfo(
    string Architecture, string Name, int Layers, int Experts, long ContextLength, int MtpLayers, int FileType,
    IReadOnlyDictionary<string, double> Sampling, IReadOnlyDictionary<string, string> Values, long EmbeddingLength = 0)
{
    public bool HasMtp => MtpLayers > 0;

    /// <summary>SHA-256 (hex) of the built-in chat template (tokenizer.chat_template), as Gufo computes it; empty when there's none.</summary>
    public string ChatTemplateSha256 => Values.TryGetValue("tokenizer.chat_template", out var t) && t.Length > 0
        ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(t))).ToLowerInvariant()
        : "";
    public bool IsMoe => Experts > 0;

    /// <summary>"qwen4moe · 40 layers · 256 experts": the shape a drafter must match.</summary>
    public string Shape => string.Join(" · ", new[]
    {
        Architecture,
        Layers > 0 ? $"{Layers} layers" : "",
        Experts > 0 ? $"{Experts} experts" : "",
    }.Where(s => s.Length > 0));

    /// <summary>The quantization's usual name for <see cref="FileType"/> ("Q8_0", "Q4_K_M"), or empty.</summary>
    public string Quant => GgufHeader.QuantName(FileType);
}

/// <summary>A minimal reader of the GGUF header format (versions 2 and 3).</summary>
public static class GgufHeader
{
    private const uint Magic = 0x46554747; // "GGUF"

    /// <summary>The header of a model file; for a split model pass the first part (MTP blocks are looked for in every part).</summary>
    /// <exception cref="InvalidDataException">The file isn't a GGUF file or its header is damaged.</exception>
    public static GgufInfo Read(string path)
    {
        var (values, tensors) = ReadOne(path);
        var parts = Servers.GgufFiles.AllParts(path);
        var names = new List<string>(tensors);
        foreach (var part in parts.Where(p => !string.Equals(p, path, StringComparison.OrdinalIgnoreCase)))
            try { names.AddRange(ReadOne(part).Tensors); } catch (Exception e) when (e is IOException or InvalidDataException) { }
        return Build(values, names);
    }

    /// <summary>Builds the summary from metadata and tensor names (separate from the file reading, for tests).</summary>
    public static GgufInfo Build(IReadOnlyDictionary<string, object> values, IEnumerable<string> tensorNames)
    {
        string Str(string k) => values.TryGetValue(k, out var v) && v is string s ? s : "";
        long Num(string k) => values.TryGetValue(k, out var v) ? ToLong(v) : 0;
        var arch = Str("general.architecture");
        var mtp = (int)Num($"{arch}.nextn_predict_layers");
        if (mtp == 0)
            mtp = tensorNames.Select(n => MtpBlock(n)).Where(b => b >= 0).Distinct().Count();
        var sampling = new Dictionary<string, double>();
        foreach (var (key, option) in SamplingKeys)
            if (values.TryGetValue(key, out var v) && ToDouble(v) is { } d) sampling[option] = Math.Round(d, 4); // stored as float32: 0.95 reads 0.949999988
        return new GgufInfo(arch, Str("general.name"), (int)Num($"{arch}.block_count"), (int)Num($"{arch}.expert_count"),
            Num($"{arch}.context_length"), mtp, values.ContainsKey("general.file_type") ? (int)Num("general.file_type") : -1,
            sampling, values.ToDictionary(kv => kv.Key, kv => Text(kv.Value)), Num($"{arch}.embedding_length"));
    }

    /// <summary>GGUF's sampling metadata keys (llama.cpp, 2025) and the Gufo option each one maps to.</summary>
    public static readonly IReadOnlyList<(string Key, string Option)> SamplingKeys = new[]
    {
        ("general.sampling.temp", "--temperature"),
        ("general.sampling.top_k", "--top-k"),
        ("general.sampling.top_p", "--top-p"),
        ("general.sampling.min_p", "--min-p"),
        ("general.sampling.penalty_repeat", "--repeat-penalty"),
        ("general.sampling.penalty_last_n", "--repeat-last-n"),
        ("general.sampling.penalty_present", "--presence-penalty"),
    };

    /// <summary>The block number of an MTP tensor ("blk.40.nextn.eh_proj.weight", "mtp.0.…"), or -1.</summary>
    public static int MtpBlock(string tensor)
    {
        if (tensor.StartsWith("mtp.", StringComparison.Ordinal))
            return int.TryParse(tensor.Split('.')[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m) ? 1000 + m : 1000;
        if (!tensor.Contains(".nextn.", StringComparison.Ordinal)) return -1;
        var p = tensor.Split('.');
        return p.Length > 1 && p[0] == "blk" && int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out var b) ? b : 0;
    }

    /// <summary>llama.cpp's names for general.file_type.</summary>
    public static string QuantName(int fileType) => fileType switch
    {
        0 => "F32", 1 => "F16", 2 => "Q4_0", 3 => "Q4_1", 7 => "Q8_0", 8 => "Q5_0", 9 => "Q5_1",
        10 => "Q2_K", 11 => "Q3_K_S", 12 => "Q3_K_M", 13 => "Q3_K_L", 14 => "Q4_K_S", 15 => "Q4_K_M",
        16 => "Q5_K_S", 17 => "Q5_K_M", 18 => "Q6_K", 19 => "IQ2_XXS", 20 => "IQ2_XS", 21 => "Q2_K_S",
        22 => "IQ3_XS", 23 => "IQ3_XXS", 24 => "IQ1_S", 25 => "IQ4_NL", 26 => "IQ3_S", 27 => "IQ3_M",
        28 => "IQ2_S", 29 => "IQ2_M", 30 => "IQ4_XS", 31 => "IQ1_M", 32 => "BF16", 36 => "TQ1_0", 37 => "TQ2_0",
        38 => "MXFP4",
        _ => "",
    };

    private static (Dictionary<string, object> Values, List<string> Tensors) ReadOne(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
        using var r = new BinaryReader(f, Encoding.UTF8);
        try
        {
            if (r.ReadUInt32() != Magic) throw new InvalidDataException("Not a GGUF file.");
            var version = r.ReadUInt32();
            if (version is < 2 or > 3) throw new InvalidDataException($"GGUF version {version} isn't supported.");
            var tensorCount = r.ReadUInt64();
            var kvCount = r.ReadUInt64();
            if (kvCount > 100_000 || tensorCount > 1_000_000) throw new InvalidDataException("The GGUF header is damaged.");
            var values = new Dictionary<string, object>(StringComparer.Ordinal);
            for (ulong i = 0; i < kvCount; i++)
            {
                var key = ReadString(r);
                var type = r.ReadUInt32();
                var v = ReadValue(r, type);
                if (v is not null) values[key] = v;
            }
            var tensors = new List<string>((int)tensorCount);
            for (ulong i = 0; i < tensorCount; i++)
            {
                tensors.Add(ReadString(r));
                var dims = r.ReadUInt32();
                if (dims > 8) throw new InvalidDataException("The GGUF header is damaged.");
                f.Seek(8L * dims + 4 + 8, SeekOrigin.Current); // dimensions, type, offset
            }
            return (values, tensors);
        }
        catch (EndOfStreamException) { throw new InvalidDataException("The GGUF header ends early: the file is incomplete."); }
    }

    private static string ReadString(BinaryReader r)
    {
        var n = r.ReadUInt64();
        if (n > 1 << 20) throw new InvalidDataException("The GGUF header is damaged.");
        return Encoding.UTF8.GetString(r.ReadBytes((int)n));
    }

    /// <summary>A scalar value, or null for an array (skipped: token lists are large and not needed).</summary>
    private static object? ReadValue(BinaryReader r, uint type)
    {
        switch (type)
        {
            case 0: return (long)r.ReadByte();
            case 1: return (long)r.ReadSByte();
            case 2: return (long)r.ReadUInt16();
            case 3: return (long)r.ReadInt16();
            case 4: return (long)r.ReadUInt32();
            case 5: return (long)r.ReadInt32();
            case 6: return (double)r.ReadSingle();
            case 7: return r.ReadByte() != 0;
            case 8: return ReadString(r);
            case 9:
                var itemType = r.ReadUInt32();
                var count = r.ReadUInt64();
                if (count > 50_000_000) throw new InvalidDataException("The GGUF header is damaged.");
                var size = itemType switch { 0 or 1 or 7 => 1, 2 or 3 => 2, 4 or 5 or 6 => 4, 10 or 11 or 12 => 8, _ => 0 };
                if (size > 0) r.BaseStream.Seek((long)count * size, SeekOrigin.Current);
                else for (ulong i = 0; i < count; i++) ReadValue(r, itemType);
                return null;
            case 10: return (long)r.ReadUInt64();
            case 11: return r.ReadInt64();
            case 12: return r.ReadDouble();
            default: throw new InvalidDataException($"Unknown GGUF value type {type}.");
        }
    }

    private static long ToLong(object v) => v switch { long l => l, double d => (long)d, bool b => b ? 1 : 0, _ => 0 };
    private static double? ToDouble(object v) => v switch { long l => l, double d => d, _ => null };
    private static string Text(object v) => v switch
    {
        double d => d.ToString("0.####", CultureInfo.InvariantCulture),
        long l => l.ToString(CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        _ => v.ToString() ?? "",
    };
}
