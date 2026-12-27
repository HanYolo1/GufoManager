using System.Globalization;
using System.Text.Json;
using GufoManager.Core.Servers;

namespace GufoManager.Core.Settings;

/// <summary>
/// 0.35.0: what changed between two saved versions of the settings, in words, for the Activity list
/// ("Text model: context 64k → 128k") and for the known-good comparison. Things the app records for itself
/// (the window's place, what was announced, GPU measurements...) aren't settings and are left out.
/// </summary>
public static class SettingsHistory
{
    /// <summary>Saved fields that aren't the user's settings.</summary>
    private static readonly HashSet<string> NotSettings = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(AppSettings.LastVersion), nameof(AppSettings.OpenSections), nameof(AppSettings.Window),
        nameof(AppSettings.ModelsInstalledSort), nameof(AppSettings.ModelsCatalogSort),   // 0.65.1: how a list is sorted, not a setting
        nameof(AppSettings.AppUpdateCheckedAt), nameof(AppSettings.AppUpdateAnnounced), nameof(AppSettings.AnnouncedModelNotes),
        nameof(AppSettings.NewKindsSeen), nameof(AppSettings.DismissedGufoChanges), nameof(AppSettings.HardwareProblem),
        nameof(AppSettings.HardwareCheckedFor), nameof(AppSettings.GpuTotalBytes), nameof(AppSettings.MeasuredGpuBytes), nameof(AppSettings.MeasuredGpuShapes), nameof(AppSettings.WeeklySummaryShown), nameof(AppSettings.OnlyThisDeviceChecked),
        nameof(AppSettings.ScheduledUpdate), nameof(AppSettings.LastGpuDriver),
        nameof(AppSettings.McpToken), // a secret: never written to Activity
        nameof(AppSettings.GatewayKey), // 0.61.0: likewise
        nameof(AppSettings.LastGroupId), nameof(AppSettings.RetiredPorts), nameof(AppSettings.AccessVersion),
    };

    /// <summary>A setup's fields Gufo Manager keeps by itself, or that have their own Activity entry (name, default).</summary>
    private static readonly HashSet<string> NotSetupSettings = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(ServerProfile.Id), nameof(ServerProfile.LastUsed), nameof(ServerProfile.LoadSeconds), nameof(ServerProfile.LastServedModel),
        nameof(ServerProfile.LastServedFor), nameof(ServerProfile.IsDefaultSetup), nameof(ServerProfile.Nickname), nameof(ServerProfile.NicknameChosen),
        nameof(ServerProfile.AutoPort),
    };

    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(AppSettings.GufoDir)] = "Gufo folder",
        [nameof(AppSettings.ModelsDir)] = "models folder",
        [nameof(AppSettings.GgufDir)] = "GGUF folder",
        [nameof(AppSettings.HfHome)] = "Hugging Face cache",
        [nameof(AppSettings.LogDir)] = "log folder",
        [nameof(AppSettings.CacheDir)] = "prompt cache folder",
        [nameof(AppSettings.StartWithWindows)] = "start with Windows",
        [nameof(AppSettings.LoginStartDelaySeconds)] = "wait after sign-in (s)",
        [nameof(AppSettings.LoginStartOnlyOnPower)] = "auto-start only when plugged in",
        [nameof(AppSettings.CloseToTray)] = "close to the notification area",
        [nameof(AppSettings.StopServersOnExit)] = "stop servers on quit",
        [nameof(AppSettings.CheckForUpdatesOnStart)] = "check for Gufo updates on start",
        [nameof(AppSettings.IncludePrereleases)] = "include pre-releases",
        [nameof(AppSettings.CheckForAppUpdates)] = "check for Gufo Manager updates",
        [nameof(AppSettings.CheckSpeedAfterGufoUpdate)] = "measure speed after a Gufo update",
        [nameof(AppSettings.KeepBackups)] = "previous Gufo versions kept",
        [nameof(AppSettings.GpuWarnPercent)] = "GPU memory warning (%)",
        [nameof(AppSettings.KeepAwake)] = "keep the PC awake",
        [nameof(AppSettings.ShowNotifications)] = "notifications",
        [nameof(AppSettings.HideProblemNotices)] = "hide problem notifications",
        [nameof(AppSettings.ExtensionKinds)] = "server types for new model types",
        [nameof(AppSettings.ReleaseRepo)] = "release repository",
        [nameof(AppSettings.PinnedGufoVersion)] = "stay on Gufo version",
        [nameof(AppSettings.McpEnabled)] = "agent tools (MCP)",
        [nameof(AppSettings.McpPort)] = "agent tools port",
        [nameof(AppSettings.McpControl)] = "programs without a connection can start and stop servers",
        [nameof(AppSettings.McpManage)] = "programs without a connection can create, edit and delete groups and model settings",
        [nameof(AppSettings.AdvancedView)] = "Advanced view",
        [nameof(AppSettings.AskBeforeReversible)] = "ask before changes that can be undone",
        [nameof(AppSettings.McpTokenRequired)] = "programs without a connection start and stop only with the token",
        [nameof(AppSettings.GatewayEnabled)] = "Gateway",
        [nameof(AppSettings.GatewayPort)] = "Gateway port",
        [nameof(AppSettings.GatewayStartOnDemand)] = "Gateway starts servers apps ask for",
        [nameof(AppSettings.GatewayStartAny)] = "Gateway may start any server, not only the group's",
        [nameof(AppSettings.NewGroupRules)] = "rules of new groups",
        [nameof(AppSettings.StartAnswerSeconds)] = "wait for an answer about a start (s)",
        [nameof(AppSettings.MayStopHandStarted)] = "starts for apps may stop models started by hand",
        [nameof(AppSettings.GatewayWaitSeconds)] = "Gateway wait (s)",
        [nameof(AppSettings.GatewayIdleMinutes)] = "Gateway stops its servers after (min)",
        [nameof(AppSettings.GatewayNetwork)] = "Gateway: other devices allowed",
        [nameof(AppSettings.GatewayOwnNetwork)] = "Gateway: devices on this PC's networks",
        [nameof(AppSettings.GatewayRanges)] = "Gateway: more networks allowed",
        [nameof(AppSettings.GatewayBlocked)] = "Gateway: blocked devices",
        [nameof(AppSettings.GatewayRequireKey)] = "Gateway: other devices need the key",
        [nameof(AppSettings.GatewayMcp)] = "Gateway: other devices can read the MCP tools",
        [nameof(AppSettings.GatewayMcpControl)] = "Gateway: other devices can start, stop and switch through MCP",
        [nameof(AppSettings.GatewayRest)] = "Gateway: other devices can use the REST API",
        [nameof(AppSettings.GatewayManage)] = "Gateway: other devices can create, edit and delete groups and model settings",
        [nameof(ServerProfile.Name)] = "name",
        [nameof(ServerProfile.Kind)] = "type",
        [nameof(ServerProfile.Model)] = "model",
        [nameof(ServerProfile.Host)] = "address",
        [nameof(ServerProfile.Port)] = "port",
        [nameof(ServerProfile.Context)] = "context",
        [nameof(ServerProfile.Sessions)] = "sessions",
        [nameof(ServerProfile.Mtp)] = "MTP",
        [nameof(ServerProfile.UseSeparateMtpFile)] = "separate MTP file",
        [nameof(ServerProfile.StallTimeout)] = "hang timeout",
        [nameof(ServerProfile.StallTimeoutSeconds)] = "hang timeout (s)",
        [nameof(ServerProfile.DiskCache)] = "prompt cache on disk",
        [nameof(ServerProfile.DiskCacheDir)] = "prompt cache folder",
        [nameof(ServerProfile.DiskCacheGb)] = "prompt cache size (GB)",
        [nameof(ServerProfile.ExtraArgs)] = "extra options",
        [nameof(ServerProfile.StartAutomatically)] = "start automatically",
        [nameof(ServerProfile.RestartOnCrash)] = "restart if it stops",
        [nameof(ServerProfile.StopWhenIdleMinutes)] = "stop when idle (min)",
    };

    /// <summary>Reads a saved settings.json; null when it can't be read.</summary>
    public static AppSettings? Read(string json)
    {
        try { return JsonSerializer.Deserialize<AppSettings>(json, SettingsStore.Json); }
        catch (JsonException) { return null; }
    }

    /// <summary>The changes from <paramref name="before"/> to <paramref name="after"/>, one short phrase each.</summary>
    public static List<string> Changes(AppSettings before, AppSettings after)
    {
        var list = new List<string>();
        var a = Element(before); var b = Element(after);
        foreach (var p in b.EnumerateObject())
        {
            if (NotSettings.Contains(p.Name) || p.NameEquals(nameof(AppSettings.Servers)) || p.NameEquals(nameof(AppSettings.Groups))) continue;
            var old = a.TryGetProperty(p.Name, out var o) ? o : default;
            if (Same(old, p.Value)) continue;
            list.Add(Change(p.Name, old, p.Value));
        }

        foreach (var s in after.Servers)
        {
            var was = before.FindServer(s.Id);
            if (was is null) { list.Add($"added model settings {s.DisplayName}"); continue; }
            var x = Element(was); var y = Element(s);
            var parts = new List<string>();
            foreach (var p in y.EnumerateObject())
            {
                if (NotSetupSettings.Contains(p.Name)) continue;
                var old = x.TryGetProperty(p.Name, out var o) ? o : default;
                if (!Same(old, p.Value)) parts.Add(Change(p.Name, old, p.Value));
            }
            if (parts.Count > 0) list.Add($"{was.DisplayName}: {string.Join(", ", parts)}");
        }
        foreach (var s in before.Servers)
            if (after.FindServer(s.Id) is null) list.Add($"removed model settings {s.DisplayName}");

        var oldGroups = before.Groups.GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        foreach (var p in after.Groups)
        {
            if (!oldGroups.Remove(p.Id, out var was)) { list.Add($"added group {p.Name}"); continue; }
            if (was.Name != p.Name) list.Add($"renamed group {was.Name} to {p.Name}");
            if (!was.Models.SequenceEqual(p.Models)) list.Add($"group {p.Name}: models changed");
            if (!was.Rules.Same(p.Rules)) list.Add($"group {p.Name}: {p.Rules.Describe()}");
        }
        foreach (var p in oldGroups.Values) list.Add($"removed group {p.Name}");
        return list;
    }

    /// <summary>One Activity line for a save: "Settings changed: ...", the first few changes and how many more; null when nothing changed.</summary>
    public static string? Summary(IReadOnlyList<string> changes, int show = 4)
    {
        if (changes.Count == 0) return null;
        var text = string.Join("; ", changes.Take(show));
        if (changes.Count > show) text += $"; and {changes.Count - show} more";
        return "Settings changed: " + text;
    }

    private static JsonElement Element<T>(T value) => JsonSerializer.SerializeToElement(value, SettingsStore.Json);

    private static bool Same(JsonElement a, JsonElement b)
    {
        bool emptyA = a.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null, emptyB = b.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null;
        if (emptyA || emptyB) return emptyA && emptyB;
        return a.GetRawText() == b.GetRawText();
    }

    private static string Change(string name, JsonElement old, JsonElement now) =>
        old.ValueKind is JsonValueKind.Object or JsonValueKind.Array || now.ValueKind is JsonValueKind.Object or JsonValueKind.Array
            ? $"{Label(name)} changed"
            : $"{Label(name)} {Value(name, old)} → {Value(name, now)}";

    private static string Label(string name) => Labels.TryGetValue(name, out var l) ? l : Words(name);

    /// <summary>"StopWhenIdleMinutes" → "stop when idle minutes".</summary>
    private static string Words(string name) =>
        string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : i == 0 ? char.ToLowerInvariant(c).ToString() : c.ToString()));

    private static string Value(string name, JsonElement v)
    {
        switch (v.ValueKind)
        {
            case JsonValueKind.Undefined or JsonValueKind.Null:
                return name.Equals(nameof(ServerProfile.Mtp), StringComparison.OrdinalIgnoreCase) ? "Gufo's default" : "not set";
            case JsonValueKind.True: return "on";
            case JsonValueKind.False: return "off";
            case JsonValueKind.String:
                var s = v.GetString() ?? "";
                return s.Length == 0 ? "none" : s.Length > 60 ? s[..57] + "..." : s;
            case JsonValueKind.Number when v.TryGetInt64(out var n):
                if (n == 0 && (name.Equals(nameof(ServerProfile.Context), StringComparison.OrdinalIgnoreCase) || name.Equals(nameof(ServerProfile.Sessions), StringComparison.OrdinalIgnoreCase)))
                    return "Gufo's default";
                if (name.Equals(nameof(ServerProfile.Context), StringComparison.OrdinalIgnoreCase)) return Util.Display.ContextShort((int)n);
                if (name.Equals(nameof(ServerProfile.Port), StringComparison.OrdinalIgnoreCase) || name.EndsWith("Port", StringComparison.OrdinalIgnoreCase)) return n.ToString(CultureInfo.InvariantCulture);
                return n.ToString("N0", CultureInfo.InvariantCulture);
            default:
                return "changed";
        }
    }
}
