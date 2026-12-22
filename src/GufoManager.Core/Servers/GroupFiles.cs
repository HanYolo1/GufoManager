using System.Text.Json;
using System.Text.Json.Nodes;
using GufoManager.Core.Settings;

namespace GufoManager.Core.Servers;

/// <summary>What an import did: the group, the setups it made, and the models it skipped (not installed here).</summary>
public sealed record GroupImport(ModelGroup Group, IReadOnlyList<ServerProfile> Added, IReadOnlyList<string> Skipped);

/// <summary>
/// Redesign: a group as a file, to keep or move to another PC. It carries the group's name, context per setup and
/// each setup's model and run settings; never keys, tokens, addresses, ports, engines, folders or extra arguments
/// (these can hold secrets or only make sense on this PC). Importing makes setups only for models installed here.
/// </summary>
public static class GroupFiles
{
    public const string Kind = "gufo-manager-group";
    public const int Format = 1;
    public const string Extension = ".gufogroup";
    private const int MaxBytes = 256 * 1024;

    public static string Export(ModelGroup group, AppSettings s)
    {
        var setups = new JsonArray();
        foreach (var p in group.Models.Select(s.FindServer).OfType<ServerProfile>())
        {
            if (p.OwnModel is not null || p.IsOtherEngine) continue;   // a path on this PC, or another engine: not portable
            setups.Add(new JsonObject
            {
                ["model"] = p.Model,
                ["kind"] = p.Kind.ToString(),
                ["nickname"] = p.Nickname,
                ["label"] = p.IsDefaultSetup ? "" : Label(p),
                ["context"] = p.Context,
                ["sessions"] = p.Sessions,
                ["mtp"] = p.Mtp,
                ["useSeparateMtpFile"] = p.UseSeparateMtpFile,
                ["npu"] = p.Npu,
                ["restartOnCrash"] = p.RestartOnCrash,
                ["stopWhenIdleMinutes"] = p.StopWhenIdleMinutes,
            });
        }
        var doc = new JsonObject { ["kind"] = Kind, ["format"] = Format, ["name"] = group.Name, ["setups"] = setups };
        return doc.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>"long" from "Qwen4 35B · long": the label a second setup was made with.</summary>
    private static string Label(ServerProfile p) => p.Name.LastIndexOf(" · ", StringComparison.Ordinal) is var i and >= 0 ? p.Name[(i + 3)..] : p.Nickname;

    /// <summary>Reads a group file, refusing one larger than a group can be before reading it.</summary>
    public static string ReadFile(string path)
    {
        if (new FileInfo(path).Length > MaxBytes) throw new FormatException("That file is too large to be a group.");
        return File.ReadAllText(path);
    }

    /// <summary>
    /// Reads a group file and adds it (setups for installed models only); throws <see cref="FormatException"/> with a
    /// plain reason. All or nothing: on any problem the settings are as they were.
    /// </summary>
    public static GroupImport Import(string json, AppSettings s, IReadOnlyList<RunnableModel> installed, IEnumerable<int>? alsoTaken = null, Func<int, bool>? inUse = null)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes) throw new FormatException("That file is too large to be a group.");
        var servers = s.Servers.ToList();
        var groups = s.Groups.ToList();
        try { return Read(json, s, installed, alsoTaken, inUse); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            s.Servers.Clear(); s.Servers.AddRange(servers);
            s.Groups.Clear(); s.Groups.AddRange(groups);
            throw e as FormatException ?? new FormatException("That file isn't a Gufo Manager group.");
        }
    }

    private static GroupImport Read(string json, AppSettings s, IReadOnlyList<RunnableModel> installed, IEnumerable<int>? alsoTaken, Func<int, bool>? inUse)
    {
        JsonObject doc;
        try { doc = JsonNode.Parse(json) as JsonObject ?? throw new FormatException("That file isn't a Gufo Manager group."); }
        catch (JsonException) { throw new FormatException("That file isn't a Gufo Manager group."); }
        if (Str(doc["kind"]) != Kind) throw new FormatException("That file isn't a Gufo Manager group.");
        if (Int(doc["format"], 0, int.MaxValue) is not { } f || f > Format) throw new FormatException("That group was made by a newer Gufo Manager.");
        var name = Str(doc["name"])?.Trim() is { Length: > 0 and <= 60 } n ? n : "Imported group";
        var group = new ModelGroup { Name = GroupSwitch.UniqueName(name, s.Groups), Rules = s.NewGroupRules.Copy() };
        group.Id = ModelGroups.NewId(group.Name, s.Groups);
        var added = new List<ServerProfile>();
        var skipped = new List<string>();
        foreach (var node in (doc["setups"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Take(32))
        {
            var model = Str(node["model"]) ?? "";
            var m = installed.FirstOrDefault(x => x.OwnModelId is null && string.Equals(x.Model, model, StringComparison.OrdinalIgnoreCase));
            if (m is null) { if (model.Length > 0) skipped.Add(model.Length > 80 ? model[..80] : model); continue; }
            var main = Setups.For(s, m).FirstOrDefault();
            if (main is null)
            {
                main = Setups.Create(s, m, null, alsoTaken, inUse, installed);
                main.IsDefaultSetup = true;
                s.Servers.Add(main);
                added.Add(main);
            }
            var wanted = Settings(node, main);
            // The same settings as a setup it already has: use that one; otherwise a new setup with these settings.
            var same = Setups.For(s, m).FirstOrDefault(p => SameRun(p, wanted));
            if (same is null)
            {
                var label = Str(node["label"])?.Trim() is { Length: > 0 and <= 30 } l && Setups.ValidNickname(l) ? l : "imported";
                same = Setups.AddCopy(s, main, m, label, alsoTaken, inUse, installed);
                Apply(wanted, same);
                added.Add(same);
            }
            if (!group.Models.Contains(same.Id)) group.Models.Add(same.Id);
        }
        s.Groups.Add(group);
        return new GroupImport(group, added, skipped);
    }

    private static ServerProfile Settings(JsonObject n, ServerProfile basis)
    {
        var p = basis.Clone();
        p.Context = Int(n["context"], 0, 1024 * 1024) ?? basis.Context;
        p.Sessions = Int(n["sessions"], 0, 16) ?? basis.Sessions;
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
    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var t) ? t : null;
}
