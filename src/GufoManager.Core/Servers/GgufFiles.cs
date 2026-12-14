using System.Text.RegularExpressions;

namespace GufoManager.Core.Servers;

/// <summary>What a picked GGUF file or folder means: the file to load, how many parts it has, and its vision part.</summary>
/// <param name="Model">The file to load (the first part of a split model), or the picked path when nothing better is found.</param>
/// <param name="Parts">How many files the model is split into (1 when it isn't).</param>
/// <param name="Mmproj">The vision part (mmproj-*.gguf) beside it, if there is one.</param>
/// <param name="PickedMmproj">The user picked the vision part itself, not the model.</param>
public sealed record GgufPick(string Model, int Parts, string? Mmproj, bool PickedMmproj);

/// <summary>
/// 0.36.0: GGUF models often come as several files: "-00001-of-00003.gguf" parts and an "mmproj-*.gguf" vision part.
/// Engines load a split model from its first part (they find the others), and the vision part separately.
/// </summary>
public static partial class GgufFiles
{
    [GeneratedRegex(@"-(\d{5})-of-(\d{5})\.gguf$", RegexOptions.IgnoreCase)]
    private static partial Regex PartRegex();

    /// <remarks>0.41.0: also "…-BF16-mmproj.gguf" (the name anywhere), as some uploaders name it.</remarks>
    public static bool IsMmproj(string path) => Path.GetFileName(path).Contains("mmproj", StringComparison.OrdinalIgnoreCase);

    /// <summary>How many parts a split file belongs to (1 when it isn't split).</summary>
    public static int Parts(string path) => PartRegex().Match(path) is { Success: true } m ? int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : 1;

    /// <summary>The first part's path for any part of a split file; the path itself otherwise.</summary>
    public static string FirstPart(string path) =>
        PartRegex().Match(path) is { Success: true } m ? path[..m.Index] + $"-00001-of-{m.Groups[2].Value}.gguf" : path;

    /// <summary>Every part's path of a split file (that exists), or the file itself.</summary>
    public static IReadOnlyList<string> AllParts(string path)
    {
        var m = PartRegex().Match(path);
        if (!m.Success) return new[] { path };
        int n = int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        return Enumerable.Range(1, n).Select(i => path[..m.Index] + $"-{i:00000}-of-{m.Groups[2].Value}.gguf").Where(File.Exists).ToList();
    }

    /// <summary>The models in a folder (top level): first parts and single files, not vision parts.</summary>
    public static IReadOnlyList<string> ModelsIn(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*.gguf")
                .Where(f => !IsMmproj(f) && FirstPart(f) == f)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    private static string? MmprojIn(string folder)
    {
        try { return Directory.EnumerateFiles(folder, "mmproj*.gguf").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>What a picked file or folder means. A folder with one model gives that model; with several, the folder.</summary>
    public static GgufPick Resolve(string picked)
    {
        if (Directory.Exists(picked))
        {
            var models = ModelsIn(picked);
            return models.Count == 1
                ? new GgufPick(models[0], Parts(models[0]), MmprojIn(picked), false)
                : new GgufPick(picked, 1, null, false);
        }
        var dir = Path.GetDirectoryName(picked) ?? "";
        if (IsMmproj(picked))
        {
            var models = dir.Length > 0 ? ModelsIn(dir) : Array.Empty<string>();
            return models.Count == 1
                ? new GgufPick(models[0], Parts(models[0]), picked, true)
                : new GgufPick(picked, 1, picked, true);
        }
        var first = FirstPart(picked);
        return new GgufPick(first, Parts(first), dir.Length > 0 ? MmprojIn(dir) : null, false);
    }
}
