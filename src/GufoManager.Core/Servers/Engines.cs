using System.Text.RegularExpressions;

namespace GufoManager.Core.Servers;

/// <summary>
/// An inference engine other than Gufo, registered once by the user (Settings > Other engines): the program to run
/// and its command line, with placeholders Gufo Manager fills for each server ({model} {port} {context} {host}).
/// Gufo Manager never downloads or installs one; it only runs the program the user points to.
/// </summary>
public sealed class EngineDef
{
    /// <summary>Stable id, kept by the servers that use this engine.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The program's full path.</summary>
    public string Exe { get; set; } = "";
    /// <summary>The command line after the program, with placeholders, e.g. "-m {model} --port {port} -c {context}".</summary>
    public string Args { get; set; } = "";
    /// <summary>Where its OpenAI-style API answers (llama-server "/v1", Lemonade "/api/v1").</summary>
    public string ApiPath { get; set; } = "/v1";
    /// <summary>The preset it was made from, if any (for its help text).</summary>
    public string? Preset { get; set; }
}

/// <summary>A ready-made engine to start from: its usual program name and command line.</summary>
public sealed record EnginePreset(string Id, string Name, string ExeName, string Args, string ApiPath, string ModelHint, string Help)
{
    public override string ToString() => Name;
}

public static partial class Engines
{
    public static readonly IReadOnlyList<EnginePreset> Presets = new[]
    {
        new EnginePreset("llama.cpp", "llama.cpp (llama-server)", "llama-server.exe",
            "-m {model} --host {host} --port {port} -c {context} -ngl 999", "/v1",
            "A GGUF file",
            "llama.cpp's own server. Use a build for your GPU (Vulkan or ROCm for Strix Halo). -ngl 999 puts every layer on the GPU."),
        new EnginePreset("lemonade", "Lemonade Server (AMD)", "lemonade-server.exe",
            "serve --host {host} --port {port} --ctx-size {context}", "/api/v1",
            "A Lemonade model name, e.g. Qwen3-8B-GGUF (Lemonade loads it on the first request)",
            "AMD's Lemonade Server, for the Strix Halo GPU and NPU. It loads models by its own names, and downloads them itself when you ask it to."),
        new EnginePreset("custom", "Custom command", "",
            "--port {port}", "/v1",
            "Whatever the program expects for {model}",
            "Any program with an OpenAI-style API. Put {port} where it takes the port; {model}, {context} and {host} are filled in too."),
    };

    public static EnginePreset? Preset(string? id) => Presets.FirstOrDefault(p => p.Id == id);

    /// <summary>Where the registered engines come from: the settings in use (set by the app when it starts).</summary>
    public static Func<IReadOnlyList<EngineDef>> Source { get; set; } = () => Array.Empty<EngineDef>();

    /// <summary>The engines the user registered, as the settings hold them now (a copy, safe to read from any thread).</summary>
    public static IReadOnlyList<EngineDef> Registered
    {
        get { try { return Source().ToList(); } catch (InvalidOperationException) { return Array.Empty<EngineDef>(); } }
    }

    public static EngineDef? Find(string? id) => id is null ? null : Registered.FirstOrDefault(e => e.Id == id);

    /// <summary>An id no registered engine has, from its name ("llama-cpp", "llama-cpp-2"...).</summary>
    public static string NewId(string name, IEnumerable<EngineDef> existing)
    {
        var baseId = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (baseId.Length == 0) baseId = "engine";
        var id = baseId;
        for (int n = 2; existing.Any(e => e.Id == id); n++) id = $"{baseId}-{n}";
        return id;
    }

    /// <summary>What's wrong with an engine as registered, or null when it can run.</summary>
    public static string? Problem(EngineDef e)
    {
        if (string.IsNullOrWhiteSpace(e.Exe)) return "Pick the engine's program (.exe).";
        if (!Path.IsPathFullyQualified(e.Exe)) return "The program needs a full path, like C:\\llama.cpp\\llama-server.exe.";
        if (!e.Exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return "The program must be an .exe.";
        if (!File.Exists(e.Exe)) return $"The program isn't there: {e.Exe}";
        if (!e.Args.Contains("{port}", StringComparison.Ordinal)) return "The command line needs {port}, so each server gets its own port.";
        if (!CmdLaunch.SafePath(e.Exe)) return "The program's path has a % or \" in it, which can't be passed safely.";
        return null;
    }

    /// <summary>The engine's command line uses {model}, so the server needs a model.</summary>
    public static bool NeedsModel(EngineDef e) => e.Args.Contains("{model}", StringComparison.Ordinal);

    /// <summary>Loads a GGUF file given with -m (llama.cpp and its kin), so a vision part goes with --mmproj.</summary>
    public static bool TakesGgufFile(EngineDef e) =>
        e.Preset == "llama.cpp" || System.Text.RegularExpressions.Regex.IsMatch(e.Args, @"(^|\s)(-m|--model)\s+""?\{model\}");

    /// <summary>
    /// The arguments for one server: the engine's command line with its placeholders filled, then the server's extra
    /// options. A placeholder with nothing to fill (context left to the engine, no model) is dropped together with the
    /// option name before it ("-c {context}" goes when the context is the engine's default).
    /// </summary>
    public static List<string> Arguments(EngineDef e, ServerProfile p)
    {
        var host = string.IsNullOrWhiteSpace(p.Host) ? "127.0.0.1" : p.Host.Trim();
        var values = new Dictionary<string, string?>
        {
            ["{model}"] = string.IsNullOrWhiteSpace(p.Model) ? null : p.Model.Trim(),
            ["{port}"] = p.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["{context}"] = p.Context > 0 ? p.Context.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
            ["{host}"] = host,
        };
        var outArgs = new List<string>();
        foreach (var token in ServerArgs.Split(e.Args))
        {
            var filled = token;
            bool empty = false;
            foreach (var (key, value) in values)
            {
                if (!filled.Contains(key, StringComparison.Ordinal)) continue;
                if (value is null) { empty = true; break; }
                filled = filled.Replace(key, value, StringComparison.Ordinal);
            }
            if (empty)
            {
                // "-c {context}": drop the option name too; "--ctx={context}" is one token and simply goes.
                if (token.StartsWith('{') && outArgs.Count > 0 && outArgs[^1].StartsWith('-')) outArgs.RemoveAt(outArgs.Count - 1);
                continue;
            }
            outArgs.Add(filled);
        }
        outArgs.AddRange(ServerArgs.Split(p.ExtraArgs));
        return outArgs;
    }

    /// <summary>Whether a process's command line is serving on this port ("--port 8081", "-p 8081", "--port=8081").</summary>
    public static bool ServesPort(string commandLine, int port) =>
        PortRegex().Matches(commandLine).Any(m => m.Groups[1].Value == port.ToString(System.Globalization.CultureInfo.InvariantCulture));

    [GeneratedRegex(@"(?:^|[\s""])(?:--port|-p|--listen-port)[\s=]+""?(\d+)")]
    private static partial Regex PortRegex();

    /// <summary>The model files a server would load, for the memory check: a GGUF file, or the .gguf files in a folder.</summary>
    public static long ModelBytes(string model)
    {
        try
        {
            if (File.Exists(model)) return GgufFiles.AllParts(model).Sum(f => new FileInfo(f).Length);   // every part of a split model
            if (Directory.Exists(model))
                return new DirectoryInfo(model).EnumerateFiles("*.gguf", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return 0;
    }
}
