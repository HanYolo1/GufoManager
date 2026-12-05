namespace GufoManager.Core.Settings;

/// <summary>
/// What the defaults depend on: this user's folders, environment variables and which files exist.
/// <see cref="Current"/> reads the real PC; tests pass their own.
/// </summary>
public sealed record Machine(
    string LocalAppData,
    string UserProfile,
    Func<string, string?> Env,
    Func<string, bool> FileExists)
{
    public static Machine Current() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        name => NonEmpty(Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User))
             ?? NonEmpty(Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine))
             ?? NonEmpty(Environment.GetEnvironmentVariable(name)),
        File.Exists);

    /// <summary>The user and system PATH together (the process's own may be out of date).</summary>
    public static string CurrentPath() => string.Join(';', new[]
    {
        Environment.GetEnvironmentVariable("PATH"),
        Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User),
        Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine),
    }.Where(p => !string.IsNullOrEmpty(p)));

    private static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Gufo Manager's own data folder (%LOCALAPPDATA%\GufoManager).</summary>
    public string AppData => Path.Combine(LocalAppData, "GufoManager");

    /// <summary>Where Gufo is installed when the user lets Gufo Manager install it.</summary>
    public string DefaultGufoInstallDir => Path.Combine(LocalAppData, "Programs", "Gufo");

    /// <summary>Gufo's own models folder when GUFO_MODELS_DIR isn't set (checked with Gufo 0.40 on Windows).</summary>
    public string GufoDefaultModelsDir => Path.Combine(LocalAppData, "gufo", "models");

    /// <summary>The Hugging Face cache when HF_HOME isn't set.</summary>
    public string HfDefaultHome => Path.Combine(UserProfile, ".cache", "huggingface");

    /// <summary>The models folder Gufo itself uses: GUFO_MODELS_DIR if set, else its default.</summary>
    public string GufoModelsDir => Env("GUFO_MODELS_DIR") ?? GufoDefaultModelsDir;

    /// <summary>The Hugging Face cache Gufo itself uses: HF_HOME if set, else the usual one.</summary>
    public string HfHome => Env("HF_HOME") ?? HfDefaultHome;
}

/// <summary>Finds gufo.exe on a PC where nobody told Gufo Manager where it is.</summary>
public static class GufoLocator
{
    /// <summary>
    /// Folders to look in, in order: each PATH entry, then Gufo Manager's own install folder, then C:\Gufo.
    /// </summary>
    public static IEnumerable<string> Candidates(Machine m, string? pathVar)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = (pathVar ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => Environment.ExpandEnvironmentVariables(p.Trim('"')))
            .Append(m.DefaultGufoInstallDir)
            .Append(@"C:\Gufo");
        foreach (var d in list)
        {
            var key = d.TrimEnd('\\', '/');
            if (key.Length > 0 && seen.Add(key)) yield return key;
        }
    }

    /// <summary>
    /// Where to install Gufo when the user picks a folder: an empty folder, or one that already holds
    /// gufo.exe, as it is; anything else gets a Gufo folder inside it (an update replaces the whole
    /// folder, so it must never be one with other files in it, whatever its name).
    /// </summary>
    public static string InstallFolderFor(string picked)
    {
        picked = picked.TrimEnd('\\', '/');
        bool empty = !Directory.Exists(picked) || !Directory.EnumerateFileSystemEntries(picked).Any();
        bool hasGufo = File.Exists(Path.Combine(picked, "gufo.exe"));
        return empty || hasGufo ? picked : Path.Combine(picked, "Gufo");
    }

    /// <summary>The folder holding gufo.exe, or null when it isn't in any of the usual places.</summary>
    public static string? Find(Machine m, string? pathVar) =>
        Candidates(m, pathVar).FirstOrDefault(d => m.FileExists(Path.Combine(d, "gufo.exe")));
}
