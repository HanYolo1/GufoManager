using System.Text.Json;
using System.Text.Json.Nodes;
using GufoManager.Core.Settings;

namespace GufoManager.Core.Servers;

/// <summary>What an import did: the profile, the setups it made, and the models it skipped (not installed here).</summary>
public sealed record ProfileImport(TaskProfile Profile, IReadOnlyList<ServerProfile> Added, IReadOnlyList<string> Skipped);

/// <summary>
/// Redesign: a profile as a file, to keep or move to another PC. It carries the profile's name, context per setup and
/// each setup's model and run settings; never keys, tokens, addresses, ports, engines, folders or extra arguments
/// (these can hold secrets or only make sense on this PC). Importing makes setups only for models installed here.
/// </summary>
public static class ProfileFiles
{
    public const string Kind = "gufo-manager-profile";
    public const int Format = 1;
    public const string Extension = ".gufoprofile";
    private const int MaxBytes = 256 * 1024;

    public static string Export(TaskProfile profile, AppSettings s)
    {
        var setups = new JsonArray();
        foreach (var p in profile.Servers.Select(s.FindServer).OfType<ServerProfile>())
        {
            if (p.OwnModel is not null || p.IsOtherEngine) continue;   // a path on this PC, or another engine: not portable
            setups.Add(new JsonObject
            {
                ["model"] = p.Model,
                ["kind"] = p.Kind.ToString(),
                ["nickname"] = p.Nickname,
                ["label"] = p.IsDefaultSetup ? "" : Label(p),
                ["context"] = profile.Context.GetValueOrDefault(p.Id) is > 0 and var c ? c : p.Context,
                ["sessions"] = p.Sessions,
                ["mtp"] = p.Mtp,
                ["useSeparateMtpFile"] = p.UseSeparateMtpFile,
                ["npu"] = p.Npu,
                ["restartOnCrash"] = p.RestartOnCrash,
                ["stopWhenIdleMinutes"] = p.StopWhenIdleMinutes,
            });
        }
        var doc = new JsonObject { ["kind"] = Kind, ["format"] = Format, ["name"] = profile.Name, ["setups"] = setups };
        return doc.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>"long" from "Qwen4 35B · long": the label a second setup was made with.</summary>
    private static string Label(ServerProfile p) => p.Name.LastIndexOf(" · ", StringComparison.Ordinal) is var i and >= 0 ? p.Name[(i + 3)..] : p.Nickname;

    /// <summary>Reads a profile file and adds it (setups for installed models only); throws <see cref="FormatException"/> with a plain reason.</summary>
    public static ProfileImport Import(string json, AppSettings s, IReadOnlyList<RunnableModel> installed, IEnumerable<int>? alsoTaken = null, Func<int, bool>? inUse = null)
    {
        if (json.Length > MaxBytes) throw new FormatException("That file is too large to be a profile.");
        JsonObject doc;
        try { doc = JsonNode.Parse(json) as JsonObject ?? throw new FormatException("That file isn't a Gufo Manager profile."); }
        catch (JsonException) { throw new FormatException("That file isn't a Gufo Manager profile."); }
        if ((string?)doc["kind"] != Kind) throw new FormatException("That file isn't a Gufo Manager profile.");
        if (doc["format"]?.GetValue<int>() is not { } f || f > Format) throw new FormatException("That profile was made by a newer Gufo Manager.");
        var name = ((string?)doc["name"])?.Trim() is { Length: > 0 and <= 60 } n ? n : "Imported profile";
        var profile = new TaskProfile { Name = ProfileSwitch.UniqueName(name, s.Profiles), Uses = { "import" } };
        profile.Id = ProfileSwitch.NewId(profile.Name, s.Profiles);
        var added = new List<ServerProfile>();
        var skipped = new List<string>();
        foreach (var node in (doc["setups"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Take(32))
        {
            var model = (string?)node["model"] ?? "";
            var m = installed.FirstOrDefault(x => x.OwnModelId is null && string.Equals(x.Model, model, StringComparison.OrdinalIgnoreCase));
            if (m is null) { if (model.Length > 0) skipped.Add(model.Length > 80 ? model[..80] : model); continue; }
            var main = Setups.For(s, m).FirstOrDefault() ?? Setups.Create(s, m, null, alsoTaken, inUse).Also(s.Servers.Add);
            var wanted = Settings(node, main);
            // The same settings as a setup it already has: use that one; otherwise a new setup with these settings.
            var same = Setups.For(s, m).FirstOrDefault(p => SameRun(p, wanted));
            if (same is null)
            {
                var label = ((string?)node["label"])?.Trim() is { Length: > 0 and <= 30 } l ? l : "imported";
                same = Setups.AddCopy(s, main, m, label, alsoTaken, inUse);
                Apply(wanted, same);
                added.Add(same);
            }
            if (!profile.Servers.Contains(same.Id)) profile.Servers.Add(same.Id);
        }
        s.Profiles.Add(profile);
        return new ProfileImport(profile, added, skipped);
    }

    private static ServerProfile Settings(JsonObject n, ServerProfile basis)
    {
        var p = basis.Clone();
        p.Context = Int(n["context"], 0, 4 * 1024 * 1024) ?? basis.Context;
        p.Sessions = Int(n["sessions"], 0, 64) ?? basis.Sessions;
        p.Mtp = n["mtp"] is JsonValue v && v.TryGetValue<bool>(out var mtp) ? mtp : null;
        p.UseSeparateMtpFile = Bool(n["useSeparateMtpFile"]) ?? basis.UseSeparateMtpFile;
        p.Npu = Bool(n["npu"]) ?? basis.Npu;
        p.RestartOnCrash = Bool(n["restartOnCrash"]) ?? basis.RestartOnCrash;
        p.StopWhenIdleMinutes = Int(n["stopWhenIdleMinutes"], 0, 24 * 60) ?? basis.StopWhenIdleMinutes;
        return p;
    }

    private static void Apply(ServerProfile from, ServerProfile to)
    {
        to.Context = from.Context; to.Sessions = from.Sessions; to.Mtp = from.Mtp; to.UseSeparateMtpFile = from.UseSeparateMtpFile;
        to.Npu = from.Npu; to.RestartOnCrash = from.RestartOnCrash; to.StopWhenIdleMinutes = from.StopWhenIdleMinutes;
    }

    private static bool SameRun(ServerProfile a, ServerProfile b) =>
        a.Context == b.Context && a.Sessions == b.Sessions && a.Mtp == b.Mtp && a.UseSeparateMtpFile == b.UseSeparateMtpFile && a.Npu == b.Npu;

    private static int? Int(JsonNode? n, int min, int max) => n is JsonValue v && v.TryGetValue<int>(out var i) ? Math.Clamp(i, min, max) : null;
    private static bool? Bool(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    private static T Also<T>(this T value, Action<T> act) { act(value); return value; }
}
