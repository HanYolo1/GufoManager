using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using GufoManager.Core.Gufo;
using GufoManager.Core.Settings;

namespace GufoManager.Core.Servers;

/// <summary>
/// External: something this app can't control is using the profile's port, typically a gufo
/// started from an administrator window (its command line can't be read, nor can it be stopped).
/// </summary>
public enum ServerState { Stopped, Starting, Running, External }

public sealed record ServerStatus(
    ServerState State, int? Pid, string? CommandLine, IReadOnlyList<string> ServedModels, int? ContextLength,
    string? ExternalReason = null)
{
    public static readonly ServerStatus Stopped = new(ServerState.Stopped, null, null, Array.Empty<string>(), null);
}

/// <summary>Starts, stops and watches `gufo serve` processes for the configured profiles.</summary>
public sealed class ServerManager
{
    private readonly Func<AppSettings> _settings;
    private readonly GufoCli _cli;
    private static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(1.5) };

    public ServerManager(Func<AppSettings> settings, GufoCli cli)
    {
        _settings = settings;
        _cli = cli;
    }

    /// <summary>The running gufo server on this profile's port, if any.</summary>
    public static GufoProcess? FindProcess(ServerProfile p, IEnumerable<GufoProcess> processes) =>
        p.IsOtherEngine
            ? processes.FirstOrDefault(x => !x.IsGufo && Engines.Find(p.Engine) is { } e &&
                                            string.Equals(x.ExePath, e.Exe, StringComparison.OrdinalIgnoreCase) && Engines.ServesPort(x.CommandLine, p.Port))
            : processes.FirstOrDefault(x => x.Serve?.Port == p.Port);

    // Every /v1/models request is a line in the server's log, so once a server has answered,
    // ask again only now and then: while the same process is alive it keeps serving the same model.
    public static readonly TimeSpan RecheckRunningAfter = TimeSpan.FromSeconds(60);

    /// <summary>A failed check of an other server is tried again this soon, so one that was still loading doesn't read "not answering" for a minute.</summary>
    public static readonly TimeSpan RecheckFailedAfter = TimeSpan.FromSeconds(10);

    /// <summary>An other server card's status check text; one that hasn't answered since it started is still loading.</summary>
    public static string HealthText(bool answered, bool answeredBefore, DateTime now) =>
        answered ? $"answering ({now:HH:mm})"
        : answeredBefore ? $"not answering ({now:HH:mm})"
        : $"loading, not answering yet ({now:HH:mm})";
    private readonly Dictionary<int, (ServerStatus Status, DateTime At)> _lastRunning = new();

    public async Task<ServerStatus> GetStatusAsync(ServerProfile p, IReadOnlyList<GufoProcess> processes, CancellationToken ct = default)
    {
        var proc = FindProcess(p, processes);
        if (proc is null)
        {
            lock (_lastRunning) _lastRunning.Remove(p.Port);
            if (!PortInUse(p.Port)) return ServerStatus.Stopped;
            var (m, c) = await QueryModelsAsync(p.Port, p.Kind, p.ApiPath, ct).ConfigureAwait(false);
            return new ServerStatus(ServerState.External, null, null, m ?? (IReadOnlyList<string>)Array.Empty<string>(), c,
                ExternalReasonFor(p.Port, processes));
        }
        lock (_lastRunning)
        {
            if (_lastRunning.TryGetValue(p.Port, out var last) && last.Status.Pid == proc.Pid
                && DateTime.UtcNow - last.At < RecheckRunningAfter)
                return last.Status;
        }
        var (models, ctx) = await QueryModelsAsync(p.Port, p.Kind, p.ApiPath, ct).ConfigureAwait(false);
        var state = models is null ? ServerState.Starting : ServerState.Running;
        var status = new ServerStatus(state, proc.Pid, proc.CommandLine, models ?? (IReadOnlyList<string>)Array.Empty<string>(), ctx);
        lock (_lastRunning)
        {
            if (state == ServerState.Running) _lastRunning[p.Port] = (status, DateTime.UtcNow);
            else _lastRunning.Remove(p.Port);
        }
        return status;
    }

    /// <summary>Whether anything is listening on this TCP port on this machine.</summary>
    public static bool PortInUse(int port)
    {
        try
        {
            return System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners().Any(e => e.Port == port);
        }
        catch (System.Net.NetworkInformation.NetworkInformationException) { return false; }
    }

    /// <summary>
    /// Why a port can't be listened on, from the error: Windows reserves some ranges for Hyper-V, WSL or Docker
    /// (access denied), which isn't "another program has it".
    /// </summary>
    public static string PortProblem(int port, System.Net.Sockets.SocketException e) =>
        e.SocketErrorCode == System.Net.Sockets.SocketError.AccessDenied
            ? $"Windows reserves port {port} (Hyper-V, WSL or Docker keep some ranges; \"netsh int ipv4 show excludedportrange protocol=tcp\" lists them)"
            : $"another program has port {port}";

    /// <summary>Explains who holds a port that no gufo this app can see is serving.</summary>
    public static string ExternalReasonFor(int port, IEnumerable<GufoProcess> processes) =>
        ExternalReasonFor(port, processes, Util.TcpTable.Read(), PortHolder.Describe);

    /// <summary>As above, with the TCP table and a way to name a process given (for tests).</summary>
    public static string ExternalReasonFor(int port, IEnumerable<GufoProcess> processes, IReadOnlyList<Util.TcpRow> tcp, Func<int, string?> describe)
    {
        var holder = PortHolder.ListenerPid(tcp, port);
        var list = processes.ToList();
        if (list.Any(x => !x.CanRead) && (holder is null || list.Any(x => x.Pid == holder && !x.CanRead)))
            return "A Gufo server is running as administrator (started from an admin window), so Gufo Manager can't see or stop it. Stop it in that window, then start it here.";
        if (holder is { } pid && describe(pid) is { } who)
            return $"Port {port} is held by {who}, not by a Gufo server. Close that program, or choose a different port.";
        return $"Another program is already using port {port}. Stop it, or choose a different port.";
    }

    /// <summary>Asks the server what it serves; null while it isn't answering yet.</summary>
    public static async Task<(List<string>? Models, int? Context)> QueryModelsAsync(int port, ServerKind kind, string apiPath = "/v1", CancellationToken ct = default)
    {
        try
        {
            using var resp = await Http.GetAsync($"http://127.0.0.1:{port}{apiPath}/models", ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                // Servers without a model list still answer once they are up.
                return kind == ServerKind.Llm ? (null, null) : (new List<string>(), null);
            }
            using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), cancellationToken: ct).ConfigureAwait(false);
            var list = new List<string>(); int? ctx = null;
            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in data.EnumerateArray())
                {
                    if (m.TryGetProperty("id", out var id) && id.GetString() is { } s) list.Add(s);
                    if (ctx is null && m.TryGetProperty("context_length", out var c) && c.TryGetInt32(out var ci)) ctx = ci;
                }
            }
            return (list, ctx);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            return (null, null);
        }
    }

    /// <summary>Gufo's model catalog as last read (set by whoever reads it; read here on first need).</summary>
    private volatile ModelCatalog? _catalog;
    /// <summary>Gufo's model catalog as last read; set from the Models page's refresh or read here when needed.</summary>
    public ModelCatalog? Catalog { get => _catalog; set => _catalog = value; }

    public bool SupportsMtp(string model) =>
        ServerArgs.SupportsMtp(model, Catalog, InstalledManifest.Load(_settings().ModelsDir));

    /// <summary>
    /// The --mtp-model file for a profile: the model's installed MTP component if it has one,
    /// else its weights (whose GGUF carries the MTP head), or a hand-picked GGUF itself.
    /// </summary>
    public string? MtpFileFor(ServerProfile p)
    {
        if (p.Kind != ServerKind.Llm || p.Mtp == false) return null;
        var s = _settings();
        if (ServerArgs.IsGgufPath(p.Model)) return p.Mtp == true && File.Exists(p.Model) ? p.Model : null;
        EnsureCatalog();
        if (!ServerArgs.WantsDraft(p, Catalog)) return null;
        var man = InstalledManifest.Load(s.ModelsDir);
        if (!ServerArgs.SupportsMtp(p.Model, Catalog, man)) return null;
        var separate = p.UseSeparateMtpFile ? man?.ComponentPath(s.ModelsDir, p.Model, "mtp") : null;
        var fromManifest = separate ?? man?.WeightsPath(s.ModelsDir, p.Model);
        if (fromManifest is not null) return fromManifest;
        var dir = Path.Combine(s.ModelsDir, p.Model);
        if (!Directory.Exists(dir)) return null;
        return Directory.EnumerateFiles(dir, "*00001-of-*.gguf", SearchOption.AllDirectories).FirstOrDefault();
    }

    private DateTime _helpFor;
    /// <summary>One refresh of the help and catalog at a time; it guards <see cref="_helpFor"/> too.</summary>
    private readonly SemaphoreSlim _refreshing = new(1, 1);

    /// <summary>
    /// True on a thread with a message loop (the UI thread): there gufo.exe is never run and waited for (0.34.1), since
    /// the window would freeze until it answers. The cached help and catalog are used and refreshed in the background.
    /// </summary>
    private static bool OnUiThread => SynchronizationContext.Current is not null;

    /// <summary>
    /// Reads the --speculative modes the installed Gufo lists (0.30.0), once per gufo.exe, so a draft method a later
    /// Gufo adds works without a Gufo Manager update. On the UI thread it only starts that read in the background.
    /// </summary>
    public void EnsureServeHelp()
    {
        if (OnUiThread) { if (HelpIsStale()) _ = Task.Run(EnsureServeHelp); return; }
        _refreshing.Wait();
        try
        {
            var exe = _settings().GufoExe;
            var stamp = File.Exists(exe) ? File.GetLastWriteTimeUtc(exe) : default;
            if (stamp == default || stamp == _helpFor) return;
            _helpFor = stamp;
            var r = _cli.RunAsync(new[] { "serve", "llm", "--help" }, null).GetAwaiter().GetResult();
            if (r.Ok) ServerArgs.HelpModes = ServerArgs.ParseSpeculativeModes(r.Output);
            // 0.37.0: which other kinds take --npu, and for which models.
            var npu = new Dictionary<ServerKind, IReadOnlyList<string>>();
            foreach (var k in Enum.GetValues<ServerKind>().Where(k => k != ServerKind.Llm))
            {
                var h = _cli.RunAsync(new[] { "serve", k.Subcommand(), "--help" }, null).GetAwaiter().GetResult();
                if (h.Ok && ServerArgs.ParseNpuModels(h.Output) is { } models) npu[k] = models;
            }
            ServerArgs.NpuHelp = npu;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { }
        finally { _refreshing.Release(); }
    }

    private bool HelpIsStale()
    {
        try
        {
            var exe = _settings().GufoExe;
            return File.Exists(exe) && File.GetLastWriteTimeUtc(exe) != _helpFor;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private void EnsureCatalog()
    {
        EnsureServeHelp();
        if (Catalog is not null) return;
        if (OnUiThread) { _ = Task.Run(EnsureCatalog); return; }
        _refreshing.Wait();
        try { Catalog ??= _cli.GetCatalogAsync(registry: false).GetAwaiter().GetResult(); }
        catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception) { }
        finally { _refreshing.Release(); }
    }

    /// <summary>Gufo's recommended setup for a model's speed-up (see <see cref="ServerArgs.RecommendsDraft"/>).</summary>
    public bool RecommendsDraft(string model) => ServerArgs.RecommendsDraft(model, Catalog);

    public bool SupportsDraft(string model) =>
        ServerArgs.SupportsDraft(model, Catalog, InstalledManifest.Load(_settings().ModelsDir));

    /// <summary>
    /// The draft model a profile runs with: MTP for models that have an MTP head (as before),
    /// otherwise an installed DFlash2 or DSpark part from the model's install record. The
    /// option that passes the file is the one the catalog gives for that part.
    /// </summary>
    public ServerArgs.Draft? DraftFor(ServerProfile p)
    {
        EnsureServeHelp();
        // 0.41.0: the user's own model says which speed-up it uses (its MTP block, or a DFlash2 drafter).
        if (p.Kind == ServerKind.Llm && Models.OwnModels.Find(p.OwnModel) is { } own) return Models.OwnModels.Draft(own);
        var mtp = MtpFileFor(p);
        if (mtp is not null) return ServerArgs.Draft.Mtp(mtp);
        if (p.Kind != ServerKind.Llm || ServerArgs.IsGgufPath(p.Model) || !ServerArgs.WantsDraft(p, Catalog)) return null;
        var s = _settings();
        var man = InstalledManifest.Load(s.ModelsDir);
        foreach (var c in man?.Find(p.Model.Trim())?.Components ?? Enumerable.Empty<InstalledComponent>())
        {
            if (ServerArgs.SpeculativeMode(c.Role, c.Option) is not { } mode || mode == "mtp") continue;
            if (man!.ComponentPath(s.ModelsDir, p.Model.Trim(), c.Role) is not { } file) continue;
            var option = c.Option is { Length: > 0 } o && o.StartsWith("--", StringComparison.Ordinal) ? o : ServerArgs.DraftOption(mode);
            return new ServerArgs.Draft(mode, option, file);
        }
        return null;
    }

    /// <summary>
    /// The prompt-cache folder: the profile's own, else the app's (Settings), else "cache" beside the
    /// models folder (settings from before there was an app-wide one).
    /// </summary>
    public string DiskCacheDirFor(ServerProfile p) => DiskCacheDirFor(p, _settings());

    public static string DiskCacheDirFor(ServerProfile p, AppSettings s)
    {
        if (!string.IsNullOrWhiteSpace(p.DiskCacheDir)) return p.DiskCacheDir.Trim();
        if (!string.IsNullOrWhiteSpace(s.CacheDir)) return s.CacheDir.Trim();
        var models = s.ModelsDir.TrimEnd('\\', '/');
        return Path.Combine(Path.GetDirectoryName(models) ?? models, "cache");
    }

    public List<string> ArgumentsFor(ServerProfile p) =>
        p.IsOtherEngine
            ? Engines.Find(p.Engine) is { } e ? Engines.Arguments(e, p) : new List<string>()
            : ServerArgs.Build(p, DraftFor(p), p.DiskCache ? DiskCacheDirFor(p) : null, Models.OwnModels.Find(p.OwnModel));

    /// <summary>
    /// Where a profile's draft model comes from (MTP file, main weights' MTP part, DFlash2...),
    /// and a draft part Gufo offers that isn't installed.
    /// </summary>
    public MtpSource DescribeMtp(ServerProfile p)
    {
        var file = MtpFileFor(p);
        if (file is null)
        {
            var draft = DraftFor(p);
            if (draft is not null)
                return new MtpSource(draft.Mode == "dspark" ? MtpSourceKind.DSpark : MtpSourceKind.DFlash2, draft.File, null);
            if (p.Kind != ServerKind.Llm || ServerArgs.IsGgufPath(p.Model) || !ServerArgs.WantsDraft(p, Catalog)) return new MtpSource(MtpSourceKind.None, null, null);
            // A draft part the catalog lists for this model but that isn't on disk: offer it.
            var s0 = _settings();
            var man0 = InstalledManifest.Load(s0.ModelsDir);
            var missing = Catalog?.Find(p.Model.Trim())?.Components.FirstOrDefault(c =>
                ServerArgs.SpeculativeMode(c.Role, c.Option) is { } m && m != "mtp" && !ModelParts.IsInstalled(man0, s0.ModelsDir, p.Model.Trim(), c.Role));
            return new MtpSource(MtpSourceKind.None, null, missing);
        }
        if (ServerArgs.IsGgufPath(p.Model)) return new MtpSource(MtpSourceKind.HandPicked, file, null);
        var s = _settings();
        var man = InstalledManifest.Load(s.ModelsDir);
        bool hasSeparate = ModelParts.IsInstalled(man, s.ModelsDir, p.Model, "mtp");
        if (hasSeparate && p.UseSeparateMtpFile) return new MtpSource(MtpSourceKind.SeparateFile, file, null, true);
        if (hasSeparate) return new MtpSource(MtpSourceKind.MainWeights, file, null, true);
        var offer = Catalog?.Find(p.Model)?.OptionalComponents.FirstOrDefault(c => c.Role.Equals("mtp", StringComparison.OrdinalIgnoreCase));
        return new MtpSource(MtpSourceKind.MainWeights, file, offer);
    }

    /// <summary>
    /// Starts the server in the background. Output goes straight to the profile's log file
    /// (through cmd.exe), so the server keeps running and logging when this app closes.
    /// Returns an error message, or null on success.
    /// </summary>
    public string? Start(ServerProfile p)
    {
        // Redesign review: a profile's context only for a profile's start; by hand, an app, MCP or a crash restart: its own.
        if (!p.ProfileStart) p.RunContext = 0;
        p.ProfileStart = false;
        if (p.IsOtherEngine) return StartEngine(p);
        if (TryBeginStart() is not { } begun) return StartsHeldText;
        using (begun) return StartGufo(p);
    }

    /// <summary>
    /// For anything else that starts gufo.exe and keeps it running (a download, a quality check): null while an update
    /// holds starts back, else a mark to dispose once the process has started, so an update that begins just then sees it.
    /// </summary>
    public IDisposable? TryBeginStart()
    {
        lock (_startGate)
        {
            if (_startsHeld) return null;
            _starting++;
        }
        return new StartMark(this);
    }

    private sealed class StartMark(ServerManager owner) : IDisposable
    {
        private ServerManager? _owner = owner;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _owner, null) is { } o) lock (o._startGate) { o._starting--; o._lastStart = Environment.TickCount64; }
        }
    }

    // 0.65.4: while a Gufo update swaps the Gufo folder, nothing may start Gufo from it (an app through the Gateway, an
    // agent, a rule, a click): the running gufo.exe would keep the folder locked and the swap would fail.
    private readonly object _startGate = new();
    private bool _startsHeld;
    private int _starting;
    private long _lastStart = -StartSettleMs;
    /// <summary>cmd.exe starts gufo.exe a moment after <see cref="Start"/> returns; the update must see that process to stop it.</summary>
    private const int StartSettleMs = 1500;

    public const string StartsHeldText = "Gufo is being updated, so nothing starts until that's done. Try again in a minute.";

    /// <summary>True while an update or rollback holds starts back.</summary>
    public bool StartsHeld { get { lock (_startGate) return _startsHeld; } }

    /// <summary>
    /// Holds back every start of a Gufo server until disposed, once the starts in progress are through. Only the holder
    /// may start servers meanwhile (<see cref="StartHold.Start"/>). Other engines aren't in the Gufo folder: they still start.
    /// </summary>
    public async Task<StartHold> HoldStartsAsync()
    {
        lock (_startGate)
        {
            if (_startsHeld) throw new InvalidOperationException("Another Gufo update is already running.");
            _startsHeld = true;
        }
        while (true)
        {
            long wait;
            lock (_startGate) wait = _starting > 0 ? 50 : _lastStart + StartSettleMs - Environment.TickCount64;
            if (wait <= 0) return new StartHold(this);
            await Task.Delay((int)Math.Min(wait, StartSettleMs)).ConfigureAwait(false);
        }
    }

    public sealed class StartHold : IDisposable
    {
        private ServerManager? _owner;
        internal StartHold(ServerManager owner) => _owner = owner;

        /// <summary>Starts a server although starts are held back: the update bringing its servers back.</summary>
        public string? Start(ServerProfile p) =>
            _owner is not { } o ? throw new ObjectDisposedException(nameof(StartHold)) : p.IsOtherEngine ? o.StartEngine(p) : o.StartGufo(p);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _owner, null) is { } o) lock (o._startGate) o._startsHeld = false;
        }
    }

    private string? StartGufo(ServerProfile p)
    {
        var s = _settings();
        if (!File.Exists(s.GufoExe)) return $"gufo.exe isn't at {s.GufoExe}. Install Gufo on Settings > Updates, or pick its folder in Settings.";
        if (s.HardwareProblem is { } hw) return hw;
        if (string.IsNullOrWhiteSpace(p.Model)) return "Choose a model first.";
        var running = FindProcess(p, GufoProcesses.List());
        if (running is not null) return $"Something is already serving on port {p.Port}.";
        if (PortInUse(p.Port)) return ExternalReasonFor(p.Port, GufoProcesses.List());

        var log = s.LogFileFor(p);
        try { Directory.CreateDirectory(Path.GetDirectoryName(log)!); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { return $"Couldn't create the log folder {Path.GetDirectoryName(log)}: {Util.ErrorHints.Explain(e)}"; }
        if (p.Kind == ServerKind.Llm && p.DiskCache)
        {
            var cache = DiskCacheDirFor(p);
            try { Directory.CreateDirectory(cache); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { return $"Couldn't create the prompt-cache folder {cache}: {Util.ErrorHints.Explain(e)}"; }
        }
        var args = ArgumentsFor(p);
        foreach (var a in args)
            if (!CmdLaunch.SafeArgument(a))
                return $"This option has a %, a quote or a line break, which can't be passed to gufo safely: {a}";
        if (!CmdLaunch.SafePath(s.GufoExe) || !CmdLaunch.SafePath(log))
            return $"Gufo's folder or the log folder has a % or \" in its path, which cmd.exe can't take: {s.GufoExe}, {log}";
        var cmd = CmdLaunch.Arguments(s.GufoExe, ServerArgs.Join(args), log)!;

        GufoManager.Core.Util.LogRotation.RollIfLarge(log);
        AppendHeader(log, $"gufo {ServerArgs.Join(args)}");
        var psi = new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe", cmd)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = s.GufoDir,
        };
        GufoCli.ApplyEnvironment(psi.Environment, s);
        using var proc = Process.Start(psi);
        return proc is null ? "Couldn't start cmd.exe." : null;
    }

    /// <summary>
    /// 0.36.0: starts a server run by another engine: the engine's program with its command line filled in, output to
    /// the server's log as for Gufo. Nothing of Gufo's (its folder, its environment) is used.
    /// </summary>
    private string? StartEngine(ServerProfile p)
    {
        var s = _settings();
        if (Engines.Find(p.Engine) is not { } e) return "This server's engine isn't registered any more. Pick one in its settings, or add it under Settings > Other engines.";
        if (Engines.Problem(e) is { } problem) return $"{e.Name}: {problem}";
        if (Engines.NeedsModel(e) && string.IsNullOrWhiteSpace(p.Model)) return "Choose a model first.";
        var procs = GufoProcesses.List();
        if (FindProcess(p, procs) is not null) return $"Something is already serving on port {p.Port}.";
        if (PortInUse(p.Port)) return ExternalReasonFor(p.Port, procs);

        var log = s.LogFileFor(p);
        try { Directory.CreateDirectory(Path.GetDirectoryName(log)!); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        { return $"Couldn't create the log folder {Path.GetDirectoryName(log)}: {Util.ErrorHints.Explain(x)}"; }
        var args = Engines.Arguments(e, p);
        foreach (var a in args)
            if (!CmdLaunch.SafeArgument(a))
                return $"This option has a %, a quote or a line break, which can't be passed to gufo safely: {a}";
        if (!CmdLaunch.SafePath(log)) return $"The log folder has a % or \" in its path, which cmd.exe can't take: {log}";
        var cmd = CmdLaunch.Arguments(e.Exe, ServerArgs.Join(args), log)!;

        Util.LogRotation.RollIfLarge(log);
        AppendHeader(log, $"{e.Name}: {Path.GetFileName(e.Exe)} {ServerArgs.Join(args)}");
        var psi = new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe", cmd)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(e.Exe)!,
        };
        using var proc = Process.Start(psi);
        return proc is null ? "Couldn't start cmd.exe." : null;
    }

    /// <summary>Stops the server on this profile's port and waits until it has released the GPU and its log.</summary>
    /// <summary>The processes <see cref="StopAsync"/> stops for a profile: whatever serves its port (gufo, or its registered engine).</summary>
    public static List<GufoProcess> ProcessesFor(ServerProfile p, IReadOnlyList<GufoProcess> all) =>
        p.IsOtherEngine
            ? all.Where(x => FindProcess(p, new[] { x }) is not null).ToList()
            : all.Where(x => x.Serve?.Port == p.Port).ToList();

    /// <summary>0.64.0: the profiles StopAsync would actually stop something for (the text server included), e.g. to count them before Quit.</summary>
    public static List<ServerProfile> WouldStop(IEnumerable<ServerProfile> profiles, IReadOnlyList<GufoProcess> all) =>
        profiles.Where(p => ProcessesFor(p, all).Count > 0).ToList();

    public async Task StopAsync(ServerProfile p)
    {
        // WMI off the caller's thread: a UI thread must never block.
        var all = await Task.Run(GufoProcesses.List).ConfigureAwait(false);
        var procs = ProcessesFor(p, all);
        if (procs.Count == 0) return;
        await GufoProcesses.KillAndWaitAsync(procs.Select(x => x.Pid), procs.Select(x => x.ParentPid)).ConfigureAwait(false);
    }

    public async Task<string?> RestartAsync(ServerProfile p)
    {
        if (!p.IsOtherEngine && StartsHeld) return StartsHeldText;
        await StopAsync(p).ConfigureAwait(false);
        return Start(p);
    }

    /// <summary>
    /// Stops every gufo process (servers, downloads) running from this Gufo folder, e.g. before
    /// replacing it. Gufo copies elsewhere (another install, a test folder) are left alone.
    /// </summary>
    public static async Task StopAllGufoAsync(string gufoDir)
    {
        var procs = GufoProcesses.InFolder(await Task.Run(GufoProcesses.List).ConfigureAwait(false), gufoDir);
        if (procs.Count == 0) return;
        await GufoProcesses.KillAndWaitAsync(procs.Select(x => x.Pid), procs.Select(x => x.ParentPid)).ConfigureAwait(false);
    }

    private static void AppendHeader(string log, string line)
    {
        var text = $"\r\n==== {DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}\r\n";
        for (int i = 0; i < 20; i++)
        {
            try { File.AppendAllText(log, text); return; }
            catch (IOException) { Thread.Sleep(250); }
            catch (UnauthorizedAccessException) { return; }   // gufo's own write will fail visibly in the status
        }
    }
}

public enum MtpSourceKind { None, SeparateFile, MainWeights, HandPicked, DFlash2, DSpark }

/// <param name="File">The file passed as --mtp-model.</param>
/// <param name="Offered">The optional separate MTP file in Gufo's catalog, when it isn't installed.</param>
/// <param name="SeparateInstalled">The separate MTP file is installed (so there is a choice).</param>
public sealed record MtpSource(MtpSourceKind Kind, string? File, CatalogComponent? Offered, bool SeparateInstalled = false);