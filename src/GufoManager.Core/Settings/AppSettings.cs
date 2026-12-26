using GufoManager.Core.Servers;

namespace GufoManager.Core.Settings;

/// <summary>Everything Gufo Manager remembers between runs.</summary>
/// <summary>When Gufo Manager keeps the PC awake.</summary>
public enum KeepAwakeMode { Off, WhileWorking, WhileServing }

public sealed class AppSettings
{
    // The folders are filled in by SettingsStore.CreateDefaults from what's on this PC (where gufo.exe is,
    // GUFO_MODELS_DIR / HF_HOME or Gufo's own defaults, %LOCALAPPDATA%\GufoManager). A settings.json
    // that already has them keeps them.

    /// <summary>Where gufo.exe and its libraries live; updates replace this folder.</summary>
    public string GufoDir { get; set; } = "";

    /// <summary>GUFO_MODELS_DIR: models Gufo downloads and manages.</summary>
    public string ModelsDir { get; set; } = "";

    /// <summary>Hand-downloaded GGUF files offered in the model picker.</summary>
    public string GgufDir { get; set; } = "";

    /// <summary>HF_HOME: the shared Hugging Face cache.</summary>
    public string HfHome { get; set; } = "";

    /// <summary>One log file per server profile.</summary>
    public string LogDir { get; set; } = "";

    /// <summary>
    /// Prompt cache on disk, for servers that don't set their own folder. Null (settings from before
    /// this option): "cache" beside the models folder, as before.
    /// </summary>
    public string? CacheDir { get; set; }

    /// <summary>What `gufo diagnose` said this PC lacks (null: supported, or not checked yet).</summary>
    public string? HardwareProblem { get; set; }

    /// <summary>Which gufo.exe the hardware check ran with (path and file time), so a new Gufo checks again.</summary>
    public string? HardwareCheckedFor { get; set; }

    public List<ServerProfile> Servers { get; set; } = new();

    /// <summary>0.36.0: inference engines other than Gufo the user registered (Settings > Other engines).</summary>
    public List<GufoManager.Core.Servers.EngineDef> Engines { get; set; } = new();

    /// <summary>0.41.0: models the user brought (Models > Bring your own model), with their speed-up, vision part and samplers.</summary>
    public List<GufoManager.Core.Models.OwnModel> OwnModels { get; set; } = new();

    /// <summary>0.60.0: more folders "Find models on this PC" looks in (Models > Bring your own model > Add a folder...).</summary>
    public List<string> ModelFolders { get; set; } = new();

    /// <summary>Groups: named sets of servers to run (Run page, tray menu).</summary>
    public List<ModelGroup> Groups { get; set; } = new();
    /// <summary>What a new group's rules start as.</summary>
    public GroupRules NewGroupRules { get; set; } = new();
    /// <summary>How long a question about a start waits for an answer, in seconds.</summary>
    public int StartAnswerSeconds { get; set; } = 60;
    /// <summary>A start for an app may stop models the user started by hand (off by default).</summary>
    public bool MayStopHandStarted { get; set; }


    public bool StartWithWindows { get; set; }
    /// <summary>Started with Windows: seconds to wait before starting servers (0 to 600).</summary>
    public int LoginStartDelaySeconds { get; set; } = GufoManager.Core.Util.LoginStart.DefaultDelaySeconds;
    /// <summary>Started with Windows on battery: servers wait until the PC is plugged in.</summary>
    public bool LoginStartOnlyOnPower { get; set; }
    /// <summary>The main window's last position and size (null: centred, sized to the screen).</summary>
    public GufoManager.Core.Util.WindowBounds? Window { get; set; }

    /// <summary>The Gufo Manager version that last saved these settings (null: before 0.15.0). A new version backs them up first.</summary>
    public string? LastVersion { get; set; }

    /// <summary>Sections the user opened (true) or closed (false), by name; the others keep their default.</summary>
    public Dictionary<string, bool> OpenSections { get; set; } = new();

    public bool CloseToTray { get; set; } = true;
    public bool StopServersOnExit { get; set; }

    public bool CheckForUpdatesOnStart { get; set; } = true;
    public bool IncludePrereleases { get; set; }

    /// <summary>Check GitHub once a day for a newer Gufo Manager and say so (never installs without asking).</summary>
    public bool CheckForAppUpdates { get; set; } = true;

    /// <summary>After a Gufo update, measure the text server once and warn on a clear slowdown (only when it was measured before).</summary>
    public bool CheckSpeedAfterGufoUpdate { get; set; } = true;

    /// <summary>0.38.0: the AMD driver seen last time, to notice a driver update (<see cref="Util.GpuDriver"/>).</summary>
    public string? LastGpuDriver { get; set; }

    /// <summary>When Gufo Manager last looked for a newer version of itself.</summary>
    public DateTimeOffset? AppUpdateCheckedAt { get; set; }

    /// <summary>The newer Gufo Manager version last announced, so each one is announced once.</summary>
    public string? AppUpdateAnnounced { get; set; }

    /// <summary>How many previous Gufo versions to keep for rollback.</summary>
    public int KeepBackups { get; set; } = 2;

    /// <summary>Warn before a start would take GPU memory past this share of the total (50 to 99).</summary>
    public int GpuWarnPercent { get; set; } = 90;

    /// <summary>Keep the PC from sleeping: never (default), while a request runs, or while a server runs.</summary>
    public KeepAwakeMode KeepAwake { get; set; } = KeepAwakeMode.Off;

    /// <summary>Show Windows notifications (a server ready, an update found...). Off still shows problems unless <see cref="HideProblemNotices"/>.</summary>
    public bool ShowNotifications { get; set; } = true;

    /// <summary>With notifications off: also hide problems (a server stopping by itself, keeps stopping, couldn't start).</summary>
    public bool HideProblemNotices { get; set; }

    /// <summary>
    /// Newer model files and official builds already announced with a notification (0.29.0), so each is announced once.
    /// Only what's still pending is kept.
    /// </summary>
    public List<string> AnnouncedModelNotes { get; set; } = new();

    /// <summary>
    /// Server types picked for model types (Gufo extensions) this version doesn't know (0.30.0): extension to the
    /// `gufo serve` subcommand ("image").
    /// </summary>
    public Dictionary<string, string> ExtensionKinds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>0.59.2: models' nicknames, by <see cref="ModelNicknames.Key"/> (see <see cref="ModelNicknames"/>).</summary>
    public Dictionary<string, string> ModelNicknames { get; set; } = new();

    /// <summary>The Gufo version a model type this version doesn't know was first seen with (0.30.0).</summary>
    public Dictionary<string, string> NewKindsSeen { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The Gufo version whose "What changed" card on Settings > Updates was dismissed (0.31.0).</summary>
    public string? DismissedGufoChanges { get; set; }

    /// <summary>The GPU's memory in bytes, as Gufo last reported it at load (0: not seen yet).</summary>
    public long GpuTotalBytes { get; set; }

    /// <summary>GPU memory each model used when it last ran here, by model (for the warning before a start).</summary>
    public Dictionary<string, long> MeasuredGpuBytes { get; set; } = new();

    /// <summary>
    /// 0.57.0: servers listen only on this PC, whatever a server's address or extra options say (Settings > Privacy).
    /// On by default; turned off once when upgrading if a server already asked for a network address, so it keeps working.
    /// </summary>
    public bool OnlyThisDevice { get; set; } = true;

    /// <summary>0.57.0: the upgrade check above has run.</summary>
    public bool OnlyThisDeviceChecked { get; set; }

    /// <summary>0.58.0: last week's summary as a notification on Mondays (Usage page).</summary>
    public bool WeeklySummaryNotify { get; set; } = true;

    /// <summary>0.58.0: the Monday ("2026-12-14") whose week's summary was last announced.</summary>
    public string? WeeklySummaryShown { get; set; }

    /// <summary>0.56.0: the context and sessions each of those runs had ("131072x2"), for the context calculator.</summary>
    public Dictionary<string, string> MeasuredGpuShapes { get; set; } = new();

    /// <summary>GitHub repository the Gufo releases come from (owner/name).</summary>
    public string ReleaseRepo { get; set; } = "gufo-org/gufo";

    /// <summary>Stay on this Gufo version: newer releases are listed but not offered or announced (null: not pinned).</summary>
    public string? PinnedGufoVersion { get; set; }

    /// <summary>An update to install later ("tonight"), once its time has come and no server is busy.</summary>
    public GufoManager.Core.Updates.ScheduledUpdate? ScheduledUpdate { get; set; }

    /// <summary>The agent tools (MCP), for everyone: off, neither programs, connections nor devices get them. The endpoint
    /// is http://127.0.0.1:McpPort/mcp, this PC only. On by default.</summary>
    public bool McpEnabled { get; set; } = true;

    public int McpPort { get; set; } = GufoManager.Core.Mcp.McpSettings.DefaultPort;

    /// <summary>Programs on this PC without a connection may start and stop servers and switch groups through MCP (off by
    /// default). Connections and devices have their own permission: see <see cref="Mcp.AgentAccess"/>.</summary>
    public bool McpControl { get; set; }
    /// <summary>Redesign: with <see cref="McpControl"/>, those programs may also create, edit and delete groups and setups
    /// (their safe settings only). Off by default.</summary>
    public bool McpManage { get; set; }
    /// <summary>0.47.0: Advanced view (every option) or Simple (expert options hidden). Null until first decided: Simple for a new install, Advanced for an existing one.</summary>
    public bool? AdvancedView { get; set; }

    /// <summary>0.59.2: "System" (follow Windows), "Light" or "Dark".</summary>
    public string Theme { get; set; } = "System";
    /// <summary>0.49.0: ask before reversible changes (deleting a group, resetting options...) instead of offering Undo after them.</summary>
    public bool AskBeforeReversible { get; set; }
    /// <summary>
    /// 0.44.0: ask for <see cref="McpToken"/> before the control tools act (turned on with them; the user may turn it
    /// off). The reading tools never need it.
    /// </summary>
    public bool McpTokenRequired { get; set; }
    /// <summary>0.45.0: the Gateway, one local address for every Gufo server (off by default; 127.0.0.1 only).</summary>
    public bool GatewayEnabled { get; set; }
    public int GatewayPort { get; set; } = GufoManager.Core.Gateway.GatewayHost.DefaultPort;
    /// <summary>0.46.0: start a stopped server of the group when an app asks the Gateway for it (off by default).</summary>
    public bool GatewayStartOnDemand { get; set; }
    /// <summary>0.62.0: with start on demand, apps may start any of Gufo Manager's servers, not only the group's.</summary>
    public bool GatewayStartAny { get; set; }
    /// <summary>How long a request waits for a start (and for GPU memory), in seconds.</summary>
    public int GatewayWaitSeconds { get; set; } = 120;
    /// <summary>Stop servers the Gateway started after this many minutes unused (0: never).</summary>
    public int GatewayIdleMinutes { get; set; } = 15;
    /// <summary>0.61.0: other devices may use the Gateway too (off by default; servers themselves stay on this PC).</summary>
    public bool GatewayNetwork { get; set; }
    /// <summary>0.61.0: devices on the networks this PC is on may use it.</summary>
    public bool GatewayOwnNetwork { get; set; } = true;
    /// <summary>0.61.0: more ranges allowed, such as a VPN's ("100.64.0.0/10").</summary>
    public List<string> GatewayRanges { get; set; } = new();
    /// <summary>0.65.1: how the Models page sorts Installed and Get models (one of its sort choices).</summary>
    public string ModelsInstalledSort { get; set; } = "Suggested order";
    public string ModelsCatalogSort { get; set; } = "Suggested order";
    /// <summary>0.65.0: other devices' addresses blocked on Connect > Other devices.</summary>
    public List<string> GatewayBlocked { get; set; } = new();
    /// <summary>0.61.0: other devices must send <see cref="GatewayKey"/> as their API key (optional; on by default).</summary>
    public bool GatewayRequireKey { get; set; } = true;
    /// <summary>0.62.0: allowed devices may use Gufo Manager's MCP reading tools through the Gateway (/mcp). Off by default.</summary>
    public bool GatewayMcp { get; set; }
    /// <summary>0.62.0: with <see cref="GatewayMcp"/>, allowed devices may also start, stop and switch through MCP. Off by default;
    /// works only while the Gateway asks for its key.</summary>
    public bool GatewayMcpControl { get; set; }
    /// <summary>Redesign: with <see cref="GatewayMcp"/>, allowed devices may also use the same tools as a REST API at
    /// /gufo/v1 (always with the key; start, stop and switch only with <see cref="GatewayMcpControl"/>). Off by default.</summary>
    public bool GatewayRest { get; set; }
    /// <summary>Redesign: with <see cref="GatewayMcpControl"/>, allowed devices may also create,
    /// edit and delete groups and setups. Off by default; only with the key.</summary>
    public bool GatewayManage { get; set; }
    /// <summary>Redesign: <see cref="Mcp.AgentAccess.Version"/> once programs' and devices' permissions stand on their own
    /// (see <see cref="Mcp.AgentAccess.Migrate"/>).</summary>
    public int AccessVersion { get; set; }
    /// <summary>0.61.0: the Gateway's key for other devices. A secret: left out of saved settings files and Activity.</summary>
    public string? GatewayKey { get; set; }
    /// <summary>0.46.0: the group last switched to; the Gateway's group when what runs matches none.</summary>
    public string? LastGroupId { get; set; }
    /// <summary>Redesign: 2 once settings use setups and the new groups (see <see cref="Servers.Setups.FreshStart"/>).</summary>
    public int Layout { get; set; }
    /// <summary>Redesign: the setup pinned as Main ("Set as default"); null = the active group's chat model.</summary>
    public string? MainSetupId { get; set; }
    /// <summary>Redesign: the group switched to when Gufo Manager starts; null = none.</summary>
    public string? StartupGroupId { get; set; }
    /// <summary>Redesign review: ports of deleted setups, not handed out again soon (an app set up for one would quietly get another model). The last 20.</summary>
    public List<int> RetiredPorts { get; set; } = new();
    /// <summary>Redesign: show what a group switch stops and starts before it runs (a risky switch always asks).</summary>
    public bool AskBeforeSwitch { get; set; } = true;
    /// <summary>0.44.0: the MCP token, made when first needed. Left out of saved settings files and diagnostics.</summary>
    public string? McpToken { get; set; }

    /// <summary>The token to ask for now, or null when none is asked for.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? McpTokenInUse => McpTokenAsked && !string.IsNullOrEmpty(McpToken) ? McpToken : null;

    /// <summary>Whether control requests must bring the token (control on and the token required).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool McpTokenAsked => McpControl && McpTokenRequired;

    /// <summary>
    /// What the MCP endpoint checks: null when no token is asked for; "" when one is asked for but there is none,
    /// which refuses every control request (fails closed); else the token.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? McpTokenToCheck => McpTokenAsked ? McpToken ?? "" : null;

    /// <summary>Makes the token when it's required and missing (a loaded file or a hand-edited settings.json). True when it made one.</summary>
    public bool EnsureMcpToken()
    {
        if (!McpTokenRequired || !string.IsNullOrEmpty(McpToken)) return false;
        McpToken = NewMcpToken();
        return true;
    }

    /// <summary>A new random token (32 bytes, URL-safe base64).</summary>
    public static string NewMcpToken() =>
        Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// 0.42.0: only in a saved settings file: the PC it came from and its Gufo models, for setting up another PC.
    /// Never kept in settings.json.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MoveInfo? Move { get; set; }

    public string GufoExe => Path.Combine(GufoDir, "gufo.exe");

    /// <summary>Previous versions are kept next to the Gufo folder, e.g. C:\Gufo.backups.</summary>
    /// <summary>Beside Gufo's folder ("C:\\Gufo.backups"); for a drive's root, which has nothing beside it, inside it.</summary>
    public string BackupRoot => GufoDir.TrimEnd('\\', '/') is { } d && (d.Length == 0 || d.EndsWith(':'))
        ? Path.Combine(GufoDir.Length == 0 ? "" : d + "\\", "Gufo.backups")
        : GufoDir.TrimEnd('\\', '/') + ".backups";

    public string LogFileFor(ServerProfile p) => Path.Combine(LogDir, p.Id + ".log");

    public ServerProfile? FindServer(string id) => Servers.FirstOrDefault(s => s.Id == id);
}
