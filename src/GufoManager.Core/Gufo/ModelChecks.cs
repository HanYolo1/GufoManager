using System.Text.Json;

namespace GufoManager.Core.Gufo;

/// <summary>The result of `gufo model verify` for one model.</summary>
/// <param name="Problems">"file: problem" lines, e.g. "generation_config.json: wrong size".</param>
public sealed record ModelCheck(DateTime Time, bool Ok, List<string> Problems)
{
    public string Summary => Ok ? "files OK" : Problems.Count switch
    {
        0 => "the check failed",
        1 => Problems[0],
        _ => $"{Problems[0]} (and {Problems.Count - 1} more)",
    };
}

public static class VerifyOutput
{
    /// <summary>
    /// The model to check after a gufo job ends: a successful `model install|update ID ...`
    /// (a download, an added part, a repair, a per-model update); null for anything else.
    /// </summary>
    public static string? ModelToCheckAfter(IReadOnlyList<string> args, int exitCode) =>
        exitCode == 0 && args is ["model", "install" or "update", var id, ..] && !id.StartsWith("--", StringComparison.Ordinal) ? id : null;

    /// <summary>
    /// Reads `gufo model verify ID...` output: "ID: ok", or "ID: FILE: PROBLEM" per bad file.
    /// A model that was asked about but not mentioned counts as failed when the exit code isn't 0.
    /// </summary>
    public static Dictionary<string, ModelCheck> Parse(string output, IReadOnlyList<string> ids, int exitCode, DateTime time)
    {
        var problems = ids.ToDictionary(i => i, _ => new List<string>(), StringComparer.Ordinal);
        var ok = new HashSet<string>(StringComparer.Ordinal);
        string? error = null;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)) { error = line[6..].Trim(); continue; }
            var colon = line.IndexOf(": ", StringComparison.Ordinal);
            if (colon <= 0) continue;
            var id = line[..colon];
            if (!problems.TryGetValue(id, out var list)) continue;
            var rest = line[(colon + 2)..].Trim();
            if (rest.Equals("ok", StringComparison.OrdinalIgnoreCase)) ok.Add(id);
            else list.Add(rest);
        }
        var result = new Dictionary<string, ModelCheck>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            var list = problems[id];
            bool good = ok.Contains(id) && list.Count == 0;
            if (!good && list.Count == 0 && !ok.Contains(id))
            {
                if (exitCode == 0) good = true;   // nothing said about it and gufo was happy
                else list.Add(error ?? "the check didn't finish");
            }
            result[id] = new ModelCheck(time, good, list);
        }
        return result;
    }
}

/// <summary>The last check of each model, kept in %LOCALAPPDATA%\GufoManager\checks.json.</summary>
public sealed class ModelCheckHistory
{
    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public string FilePath { get; }
    public Dictionary<string, ModelCheck> Models { get; private set; } = new(StringComparer.Ordinal);
    /// <summary>When every installed model was last checked (the monthly check).</summary>
    public DateTime? LastFullCheck { get; set; }

    public ModelCheckHistory(string? filePath = null)
    {
        FilePath = filePath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GufoManager", "checks.json");
        Load();
    }

    private sealed class Stored
    {
        public Dictionary<string, ModelCheck>? Models { get; set; }
        public DateTime? LastFullCheck { get; set; }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var s = JsonSerializer.Deserialize<Stored>(File.ReadAllText(FilePath), Opts);
            Models = new Dictionary<string, ModelCheck>(s?.Models ?? new(), StringComparer.Ordinal);
            LastFullCheck = s?.LastFullCheck;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new Stored { Models = Models, LastFullCheck = LastFullCheck }, Opts));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public ModelCheck? Get(string id) => Models.TryGetValue(id, out var c) ? c : null;

    public void Record(IReadOnlyDictionary<string, ModelCheck> results)
    {
        foreach (var (id, c) in results) Models[id] = c;
        Save();
    }

    /// <summary>A model whose last check failed (to warn before starting a server on it).</summary>
    public bool FailedLastCheck(string id) => Get(id) is { Ok: false };

    /// <summary>Whether the monthly check of every installed model is due.</summary>
    public bool FullCheckDue(DateTime now, TimeSpan every) => LastFullCheck is not { } t || now - t >= every;
}
