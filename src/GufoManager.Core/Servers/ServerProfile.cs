namespace GufoManager.Core.Servers;

/// <summary>The kinds of server `gufo serve` can run; the value is its subcommand.</summary>
public enum ServerKind { Llm, Asr, Tts, Embedding, Rerank, Image, Video, Decision }

public static class ServerKinds
{
    public static string Subcommand(this ServerKind k) => k.ToString().ToLowerInvariant();

    public static string DisplayName(this ServerKind k) => k switch
    {
        ServerKind.Llm => "Text (LLM)",
        ServerKind.Asr => "Speech to text",
        ServerKind.Tts => "Text to speech",
        ServerKind.Embedding => "Embeddings",
        ServerKind.Rerank => "Reranker",
        ServerKind.Image => "Image",
        ServerKind.Video => "Video",
        ServerKind.Decision => "Decision",
        _ => k.ToString(),
    };

    public static ServerKind? Parse(string? subcommand) =>
        Enum.TryParse<ServerKind>(subcommand, ignoreCase: true, out var k) ? k : null;
}

/// <summary>Ports for new servers: one default per kind, else the first free one from 8090.</summary>
public static class ServerPorts
{
    /// <summary>8080 text, 8081 speech to text, 8082 text to speech, 8083 embeddings, 8084 reranker, 8085 image, 8086 video, 8087 decision.</summary>
    public static int Default(ServerKind kind) => 8080 + (int)kind;

    public const int FirstSpare = 8090;

    /// <summary>The kind's default port if nothing has it, else the first free one from <see cref="FirstSpare"/>.</summary>
    public static int Suggest(ServerKind kind, IEnumerable<int> taken, Func<int, bool>? inUse = null)
    {
        var t = taken.ToHashSet();
        bool Free(int p) => !t.Contains(p) && inUse?.Invoke(p) != true;
        if (Free(Default(kind))) return Default(kind);
        for (int p = FirstSpare; p < FirstSpare + 200; p++)
            if (Free(p)) return p;
        return Default(kind);
    }
}

/// <summary>One server Gufo Manager can start: what it runs and with which options.</summary>
public sealed class ServerProfile
{
    /// <summary>Stable id; also names the log file.</summary>
    public string Id { get; set; } = "text";
    public string Name { get; set; } = "Text model";

    /// <summary>
    /// Redesign: the name apps and the Gateway see for this setup ("qwen4-35b-a3b", "qwen4-35b-a3b-long"). Unique among
    /// setups; empty on servers saved before the redesign. Its port is <see cref="Port"/>.
    /// </summary>
    public string Nickname { get; set; } = "";

    /// <summary>Redesign: the user chose the nickname, so it is also the setup's name in Gufo Manager (one name for both).</summary>
    public bool NicknameChosen { get; set; }

    /// <summary>The setup's name everywhere in Gufo Manager: the nickname the user chose, else the model's name.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => NicknameChosen && Nickname.Length > 0 ? Nickname : Name.Length > 0 ? Name : Nickname;
    /// <summary>Redesign: the setup used when an app asks for the model by its plain name.</summary>
    public bool IsDefaultSetup { get; set; }
    /// <summary>Redesign: the port was given automatically (Reset to automatic brings that back).</summary>
    public bool AutoPort { get; set; } = true;

    /// <summary>Redesign: when it last ran (to list recently used models first); null: never seen running.</summary>
    public DateTime? LastUsed { get; set; }

    /// <summary>Redesign: how long its last start took to load the model, in seconds (0: not measured yet).</summary>
    public int LoadSeconds { get; set; }

    /// <summary>"Loads in about 40 s", "Loads in about 2 min", or "" before a load was measured.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string LoadText => LoadSeconds <= 0 ? "" : LoadSeconds < 90 ? $"Loads in about {Math.Max(5, (LoadSeconds + 4) / 5 * 5)} s" : $"Loads in about {(LoadSeconds + 30) / 60} min";

    /// <summary>Redesign: the context a profile asked for when a switch started this setup (0: the setup's own). Kept while
    /// it runs (so the page doesn't see a pending restart, and a later switch can compare); any start that isn't a
    /// profile's clears it (<see cref="ServerManager.Start"/>). Not saved.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int RunContext { get; set; }

    /// <summary>Set by a profile switch just before it starts this setup; the start takes it and clears it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ProfileStart { get; set; }

    /// <summary>The context it starts with: the profile's, else its own.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int StartContext => RunContext > 0 ? RunContext : Context;
    public ServerKind Kind { get; set; } = ServerKind.Llm;

    /// <summary>An installed model id, a Hugging Face repository, or a path to a GGUF file.</summary>
    public string Model { get; set; } = "";

    /// <summary>
    /// The other engine that runs this server (an <see cref="EngineDef.Id"/>), or null for Gufo. Such a server runs the
    /// engine's command line instead of `gufo serve`, and Gufo's own options (speed-up, prompt cache...) don't apply.
    /// </summary>
    public string? Engine { get; set; }

    /// <summary>
    /// 0.41.0: the <see cref="Models.OwnModel"/> this server runs (Bring your own model), or null. Its speed-up,
    /// vision part and sampler settings are read from it at each start.
    /// </summary>
    public string? OwnModel { get; set; }

    /// <summary>Run by another engine, not Gufo.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsOtherEngine => !string.IsNullOrEmpty(Engine);

    /// <summary>Where the server's OpenAI-style API answers: "/v1" for Gufo, the engine's path otherwise.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string ApiPath => IsOtherEngine ? Engines.Find(Engine)?.ApiPath is { Length: > 0 } a ? "/" + a.Trim('/') : "/v1" : "/v1";

    /// <summary>Bind address; empty uses Gufo's default (127.0.0.1).</summary>
    public string Host { get; set; } = "";
    public int Port { get; set; } = 8080;

    // Every Gufo option below defaults to "not passed", so Gufo's own default (or the model's
    // preset) applies; a value set here is the user's change from Gufo's default.

    /// <summary>Text servers: context tokens per session; 0 = Gufo default (the model's native context).</summary>
    public int Context { get; set; }

    /// <summary>Preallocated GPU request sessions; 0 = Gufo default.</summary>
    public int Sessions { get; set; }

    /// <summary>
    /// Text servers: speculative decoding with the model's draft part (MTP, DFlash2, DSpark).
    /// null = Gufo's recommended setup: on when the catalog downloads the draft part by default
    /// (Qwen3.8 27B's DFlash2), off when it's only optional (Qwen4's MTP), as Gufo does with no
    /// option. true / false = the user's choice. The name is kept for saved settings.
    /// </summary>
    public bool? Mtp { get; set; }

    /// <summary>
    /// MTP from the separate MTP file instead of the MTP part of the main weights. Downloading the
    /// file is opt-in as Gufo's catalog says (install "optional"). Gufo says nothing about using it
    /// once installed; off by default because of our own measurement on this machine (Qwen4 35B-A3B,
    /// 5 Dec 2026: 96.3 vs 97.2 tokens/s, about 300 MB more GPU memory with the file).
    /// </summary>
    public bool UseSeparateMtpFile { get; set; }

    /// <summary>
    /// Text servers: pass --stall-timeout-ms, so a server whose generation stops making progress
    /// exits (and "restart if it stops unexpectedly" can take over).
    /// </summary>
    public bool StallTimeout { get; set; }
    /// <summary>Seconds without progress before it exits; Gufo needs at least 60.</summary>
    public int StallTimeoutSeconds { get; set; } = 120;

    /// <summary>
    /// Text servers: keep the prompt cache on disk (--cache-disk), so long prompts survive
    /// restarts and updates. Off by default; it uses disk space up to <see cref="DiskCacheGb"/>.
    /// </summary>
    public bool DiskCache { get; set; }
    /// <summary>The cache folder; empty uses the prompt cache folder from Settings.</summary>
    public string DiskCacheDir { get; set; } = "";
    /// <summary>Most disk space the cache may use, in GB (Gufo's default is 8 GiB).</summary>
    public int DiskCacheGb { get; set; } = 8;

    /// <summary>
    /// 0.37.0: speech, voice and embedding servers: run on the XDNA NPU (Gufo's --npu) instead of the GPU, where Gufo
    /// supports it for the model. Off in Gufo; Gufo Manager turns it on for new servers that can use it.
    /// </summary>
    public bool Npu { get; set; }

    /// <summary>Any further `gufo serve` options, as typed on a command line.</summary>
    public string ExtraArgs { get; set; } = "";

    /// <summary>Start this server whenever Gufo Manager starts.</summary>
    public bool StartAutomatically { get; set; }

    /// <summary>
    /// Start it again if it stops without Gufo Manager stopping it (a crash, or a stop from
    /// outside), up to <see cref="CrashGuard.MaxRestarts"/> times in <see cref="CrashGuard.Window"/>.
    /// Off by default: a stop from outside Gufo Manager looks the same as a crash, and a
    /// deliberate stop shouldn't be undone.
    /// </summary>
    public bool RestartOnCrash { get; set; }

    /// <summary>
    /// Stop it after this many minutes with no connections and no new log lines; 0 (the default) never.
    /// Offered for extra servers, to free GPU memory they hold while nothing uses them.
    /// </summary>
    public int StopWhenIdleMinutes { get; set; }

    /// <summary>
    /// 0.59.2: the name the server answered to the last time it ran (Gufo's own name for the model, such as
    /// "Qwen4-35B-A3B", not the install id), and the <see cref="Model"/> it ran then. Lets Copy, the apps' settings check
    /// and the Gateway use the right name while the server is stopped.
    /// </summary>
    public string LastServedModel { get; set; } = "";
    public string LastServedFor { get; set; } = "";

    /// <summary>The remembered served name, when it is for the model this server runs now; else null.</summary>
    [System.Text.Json.Serialization.JsonIgnore]   // worked out, not saved: else it showed in Activity's settings changes
    public string? KnownServedName => LastServedModel.Length > 0 && string.Equals(LastServedFor, Model, StringComparison.OrdinalIgnoreCase) ? LastServedModel : null;

    public ServerProfile Clone() => (ServerProfile)MemberwiseClone();

    /// <summary>An id no existing server has: the kind ("asr"), then "asr-2", "asr-3"...</summary>
    public static string NewId(ServerKind kind, IEnumerable<ServerProfile> existing)
    {
        var baseId = kind.Subcommand();
        var id = baseId;
        for (int n = 2; existing.Any(p => p.Id == id); n++) id = $"{baseId}-{n}";
        return id;
    }

    /// <summary>
    /// Puts the Gufo options back to Gufo's defaults. What the server is (model, port, host, name)
    /// and Gufo Manager's own behaviour (start automatically, restart on crash) stay.
    /// </summary>
    public void ResetGufoOptions()
    {
        var d = new ServerProfile();
        Context = d.Context; Sessions = d.Sessions; Mtp = d.Mtp; UseSeparateMtpFile = d.UseSeparateMtpFile;
        StallTimeout = d.StallTimeout; StallTimeoutSeconds = d.StallTimeoutSeconds;
        DiskCache = d.DiskCache; DiskCacheDir = d.DiskCacheDir; DiskCacheGb = d.DiskCacheGb;
        ExtraArgs = d.ExtraArgs;
    }

    /// <summary>0.49.0: puts back the Gufo options of an earlier copy (Undo of <see cref="ResetGufoOptions"/>).</summary>
    public void RestoreGufoOptions(ServerProfile from)
    {
        Context = from.Context; Sessions = from.Sessions; Mtp = from.Mtp; UseSeparateMtpFile = from.UseSeparateMtpFile;
        StallTimeout = from.StallTimeout; StallTimeoutSeconds = from.StallTimeoutSeconds;
        DiskCache = from.DiskCache; DiskCacheDir = from.DiskCacheDir; DiskCacheGb = from.DiskCacheGb;
        ExtraArgs = from.ExtraArgs;
    }

    /// <summary>The Gufo options changed from Gufo's defaults, in words ("128k context", "2 sessions").</summary>
    public List<string> ChangesFromGufoDefaults()
    {
        var c = new List<string>();
        if (Kind == ServerKind.Llm && Context > 0) c.Add($"{Util.Display.ContextShort(Context)} context");
        if (Sessions > 0) c.Add(Sessions == 1 ? "1 session" : $"{Sessions} sessions");
        if (Kind == ServerKind.Llm && Mtp is { } m) c.Add(m ? "speed-up on" : "speed-up off");
        if (Kind == ServerKind.Llm && UseSeparateMtpFile) c.Add("separate MTP file");
        if (Kind == ServerKind.Llm && StallTimeout) c.Add($"stop if it hangs {StallTimeoutSeconds} s");
        if (Kind == ServerKind.Llm && DiskCache) c.Add("prompt cache on disk");
        if (Kind != ServerKind.Llm && Npu) c.Add("on the NPU");
        if (!string.IsNullOrWhiteSpace(ExtraArgs)) c.Add("extra options");
        return c;
    }
}
