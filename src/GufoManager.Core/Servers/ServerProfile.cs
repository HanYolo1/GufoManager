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

/// <summary>One server Gufo Manager can start: what it runs and with which options.</summary>
public sealed class ServerProfile
{
    /// <summary>Stable id; also names the log file.</summary>
    public string Id { get; set; } = "text";
    public string Name { get; set; } = "Text model";
    public ServerKind Kind { get; set; } = ServerKind.Llm;

    /// <summary>An installed model id, a Hugging Face repository, or a path to a GGUF file.</summary>
    public string Model { get; set; } = "";

    /// <summary>Bind address; empty uses Gufo's default (127.0.0.1).</summary>
    public string Host { get; set; } = "";
    public int Port { get; set; } = 8080;

    /// <summary>Text servers: context tokens per session; 0 uses the model's native context.</summary>
    public int Context { get; set; } = 131072;

    /// <summary>Preallocated GPU request sessions; 0 uses Gufo's default.</summary>
    public int Sessions { get; set; } = 2;

    /// <summary>
    /// Text servers: speculative decoding with the model's draft part, as Gufo's catalog lists it:
    /// MTP (Qwen4), DFlash2 (Qwen3.8 27B) or DSpark. The name is kept for saved settings.
    /// </summary>
    public bool Mtp { get; set; } = true;

    /// <summary>
    /// Use the MTP part of the main weights even when the separate MTP file is installed
    /// (measured the same speed on Qwen4 35B-A3B, with about 300 MB less GPU memory).
    /// </summary>
    public bool MtpFromWeights { get; set; }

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
    /// <summary>The cache folder; empty uses "cache" beside the models folder.</summary>
    public string DiskCacheDir { get; set; } = "";
    /// <summary>Most disk space the cache may use, in GB (Gufo's default is 8 GiB).</summary>
    public int DiskCacheGb { get; set; } = 8;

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

    public ServerProfile Clone() => (ServerProfile)MemberwiseClone();
}
