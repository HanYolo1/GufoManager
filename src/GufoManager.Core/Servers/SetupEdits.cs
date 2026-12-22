using System.Text.Json.Nodes;
using GufoManager.Core.Mcp;
using GufoManager.Core.Settings;

namespace GufoManager.Core.Servers;

/// <summary>
/// Redesign: what agents (MCP) and other devices (the REST API) may change about profiles and setups, checked here so
/// both use the same rules: profile names like setup names, setups by Setups.Pick, and only a setup's safe settings
/// (the ones a .gufoprofile file carries). Never its engine, extra options, paths, folders, port, keys or network.
/// </summary>
public static class SetupEdits
{
    /// <summary>The setup settings that may be changed from outside, besides its name.</summary>
    public static readonly IReadOnlyList<string> SafeKeys = new[] { "context", "sessions", "mtp", "npu", "restartOnCrash", "stopWhenIdleMinutes" };

    public const string NotChangeable = "Only a setup's name, context, sessions, MTP, NPU, restart on crash and idle stop can be changed this way; " +
        "its engine, extra options, paths, folders and port stay as the user set them in Gufo Manager.";

    /// <summary>Why a profile name can't be used, or null: the setup-name characters, unique among profiles.</summary>
    public static string? ProfileNameProblem(AppSettings s, string? name, TaskProfile? except = null)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) return "A profile needs a name.";
        if (!Setups.ValidNickname(n)) return $"Use letters, digits, spaces, dots, dashes and underscores, at most {Setups.MaxNickname} characters.";
        if (s.Profiles.Any(p => p != except && string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase))) return $"There's already a profile called \"{n}\".";
        return null;
    }

    /// <summary>A string argument (trimmed), or null when missing; an error when it's there but not a string.</summary>
    public static string? Text(JsonObject args, string key, out string? error)
    {
        error = null;
        if (args[key] is null) return null;
        if (args[key] is JsonValue v && v.TryGetValue<string>(out var t))
        {
            // Manage review M-L1: hidden characters are refused here, for every tool, so they never reach a name or Activity.
            if (SafeText.HasHidden(t) || t.Length > 200) { error = $"\"{key}\" has hidden characters (control, format or line-break ones) or is too long."; return null; }
            return t.Trim();
        }
        error = $"\"{key}\" must be text.";
        return null;
    }

    /// <summary>A list of names, or null when missing; an error when it isn't a list of text.</summary>
    public static List<string>? Names(JsonObject args, string key, out string? error)
    {
        error = null;
        if (args[key] is null) return null;
        if (args[key] is not JsonArray a || a.Count > 64 || a.Any(x => x is not JsonValue v || !v.TryGetValue<string>(out var t) || SafeText.HasHidden(t) || t.Length > 200))
        {
            error = $"\"{key}\" must be a list of names (at most 64, with no hidden characters).";
            return null;
        }
        return a.Select(x => x!.GetValue<string>().Trim()).ToList();
    }

    /// <summary>Context per name (0 to 1M tokens), or null when missing; an error when it isn't that.</summary>
    public static Dictionary<string, int>? Contexts(JsonObject args, string key, out string? error)
    {
        error = null;
        if (args[key] is null) return null;
        if (args[key] is not JsonObject o || o.Count > 64)
        {
            error = $"\"{key}\" must be an object of setup names and context tokens.";
            return null;
        }
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in o)
        {
            if (SafeText.HasHidden(name) || name.Length > 200) { error = $"\"{key}\" has a name with hidden characters, or too long."; return null; }
            if (value is not JsonValue v || !v.TryGetValue<int>(out var tokens) || tokens < 0 || tokens > 1024 * 1024)
            {
                error = $"The context for \"{name}\" must be a whole number of tokens from 0 to 1048576.";
                return null;
            }
            map[name.Trim()] = tokens;
        }
        return map;
    }

    /// <summary>
    /// Checks the arguments against what may change (all of them first, so nothing half-applies), then applies the safe
    /// settings to the setup. Keys in <paramref name="others"/> (the setup's own name and "name") are left to the caller.
    /// </summary>
    public static string? ApplySafe(ServerProfile p, JsonObject args, IReadOnlyCollection<string> others)
    {
        foreach (var (key, _) in args)
            if (!others.Contains(key) && !SafeKeys.Contains(key)) return $"\"{SafeText.Line(key)}\" can't be changed. " + NotChangeable;
        int? Int(string key, int max, out string? err)
        {
            err = null;
            if (args[key] is null) return null;
            if (args[key] is JsonValue v && v.TryGetValue<int>(out var i) && i >= 0 && i <= max) return i;
            err = $"\"{key}\" must be a whole number from 0 to {max}.";
            return null;
        }
        bool? Bool(string key, out string? err)
        {
            err = null;
            if (args[key] is null) return null;
            if (args[key] is JsonValue v && v.TryGetValue<bool>(out var b)) return b;
            err = $"\"{key}\" must be true or false.";
            return null;
        }
        var context = Int("context", 1024 * 1024, out var e1);
        var sessions = Int("sessions", 16, out var e2);
        var idle = Int("stopWhenIdleMinutes", 24 * 60, out var e3);
        var mtp = Bool("mtp", out var e4);
        var npu = Bool("npu", out var e5);
        var restart = Bool("restartOnCrash", out var e6);
        if (new[] { e1, e2, e3, e4, e5, e6 }.FirstOrDefault(e => e is not null) is { } bad) return bad;
        if (context is { } c) p.Context = c;
        if (sessions is { } se) p.Sessions = se;
        if (idle is { } i) p.StopWhenIdleMinutes = i;
        if (mtp is { } m) p.Mtp = m;
        if (npu is { } n) p.Npu = n;
        if (restart is { } r) p.RestartOnCrash = r;
        return null;
    }

    /// <summary>The safe settings of a setup, to put back on Undo.</summary>
    public static (int Context, int Sessions, int Idle, bool? Mtp, bool Npu, bool Restart, string Nickname, bool Chosen) Snapshot(ServerProfile p) =>
        (p.Context, p.Sessions, p.StopWhenIdleMinutes, p.Mtp, p.Npu, p.RestartOnCrash, p.Nickname, p.NicknameChosen);

    public static void Restore(ServerProfile p, (int Context, int Sessions, int Idle, bool? Mtp, bool Npu, bool Restart, string Nickname, bool Chosen) s)
        => Restore(p, s, [.. SafeKeys, "name"]);

    /// <summary>Manage review L4: puts back only the settings one edit changed (<see cref="SafeKeys"/> and "name"), so
    /// Undo leaves what was changed since, in the app or elsewhere, alone.</summary>
    public static void Restore(ServerProfile p, (int Context, int Sessions, int Idle, bool? Mtp, bool Npu, bool Restart, string Nickname, bool Chosen) s,
        IReadOnlyCollection<string> keys)
    {
        if (keys.Contains("context")) p.Context = s.Context;
        if (keys.Contains("sessions")) p.Sessions = s.Sessions;
        if (keys.Contains("stopWhenIdleMinutes")) p.StopWhenIdleMinutes = s.Idle;
        if (keys.Contains("mtp")) p.Mtp = s.Mtp;
        if (keys.Contains("npu")) p.Npu = s.Npu;
        if (keys.Contains("restartOnCrash")) p.RestartOnCrash = s.Restart;
        if (keys.Contains("name")) { p.Nickname = s.Nickname; p.NicknameChosen = s.Chosen; }
    }

    /// <summary>Manage review L2: at most this many profiles and setups, made from anywhere.</summary>
    public const int MaxProfiles = 100, MaxSetups = 200;
}
