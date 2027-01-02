using GufoManager.Core.Gufo;
using System.Text;
using System.Text.RegularExpressions;

namespace GufoManager.Core.Servers;

/// <summary>Builds and reads `gufo serve` command lines.</summary>
public static partial class ServerArgs
{
    /// <summary>
    /// Whether a model can use MTP speculative decoding, as Gufo describes it: its catalog entry
    /// (or install record) has an "mtp" component. A GGUF file chosen by hand can't be checked,
    /// so that is left to the user. Unknown (no catalog yet) counts as no.
    /// </summary>
    public static bool SupportsMtp(string model, ModelCatalog? catalog, InstalledManifest? installed)
    {
        if (IsGgufPath(model)) return true;
        var id = model.Trim();
        return catalog?.Find(id)?.Components.Any(c => c.Role == "mtp") == true
            || installed?.Find(id)?.Components.Any(c => c.Role == "mtp") == true;
    }

    /// <summary>
    /// Whether a model has any draft part for speculative decoding (MTP, DFlash2, DSpark) in its
    /// catalog entry or install record. A hand-picked GGUF file is left to the user (MTP).
    /// </summary>
    public static bool SupportsDraft(string model, ModelCatalog? catalog, InstalledManifest? installed)
    {
        if (IsGgufPath(model)) return true;
        var id = model.Trim();
        return catalog?.Find(id)?.Components.Any(c => SpeculativeMode(c.Role, c.Option) is not null) == true
            || installed?.Find(id)?.Components.Any(c => SpeculativeMode(c.Role, c.Option) is not null) == true;
    }

    /// <summary>
    /// Gufo's recommended setup for the speed-up: on when the catalog downloads one of the model's
    /// draft parts by default (install "required" or "default", e.g. Qwen3.8 27B's DFlash2), off
    /// when draft parts are only optional (Qwen4's MTP file) or unknown, which is what Gufo does
    /// with no --speculative option (checked 5 Dec 2026, Gufo 0.40.0: speculative=off for both).
    /// </summary>
    public static bool RecommendsDraft(string model, ModelCatalog? catalog)
    {
        if (IsGgufPath(model)) return false;
        return catalog?.Find(model.Trim())?.Components.Any(c => SpeculativeMode(c.Role, c.Option) is not null
            && (c.Install.Equals("required", StringComparison.OrdinalIgnoreCase) || c.Install.Equals("default", StringComparison.OrdinalIgnoreCase))) == true;
    }

    /// <summary>Whether a profile runs with a draft model: the user's choice, else Gufo's recommended setup.</summary>
    public static bool WantsDraft(ServerProfile p, ModelCatalog? catalog) =>
        p.Kind == ServerKind.Llm && (p.Mtp ?? RecommendsDraft(p.Model, catalog));

    public static bool IsGgufPath(string model) => model.Trim().EndsWith(".gguf", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The --speculative mode for a draft part's catalog role ("mtp", "dflash", "dspark"),
    /// or null for a part that isn't a draft model.
    /// </summary>
    public static string? SpeculativeMode(string role) => SpeculativeMode(role, null);

    /// <summary>
    /// The same, for a part from a later Gufo too (0.30.0): a role named like one of the --speculative modes the
    /// installed Gufo lists, or whose option (--eagle-model) starts like one ("eagle3").
    /// </summary>
    public static string? SpeculativeMode(string role, string? option)
    {
        switch (role.ToLowerInvariant())
        {
            case "mtp": return "mtp";
            case "dflash" or "dflash2": return "dflash2";
            case "dspark": return "dspark";
            case "weights" or "mmproj": return null;
        }
        var modes = HelpModes;
        var r = role.ToLowerInvariant();
        if (modes.Contains(r)) return r;
        var stem = option is { Length: > 2 } o && o.StartsWith("--", StringComparison.Ordinal) && o.EndsWith("-model", StringComparison.OrdinalIgnoreCase)
            ? o[2..^"-model".Length].ToLowerInvariant() : null;
        return modes.FirstOrDefault(m => m.StartsWith(r, StringComparison.Ordinal))
               ?? (stem is { Length: > 0 } ? modes.FirstOrDefault(m => m.StartsWith(stem, StringComparison.Ordinal)) : null);
    }

    /// <summary>The --speculative modes the installed Gufo lists (from `gufo serve llm --help`), "off" left out.</summary>
    private static volatile IReadOnlyCollection<string> _helpModes = Array.Empty<string>();
    public static IReadOnlyCollection<string> HelpModes { get => _helpModes; set => _helpModes = value; }

    /// <summary>
    /// 0.66.0: the providers whose models the installed Gufo streams from the SSD when they don't fit, as its help names
    /// them after --stream-experts ("(deepseek41)"); null until the help has been read.
    /// </summary>
    public static IReadOnlyList<string>? StreamingProviders { get => _streamingProviders; set => _streamingProviders = value; }
    private static volatile IReadOnlyList<string>? _streamingProviders;

    /// <summary>
    /// The names in --stream-experts's last brackets, with everything else in them left out; empty when the option isn't
    /// there or names none.
    /// </summary>
    public static IReadOnlyList<string> ParseStreamingProviders(string help)
    {
        var line = help.Split('\n').FirstOrDefault(l => Regex.IsMatch(l, @"^\s*--stream-experts(\[|=|\s|$)"));
        var m = line is null ? Match.Empty : Regex.Match(line.TrimEnd(), @"\(([^()]*)\)$");
        return m.Success
            ? m.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Where(x => Regex.IsMatch(x, @"^[A-Za-z0-9][\w.\-]*$")).ToList()
            : Array.Empty<string>();
    }

    /// <summary>
    /// The modes in `gufo serve llm --help`'s "--speculative &lt;MODE&gt;  HTTP draft backend: dspark, dflash2, mtp, or off".
    /// </summary>
    public static IReadOnlyList<string> ParseSpeculativeModes(string help) => ParseModes(help);

    /// <summary>
    /// 0.37.0: the server kinds the installed Gufo can run on the XDNA NPU, each with the models its --npu names (Gufo
    /// 0.42.0: "--npu[=&lt;BOOL&gt;]  Transcribe on the XDNA NPU instead of the GPU (qwen3-asr)"; asr, tts and
    /// embedding have it, llm doesn't). An empty list means any model. Null until Gufo's help has been read.
    /// </summary>
    public static IReadOnlyDictionary<ServerKind, IReadOnlyList<string>>? NpuHelp
    {
        get => _npuHelp;
        set { _npuHelp = value; NpuHelpChanged?.Invoke(); }
    }
    private static volatile IReadOnlyDictionary<ServerKind, IReadOnlyList<string>>? _npuHelp;
    public static event Action? NpuHelpChanged;

    /// <summary>The models one server kind's --npu names; null when its help has no --npu.</summary>
    public static IReadOnlyList<string>? ParseNpuModels(string help)
    {
        var line = help.Split('\n').FirstOrDefault(l => Regex.IsMatch(l, @"^\s*--npu(\[|=|\s|$)"));
        if (line is null) return null;
        var m = Regex.Match(line.TrimEnd(), @"\(([^()]*)\)$");
        return m.Success
            ? m.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Where(x => Regex.IsMatch(x, @"^[A-Za-z0-9][\w.\-]*$")).ToList()
            : Array.Empty<string>();
    }

    /// <summary>Whether this server's model can run on the NPU, as the installed Gufo's help says.</summary>
    public static bool CanRunOnNpu(ServerProfile p, IReadOnlyDictionary<ServerKind, IReadOnlyList<string>>? help = null)
    {
        help ??= NpuHelp;
        if (p.IsOtherEngine || p.Kind == ServerKind.Llm || help is null || !help.TryGetValue(p.Kind, out var models)) return false;
        return models.Count == 0 || models.Contains(p.Model.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<string> ParseModes(string help)
    {
        var line = help.Split('\n').FirstOrDefault(l => l.TrimStart().StartsWith("--speculative", StringComparison.Ordinal));
        if (line is null) return Array.Empty<string>();
        var list = line.Contains(':', StringComparison.Ordinal) ? line[(line.LastIndexOf(':') + 1)..] : line;
        return System.Text.RegularExpressions.Regex.Split(list, @"[,\s]+")
            .Select(w => w.Trim().ToLowerInvariant())
            .Where(w => w.Length > 0 && w != "or" && w != "off" && System.Text.RegularExpressions.Regex.IsMatch(w, "^[a-z][a-z0-9_-]*$"))
            .Distinct().ToList();
    }

    /// <summary>The option that passes a draft file, for when the catalog doesn't name one.</summary>
    public static string DraftOption(string mode) => mode switch
    {
        "dflash2" => "--dflash-model",
        "dspark" => "--dspark-model",
        _ => "--mtp-model",
    };

    /// <summary>Draft-file options a running server's command line may carry.</summary>
    public static readonly string[] DraftOptions = { "--mtp-model", "--dflash-model", "--dspark-model" };

    /// <summary>The draft model a text server runs with: --speculative MODE OPTION FILE.</summary>
    public sealed record Draft(string Mode, string Option, string File)
    {
        public static Draft Mtp(string file) => new("mtp", "--mtp-model", file);
    }

    /// <param name="mtpModel">First weight shard to pass as --mtp-model, or null to run without MTP.</param>
    public static List<string> Build(ServerProfile p, string? mtpModel) =>
        Build(p, mtpModel is null ? null : Draft.Mtp(mtpModel), null);

    /// <param name="draft">The draft model for speculative decoding, or null to run without.</param>
    /// <param name="diskCacheDir">The --cache-disk folder when the profile keeps its cache on disk.</param>
    /// <param name="own">0.41.0: the user's own model this server runs, for its sampler settings and vision part.</param>
    /// <param name="speedUpOff">0.66.0: says so to Gufo: from 0.45.0 it turns a model's default speed-up on by itself.</param>
    public static List<string> Build(ServerProfile p, Draft? draft, string? diskCacheDir, Models.OwnModel? own = null, bool speedUpOff = false)
    {
        var extra = Split(p.ExtraArgs);
        // An option typed under Extra options wins over the same one set by a form field.
        // 0.67.2: the field's is left out, because Gufo 0.46.0 refuses an option given twice (before, the last one won).
        bool Typed(string option) => extra.Any(x => IsOption(x, option));

        // 0.57.0: "Only allow requests from this device" leaves out any address that would open it to the network.
        if (OnlyThisDevice) extra = WithoutNetworkHost(extra);
        var a = new List<string> { "serve" };
        if (!Typed("--port")) { a.Add("--port"); a.Add(p.Port.ToString(CultureInfo.InvariantCulture)); }
        if (!string.IsNullOrWhiteSpace(p.Host) && !(OnlyThisDevice && !IsThisDevice(p.Host)) && !Typed("--host")) { a.Add("--host"); a.Add(p.Host.Trim()); }
        a.Add(p.Kind.Subcommand());
        if (!Typed("--model")) { a.Add("--model"); a.Add(p.Model.Trim()); }
        if (p.Kind == ServerKind.Llm)
        {
            // The caller passes a draft only when one is wanted (the user's choice, or Gufo's recommended setup).
            // A draft file of another kind typed by hand replaces the whole choice: Gufo takes the mode from it.
            if (p.Mtp != false && draft is not null && !Typed("--speculative") && !DraftOptions.Any(o => o != draft.Option && Typed(o)))
            {
                a.Add("--speculative"); a.Add(draft.Mode);
                // An MTP block inside the model file needs no draft file (Gufo: "the model then drafts from itself").
                if (draft.Option.Length > 0 && !Typed(draft.Option)) { a.Add(draft.Option); a.Add(draft.File); }
            }
            else if (speedUpOff && !Typed("--speculative")) { a.Add("--speculative"); a.Add("off"); }
            if (own is not null)
            {
                a.AddRange(Models.OwnModels.SamplingArgs(own, llamaCpp: false, Typed));
                // Gufo finds a vision part beside the model itself; one kept elsewhere is passed.
                if (own.Mmproj.Length > 0 && !Typed("--mmproj") && !SameFolder(own.Mmproj, p.Model)) { a.Add("--mmproj"); a.Add(own.Mmproj); }
            }
            if (p.Sessions > 0 && !Typed("--sessions")) { a.Add("--sessions"); a.Add(p.Sessions.ToString(CultureInfo.InvariantCulture)); }
            if (p.Context > 0 && !Typed("--context")) { a.Add("--context"); a.Add(p.Context.ToString(CultureInfo.InvariantCulture)); }
            if (p.StallTimeout && !Typed("--stall-timeout-ms"))
            {
                a.Add("--stall-timeout-ms");
                a.Add(((long)Math.Max(MinStallSeconds, p.StallTimeoutSeconds) * 1000).ToString(CultureInfo.InvariantCulture));
            }
            if (p.DiskCache && !string.IsNullOrWhiteSpace(diskCacheDir) && !Typed("--cache-disk"))
            {
                a.Add("--cache-disk"); a.Add(diskCacheDir.Trim());
                if (!Typed("--cache-disk-bytes")) { a.Add("--cache-disk-bytes"); a.Add(((long)Math.Max(1, p.DiskCacheGb) << 30).ToString(CultureInfo.InvariantCulture)); }
            }
        }
        else if (p.Sessions > 0 && TakesSessions(p.Kind) && !Typed("--sessions"))
        {
            a.Add("--sessions"); a.Add(p.Sessions.ToString(CultureInfo.InvariantCulture));
        }
        // 0.37.0: the NPU, when chosen. Before Gufo's help has been read it's passed as saved; after, only where Gufo
        // lists --npu for this model, so a later Gufo without it doesn't stop the server.
        if (p.Kind != ServerKind.Llm && p.Npu && !Typed("--npu") && (NpuHelp is null || CanRunOnNpu(p))) a.Add("--npu");
        a.AddRange(extra);
        return a;
    }

    /// <summary>Gufo's one-letter names for the options the app's fields set.</summary>
    private static readonly Dictionary<string, string> ShortNames = new(StringComparer.Ordinal)
    {
        ["--port"] = "-p", ["--host"] = "-i", ["--model"] = "-m", ["--context"] = "-c", ["--sessions"] = "-j", ["--temperature"] = "-t",
    };

    /// <summary>0.67.2: whether an argument is this option: "--context", "--context=8192", "-c" or "-c8192".</summary>
    public static bool IsOption(string arg, string option) =>
        arg.Equals(option, StringComparison.OrdinalIgnoreCase)
        || arg.StartsWith(option + "=", StringComparison.OrdinalIgnoreCase)
        || (ShortNames.TryGetValue(option, out var s) && arg.StartsWith(s, StringComparison.Ordinal));

    private static bool SameFolder(string a, string b) =>
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(a.Trim())), Path.GetDirectoryName(Path.GetFullPath(b.Trim())), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether `gufo serve KIND` takes --sessions: in Gufo 0.40.0 only llm and video do (asr, tts, embedding, rerank,
    /// image and decision stop with "unexpected argument '--sessions'", even before the subcommand).
    /// </summary>
    public static bool TakesSessions(ServerKind kind) => kind is ServerKind.Llm or ServerKind.Video;

    /// <summary>Gufo's smallest stall timeout, in seconds.</summary>
    public const int MinStallSeconds = 60;

    /// <summary>Splits a typed command line into arguments; double quotes group words.</summary>
    public static List<string> Split(string? line)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(line)) return result;
        var cur = new StringBuilder();
        bool inQuotes = false, any = false;
        foreach (var ch in line)
        {
            if (ch == '"') { inQuotes = !inQuotes; any = true; continue; }
            if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                if (any) { result.Add(cur.ToString()); cur.Clear(); any = false; }
                continue;
            }
            cur.Append(ch); any = true;
        }
        if (any) result.Add(cur.ToString());
        return result;
    }

    /// <summary>Quotes one argument the way Windows programs (and gufo) parse it; also any with a character cmd.exe acts on.</summary>
    public static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"', '&', '|', '<', '>', '^', '(', ')' }) < 0) return arg;
        var sb = new StringBuilder("\"");
        int backslashes = 0;
        foreach (var ch in arg)
        {
            if (ch == '\\') { backslashes++; continue; }
            if (ch == '"') { sb.Append('\\', backslashes * 2 + 1); sb.Append('"'); backslashes = 0; continue; }
            sb.Append('\\', backslashes); backslashes = 0; sb.Append(ch);
        }
        sb.Append('\\', backslashes * 2);
        sb.Append('"');
        return sb.ToString();
    }

    public static string Join(IEnumerable<string> args) => string.Join(' ', args.Select(Quote));

    /// <summary>The draft file (--mtp-model, --dflash-model or --dspark-model) in a running server's command line, or null.</summary>
    public static string? DraftFileIn(string? commandLine)
    {
        var a = Split(commandLine);
        var i = a.FindIndex(x => DraftOptions.Contains(x, StringComparer.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < a.Count ? a[i + 1] : null;
    }

    /// <summary>
    /// Whether a running gufo's command line ("gufo.exe" serve ...) carries exactly these
    /// arguments. An unknown command line counts as the same, so no change is claimed.
    /// </summary>
    public static bool SameArguments(string? commandLine, IReadOnlyList<string> args)
    {
        var running = Split(commandLine);
        if (running.Count == 0) return true;
        running.RemoveAt(0);
        return running.Count == args.Count
               && running.Zip(args).All(p => string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 0.56.0: the context and sessions a running gufo's command line asks for (0 where it leaves them to Gufo), for the
    /// context calculator's measurements.
    /// </summary>
    public static Util.MemoryShape Shape(string? commandLine)
    {
        var a = Split(commandLine);
        long Value(params string[] names)
        {
            for (int i = a.Count - 1; i >= 0; i--)
            {
                foreach (var n in names)
                {
                    string? v = a[i] == n && i + 1 < a.Count ? a[i + 1]
                        : a[i].StartsWith(n + "=", StringComparison.Ordinal) ? a[i][(n.Length + 1)..] : null;
                    if (v is not null && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) && x >= 0) return x;
                }
            }
            return 0;
        }
        return new Util.MemoryShape(Value("--context", "-c"), (int)Math.Min(Value("--sessions", "-j"), 1024));
    }

    /// <summary>
    /// 0.57.0: "Only allow requests from this device" (Settings > Privacy, on by default). Servers then listen only on
    /// this PC's own address, whatever a server's address or extra options say. Gufo's own default is 127.0.0.1, so
    /// servers that don't set an address are unchanged. Read from the settings (the app sets the source at start).
    /// </summary>
    public static bool OnlyThisDevice => OnlyThisDeviceSource();
    public static Func<bool> OnlyThisDeviceSource { get; set; } = () => true;

    /// <summary>Whether an address to listen on is this PC only (127.x, ::1, localhost).</summary>
    public static bool IsThisDevice(string? host)
    {
        var h = (host ?? "").Trim().Trim('[', ']');
        if (h.Length == 0 || h.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        return System.Net.IPAddress.TryParse(h, out var ip) && System.Net.IPAddress.IsLoopback(ip);
    }

    /// <summary>The options that set a listen address ("--host", Gufo's "-i") and the address each one gives.</summary>
    /// <param name="gufo">Gufo's short "-i" counts too; another engine's "-i" may mean something else.</param>
    private static IEnumerable<(int Index, int Count, string Host)> HostOptions(IReadOnlyList<string> args, bool gufo = true)
    {
        for (int i = 0; i < args.Count; i++)
        {
            var x = args[i];
            if ((x == "--host" || (gufo && x == "-i")) && i + 1 < args.Count) { yield return (i, 2, args[i + 1]); i++; }
            else if (x.StartsWith("--host=", StringComparison.Ordinal)) yield return (i, 1, x[7..]);
        }
    }

    /// <summary>The options with any listen address that isn't this PC's own taken out.</summary>
    public static List<string> WithoutNetworkHost(IReadOnlyList<string> args, bool gufo = true)
    {
        var drop = HostOptions(args, gufo).Where(h => !IsThisDevice(h.Host)).SelectMany(h => Enumerable.Range(h.Index, h.Count)).ToHashSet();
        return args.Where((_, i) => !drop.Contains(i)).ToList();
    }

    /// <summary>Whether a server's settings ask for an address other devices can reach (its address, or --host in extra options).</summary>
    public static bool AsksForNetwork(ServerProfile p) =>
        !IsThisDevice(p.Host) || HostOptions(Split(p.ExtraArgs), !p.IsOtherEngine).Any(h => !IsThisDevice(h.Host));

    /// <summary>What a running gufo process's command line says about the server it is.</summary>
    public sealed record ServeInfo(int Port, ServerKind Kind, string? Model);

    /// <summary>
    /// Reads port, kind and model from a `gufo serve` command line; null if it isn't one. 0.55.3: "gufo serve llm --help"
    /// (which Gufo Manager runs at start to read Gufo's options) only prints help: it isn't a server, and without --port it
    /// read as one on 8080, so the Text model's card showed "Crashed" a moment later on every launch.
    /// </summary>
    public static ServeInfo? ParseServe(string? commandLine)
    {
        if (string.IsNullOrEmpty(commandLine)) return null;
        if (!ServeRegex().IsMatch(commandLine)) return null;
        if (Split(commandLine).Any(a => a is "--help" or "-h" or "--version")) return null;
        int port = 8080;
        var pm = PortRegex().Match(commandLine);
        if (pm.Success) port = int.Parse(pm.Groups[1].Value, CultureInfo.InvariantCulture);
        var kind = KindAfterServe(Split(commandLine)) ?? ServerKind.Llm;
        string? model = null;
        var mm = ModelRegex().Match(commandLine);
        if (mm.Success) model = mm.Groups[1].Success ? mm.Groups[1].Value : mm.Groups[2].Value;
        return new ServeInfo(port, kind, model);
    }

    [GeneratedRegex(@"(^|[\s""])serve(\s|$)")]
    private static partial Regex ServeRegex();
    [GeneratedRegex(@"(?:--port|-p)[\s=]+(\d+)")]
    private static partial Regex PortRegex();
    // `gufo serve` options that come before the kind and take a value.
    private static readonly HashSet<string> ServeValueOptions = new(StringComparer.Ordinal) { "--port", "-p", "--host" };

    /// <summary>
    /// The server kind: the first word after `serve` that isn't an option (or an option's value),
    /// so a model path or option value that happens to contain "image" isn't mistaken for it.
    /// </summary>
    public static ServerKind? KindAfterServe(IReadOnlyList<string> args)
    {
        int i = 0;
        while (i < args.Count && args[i] != "serve") i++;
        for (i++; i < args.Count; i++)
        {
            var a = args[i];
            if (a.StartsWith('-'))
            {
                if (ServeValueOptions.Contains(a)) i++;   // skip its value; "--port=8080" needs no skip
                continue;
            }
            return ServerKinds.Parse(a);   // the first plain word is the kind (null if it's none we know)
        }
        return null;
    }
    [GeneratedRegex(@"(?:--model|-m)[\s=]+(?:""([^""]+)""|(\S+))")]
    private static partial Regex ModelRegex();
}
