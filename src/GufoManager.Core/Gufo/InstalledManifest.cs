using System.Text.Json;
using GufoManager.Core.Servers;

namespace GufoManager.Core.Gufo;

/// <summary>installed.json in the models folder: what Gufo has installed and where its files are.</summary>
public sealed class InstalledManifest
{
    public int Schema { get; set; }
    public List<InstalledModel> Models { get; set; } = new();

    private static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true };

    public static InstalledManifest? Load(string modelsDir)
    {
        var f = Path.Combine(modelsDir, "installed.json");
        if (!File.Exists(f)) return null;
        try
        {
            using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<InstalledManifest>(fs, Opts);
        }
        catch (Exception e) when (e is JsonException or IOException) { return null; }
    }

    public InstalledModel? Find(string id) => Models.FirstOrDefault(m => m.Id == id);

    /// <summary>The file gufo loads for a model's weights (for split GGUFs, the first shard).</summary>
    public string? WeightsPath(string modelsDir, string id) => ComponentPath(modelsDir, id, "weights");

    /// <summary>The installed file of one of a model's components (weights, mtp, dflash, mmproj...).</summary>
    public string? ComponentPath(string modelsDir, string id, string role)
    {
        var c = Find(id)?.Components.FirstOrDefault(c => c.Role == role);
        if (c?.Entry is not { Length: > 0 } entry) return null;
        var p = Path.Combine(modelsDir, id, entry.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(p) ? p : null;
    }

    /// <summary>
    /// Whether a component is on disk. Multi-file models (safetensors, diffusers) record their
    /// entry as "." — the model's folder — so a folder counts as well as a file.
    /// </summary>
    public bool HasComponent(string modelsDir, string id, string role)
    {
        var c = Find(id)?.Components.FirstOrDefault(c => c.Role == role);
        if (c?.Entry is not { Length: > 0 } entry) return false;
        var p = Path.Combine(modelsDir, id, entry.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(p) || Directory.Exists(p);
    }

    /// <summary>Installed models a given kind of server can run.</summary>
    public IEnumerable<InstalledModel> ServableBy(ServerKind kind) =>
        Models.Where(m => ModelKinds.ServerKindOf(m.Extension) == kind
                          || (kind == ServerKind.Llm && ModelKinds.ServerKindOf(m.Extension) is null && !string.IsNullOrEmpty(m.Extension)
                              && ModelKinds.Describe(m.Extension) == m.Extension));
}

public sealed class InstalledModel
{
    public string Id { get; set; } = "";
    public string Extension { get; set; } = "";
    public List<InstalledComponent> Components { get; set; } = new();
}

public sealed class InstalledComponent
{
    public string Role { get; set; } = "";
    public string Option { get; set; } = "";
    public string? Repo { get; set; }
    public string? Revision { get; set; }
    public string? Entry { get; set; }
}
