using System.Reflection;
using System.Text.Json;
using GufoManager.Core.Servers;

namespace GufoManager.Core.Settings;

/// <summary>Export and import of Gufo Manager's settings (the same JSON as settings.json).</summary>
public static class SettingsTransfer
{
    /// <summary>
    /// The settings as a file to keep or move to another PC; the window's place is left out. 0.42.0: with
    /// <paramref name="move"/>, the file also says which PC it came from and which Gufo models that PC had.
    /// </summary>
    public static string Export(AppSettings s, MoveInfo? move = null)
    {
        var copy = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s, SettingsStore.Json), SettingsStore.Json)!;
        copy.Window = null;
        copy.Move = move;
        copy.McpToken = null; // 0.44.0: a secret; the PC that loads the file makes its own
        copy.GatewayKey = null; // 0.61.0: likewise
        copy.GatewayBlocked = new(); // 0.65.0: other devices' addresses on this PC's network stay here
        copy.GatewayKnownDevices = null; // ideas: likewise
        copy.HardwareProblem = null; copy.HardwareCheckedFor = null; copy.GpuTotalBytes = 0; copy.MeasuredGpuBytes = new(); copy.MeasuredGpuShapes = new(); copy.WeeklySummaryShown = null; copy.ActivitySeenAt = null; copy.ScheduledUpdate = null; copy.LastGpuDriver = null; // about this PC, not settings
        return JsonSerializer.Serialize(copy, SettingsStore.Json);
    }

    /// <summary>
    /// 0.36.0: the export for a report about Gufo (Copy diagnostics): servers run by other engines and the engines
    /// themselves are left out, so their problems never read as Gufo's. 0.41.0: so are the user's own models and their servers.
    /// </summary>
    public static string ExportGufoOnly(AppSettings s)
    {
        var copy = JsonSerializer.Deserialize<AppSettings>(Export(s), SettingsStore.Json)!;
        copy.Servers.RemoveAll(p => p.IsOtherEngine || !string.IsNullOrEmpty(p.OwnModel));
        copy.Engines.Clear();
        copy.OwnModels.Clear();
        copy.ModelFolders.Clear();
        return JsonSerializer.Serialize(copy, SettingsStore.Json);
    }

    /// <summary>Reads an exported file. Throws <see cref="InvalidDataException"/> with a plain message if it isn't one.</summary>
    public static AppSettings Read(string json)
    {
        AppSettings? s;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.EnumerateObject().Any(p => p.NameEquals("GufoDir") || p.NameEquals("gufoDir") || p.NameEquals("Servers") || p.NameEquals("servers")))
                throw new InvalidDataException("This file isn't a Gufo Manager settings file.");
            s = JsonSerializer.Deserialize<AppSettings>(json, SettingsStore.Json);
        }
        catch (JsonException e) { throw new InvalidDataException("This file isn't valid settings JSON: " + e.Message); }
        if (s is null) throw new InvalidDataException("This file is empty.");
        if (string.IsNullOrWhiteSpace(s.GufoDir) || string.IsNullOrWhiteSpace(s.ModelsDir))
            throw new InvalidDataException("This file has no Gufo or models folder.");
        return s;
    }

    /// <summary>
    /// Switches a loaded file doesn't change here (see <see cref="ApplyInto"/>), when the file has them another way:
    /// lines for the Load window's to-do list.
    /// </summary>
    public static IReadOnlyList<string> KeptHere(AppSettings current, AppSettings imported)
    {
        var lines = new List<string>();
        if (imported.McpEnabled && !current.McpEnabled)
            lines.Add("On the other PC, agent tools (MCP) were on. They stay off here: turn them on in Settings if you want them.");
        if (imported.McpControl && !current.McpControl)
            lines.Add("On the other PC, agent control (start, stop, switch) was on. It stays off here: turning it on asks first, in Settings.");
        if (imported.GatewayEnabled && !current.GatewayEnabled)
            lines.Add("On the other PC, the Gateway was on. It stays off here: turn it on from Connect > Other devices if you want it.");
        if (imported.ProfileRules.Any(r => r.SwitchOnItsOwn))
            lines.Add("Some profile rules switched on their own on the other PC. Here they only suggest: allow switching per rule in Profiles > Rules.");
        if (imported.Layout < Setups.Layout && (imported.Servers.Count > 0 || imported.Profiles.Count > 0))
            lines.Add("This file is from before the new Server and Profiles layout, so its servers, profiles and rules aren't loaded. The setups and profiles here stay.");
        else if (imported.StartupProfileId is { Length: > 0 })
            lines.Add("On the other PC, a profile started with Gufo Manager. Here none does until you pick one on the Profiles page.");
        // 0.65.3: what Gufo Manager downloads and runs is this PC's to choose.
        if (!string.Equals(imported.ReleaseRepo, current.ReleaseRepo, StringComparison.OrdinalIgnoreCase))
            lines.Add($"The file gets Gufo updates from {imported.ReleaseRepo}. Kept here: {current.ReleaseRepo}. To change it, use Settings, Updates.");
        foreach (var e in imported.Engines)
        {
            if (SameEngine(current, e) is not { } mine)
                lines.Add($"Engine {e.Name} is added without its program" + (string.IsNullOrWhiteSpace(e.Exe) ? "" : $" (on the other PC: {e.Exe})") + ". Pick it on Settings, Other engines.");
            else if (mine.Exe != e.Exe || mine.Args != e.Args || mine.ApiPath != e.ApiPath)
                lines.Add($"Engine {mine.Name} is set up differently in the file. Kept here: {(string.IsNullOrWhiteSpace(mine.Exe) ? "no program picked" : mine.Exe)}, with its command line.");
        }
        return lines;
    }

    /// <summary>This PC's engine with the same id as one in a loaded file, or null.</summary>
    private static EngineDef? SameEngine(AppSettings current, EngineDef e) =>
        e.Id.Length == 0 ? null : current.Engines.FirstOrDefault(x => x.Id == e.Id);

    /// <summary>
    /// Copies imported settings into the ones in use, in place (pages keep their references).
    /// Servers are matched by id: a matching one takes the imported options, a new one is added,
    /// and one not in the file is kept. The window's place stays as it is, and so does what lets others in, where
    /// updates come from and which programs run (see <see cref="KeptHere"/>).
    /// </summary>
    public static void ApplyInto(AppSettings target, AppSettings imported)
    {
        CopyProperties(imported, target, nameof(AppSettings.Servers), nameof(AppSettings.Window),
            nameof(AppSettings.HardwareProblem), nameof(AppSettings.HardwareCheckedFor),
            nameof(AppSettings.GpuTotalBytes), nameof(AppSettings.MeasuredGpuBytes), nameof(AppSettings.MeasuredGpuShapes), nameof(AppSettings.WeeklySummaryShown), nameof(AppSettings.ScheduledUpdate),
            nameof(AppSettings.Move), nameof(AppSettings.McpToken),
            // Agent tools stay as this PC has them: turning them on (control above all) asks first, in Settings.
            nameof(AppSettings.McpEnabled), nameof(AppSettings.McpPort), nameof(AppSettings.McpControl), nameof(AppSettings.McpManage), nameof(AppSettings.McpTokenRequired),
            nameof(AppSettings.GatewayEnabled), nameof(AppSettings.GatewayPort),
            // 0.61.0: letting other devices in stays as this PC has it (turning it on asks first).
            nameof(AppSettings.GatewayNetwork), nameof(AppSettings.GatewayKey),
            // Security review (0.61.0): who may come in stays as this PC has it too, so a file can't widen it or drop the key.
            nameof(AppSettings.GatewayRequireKey), nameof(AppSettings.GatewayOwnNetwork), nameof(AppSettings.GatewayRanges), nameof(AppSettings.GatewayBlocked), nameof(AppSettings.GatewayKnownDevices),
            nameof(AppSettings.GatewayMcp), nameof(AppSettings.GatewayMcpControl), nameof(AppSettings.GatewayRest), nameof(AppSettings.GatewayManage),
            nameof(AppSettings.GatewayStartOnDemand), nameof(AppSettings.GatewayStartAny),
            // Redesign review: the layout, the startup profile and the Main pin are this PC's (a file can't start
            // models at every launch, or bring back the old layout and with it a fresh start that drops the import).
            nameof(AppSettings.Layout), nameof(AppSettings.StartupProfileId), nameof(AppSettings.MainSetupId),
            nameof(AppSettings.Profiles), nameof(AppSettings.ProfileRules),
            // 0.65.3: where Gufo updates come from (their checksums come from the same place) and which programs run.
            nameof(AppSettings.ReleaseRepo), nameof(AppSettings.Engines));
        target.EnsureMcpToken();
        // An engine this PC doesn't have comes over without its program: it can't run until the user picks one here.
        foreach (var e in imported.Engines.Where(e => SameEngine(target, e) is null).ToList())
            target.Engines.Add(new EngineDef { Id = e.Id, Name = e.Name, Exe = "", Args = e.Args, ApiPath = e.ApiPath, Preset = e.Preset });
        // An old-layout file: only its general settings (its servers and profiles were made the old way).
        if (imported.Layout < Setups.Layout) return;
        target.Profiles = imported.Profiles;
        foreach (var t in target.Profiles) t.OldAliases = null;   // Gateway aliases are gone
        // 0.53.0: rules come over, but only suggest here until allowed again on this PC.
        target.ProfileRules = imported.ProfileRules.Select(r => { r.SwitchOnItsOwn = false; return r; }).ToList();
        foreach (var p in imported.Servers)
        {
            if (target.FindServer(p.Id) is { } existing) CopyProperties(p, existing);
            else target.Servers.Add(p);
        }
        Setups.Tidy(target);
    }

    private static void CopyProperties<T>(T from, T to, params string[] skip)
    {
        foreach (var prop in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || !prop.CanWrite || prop.GetIndexParameters().Length > 0 || skip.Contains(prop.Name)) continue;
            prop.SetValue(to, prop.GetValue(from));
        }
    }

    /// <summary>A short list of what differs, for the confirmation before an import.</summary>
    public static List<string> Differences(AppSettings current, AppSettings imported)
    {
        var d = new List<string>();
        void Cmp(string name, object? a, object? b) { if (!Equals(a, b)) d.Add($"{name}: {a} → {b}"); }
        Cmp("Gufo folder", current.GufoDir, imported.GufoDir);
        Cmp("Models folder", current.ModelsDir, imported.ModelsDir);
        Cmp("GGUF folder", current.GgufDir, imported.GgufDir);
        Cmp("Hugging Face cache", current.HfHome, imported.HfHome);
        Cmp("Log folder", current.LogDir, imported.LogDir);
        Cmp("Prompt cache folder", current.CacheDir ?? "(beside the models folder)", imported.CacheDir ?? "(beside the models folder)");
        Cmp("Start with Windows", current.StartWithWindows, imported.StartWithWindows);
        Cmp("Close to the notification area", current.CloseToTray, imported.CloseToTray);
        Cmp("Stop servers on quit", current.StopServersOnExit, imported.StopServersOnExit);
        Cmp("Check for updates on start", current.CheckForUpdatesOnStart, imported.CheckForUpdatesOnStart);
        Cmp("Include pre-releases", current.IncludePrereleases, imported.IncludePrereleases);
        Cmp("Previous versions to keep", current.KeepBackups, imported.KeepBackups);
        Cmp("GPU memory warning (%)", current.GpuWarnPercent, imported.GpuWarnPercent);
        Cmp("Keep the PC awake", current.KeepAwake, imported.KeepAwake);
        Cmp("Notifications", NotifyPolicy.Describe(current), NotifyPolicy.Describe(imported));
        Cmp("Stay on Gufo version", current.PinnedGufoVersion ?? "(not pinned)", imported.PinnedGufoVersion ?? "(not pinned)");
        static string Names(AppSettings s) => s.Profiles.Count == 0 ? "(none)" : string.Join(", ", s.Profiles.Select(p => $"{p.Name} [{string.Join(" ", p.Servers)}]"));
        Cmp("Task profiles", Names(current), Names(imported));
        // 0.42.0: the user's own models and other engines, by name, and where their files are.
        static string Own(AppSettings s) => s.OwnModels.Count == 0 ? "(none)" : string.Join(", ", s.OwnModels.Select(m => $"{m.Name} ({m.Path})"));
        Cmp("Your own models", Own(current), Own(imported));
        foreach (var e in imported.Engines.Where(e => SameEngine(current, e) is null))
            d.Add($"New engine: {e.Name} (command line: {e.Args}), without its program");
        foreach (var p in imported.Servers)
        {
            var c = current.FindServer(p.Id);
            if (c is null) { d.Add($"New server: {p.Name} ({p.Model}, port {p.Port})"); continue; }
            var before = Describe(c); var after = Describe(p);
            if (before != after) d.Add($"{p.Name}: {before} → {after}");
        }
        return d;
    }

    private static string Describe(ServerProfile p)
    {
        var changes = p.ChangesFromGufoDefaults();
        return $"{p.Model}, port {p.Port}" + (changes.Count > 0 ? ", " + string.Join(", ", changes) : "");
    }
}
