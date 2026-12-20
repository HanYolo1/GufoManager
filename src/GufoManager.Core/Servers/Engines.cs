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
            "-m {model} --alias {name} --host {host} --port {port} -c {context} -ngl 999", "/v1",
            "A GGUF file (any part of a split model)",
            "llama.cpp's own server. Use a build for your GPU (Vulkan or ROCm for Strix Halo). -ngl 999 puts every layer on the GPU; --alias gives apps a short model name."),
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
        var host = string.IsNullOrWhiteSpace(p.Host) || (ServerArgs.OnlyThisDevice && !ServerArgs.IsThisDevice(p.Host)) ? "127.0.0.1" : p.Host.Trim();
        var values = new Dictionary<string, string?>
        {
            ["{model}"] = string.IsNullOrWhiteSpace(p.Model) ? null : p.Model.Trim(),
            ["{port}"] = p.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["{context}"] = p.StartContext > 0 ? p.StartContext.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
            ["{host}"] = host,
            ["{name}"] = string.IsNullOrWhiteSpace(p.Model) ? null : ModelName(p.Model),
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
        var extra = ServerArgs.Split(p.ExtraArgs);
        if (ServerArgs.OnlyThisDevice) extra = ServerArgs.WithoutNetworkHost(extra, gufo: false);   // 0.57.0
        // 0.41.0: the user's own model brings its sampler settings and vision part to llama.cpp too.
        if (e.Preset == "llama.cpp" && Models.OwnModels.Find(p.OwnModel) is { } own)
        {
            bool Typed(string o) => extra.Concat(outArgs).Any(x => x.Equals(o, StringComparison.OrdinalIgnoreCase) || x.StartsWith(o + "=", StringComparison.OrdinalIgnoreCase));
            outArgs.AddRange(Models.OwnModels.SamplingArgs(own, llamaCpp: true, Typed));
            if (own.Mmproj.Length > 0 && !Typed("--mmproj")) { outArgs.Add("--mmproj"); outArgs.Add(own.Mmproj); }
        }
        outArgs.AddRange(extra);
        return outArgs;
    }

    /// <summary>
    /// The short model name apps see ({name}): a GGUF file's name without ".gguf" and its "-00001-of-00002" part
    /// number, a folder's name, or the model text as typed (a Lemonade model name).
    /// </summary>
    public static string ModelName(string model)
    {
        var m = model.Trim().TrimEnd('\\', '/');
        if (!Path.IsPathFullyQualified(m)) return m;
        var name = Path.GetFileName(m);
        if (name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
            name = System.Text.RegularExpressions.Regex.Replace(name[..^5], @"-\d{5}-of-\d{5}$", "");
        return name;
    }

    /// <summary>
    /// The largest GPU in llama.cpp's "--list-devices" output ("ROCm0: AMD Radeon(TM) 8060S Graphics (118513 MiB,
    /// 118362 MiB free)"), in bytes; null when it lists none. Used for the GPU memory bar and the check before
    /// starting when Gufo's log hasn't said yet.
    /// </summary>
    public static long? DeviceTotalBytes(string listDevicesOutput) =>
        DeviceRegex().Matches(listDevicesOutput).Select(m => long.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) * 1048576L)
            .DefaultIfEmpty(0).Max() is > 0 and var b ? b : null;

    [GeneratedRegex(@"^\s*\w+\d+:.*\((\d+) MiB, \d+ MiB free\)", RegexOptions.Multiline)]
    private static partial Regex DeviceRegex();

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
