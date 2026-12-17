using System.Text.Json;
using System.Text.Json.Nodes;
using GufoManager.Core.Util;

namespace GufoManager.Core.Settings;

/// <summary>
/// One optional part of a saved settings file. Each section saves, reads and previews itself, so a new one is a new
/// class added to <see cref="MoveFile.Sections"/> and nothing else changes.
/// </summary>
public interface IMoveSection
{
    /// <summary>The key in the file ("connectApps").</summary>
    string Key { get; }
    /// <summary>The checkbox text when saving.</summary>
    string Title { get; }
    bool TickedByDefault { get; }
    /// <summary>What this section would hold, for the Save checkbox's hint ("3 apps").</summary>
    string Summary(MoveContext here);
    JsonNode Save(MoveContext here);
    /// <summary>Lines for the Load preview; a section that can't be read says so in a line.</summary>
    IReadOnlyList<string> Preview(JsonNode saved, MoveContext here);
}

/// <summary>What sections read on this PC: its servers, and the apps' settings files that exist.</summary>
/// <param name="AppFiles">App name and the file's text, for the apps set up for Gufo that this PC has.</param>
public sealed record MoveContext(IReadOnlyList<CheckServer> Servers, int McpPort, IReadOnlyList<(string App, string Text)> AppFiles);

/// <summary>0.42.0: which apps on the saving PC use Gufo, and for what. Never paths or file contents; loading changes no app's files.</summary>
public sealed class ConnectAppsSection : IMoveSection
{
    public string Key => "connectApps";
    public string Title => "Which apps are connected";
    public bool TickedByDefault => true;

    private static List<(string App, List<string> Uses)> Find(MoveContext here) =>
        here.AppFiles.Select(f => (f.App, AppSettingsCheck.Uses(f.Text, here.Servers, here.McpPort)))
            .Where(a => a.Item2.Count > 0).ToList();

    public string Summary(MoveContext here) => Find(here) switch
    {
        { Count: 0 } => "none found on this PC",
        var l => string.Join(", ", l.Select(a => a.App)),
    };

    public JsonNode Save(MoveContext here) => new JsonObject
    {
        ["apps"] = new JsonArray(Find(here).Select(a => (JsonNode)new JsonObject
        {
            ["app"] = a.App,
            ["uses"] = new JsonArray(a.Uses.Select(u => (JsonNode)JsonValue.Create(u)!).ToArray()),
        }).ToArray()),
    };

    public IReadOnlyList<string> Preview(JsonNode saved, MoveContext here)
    {
        if (saved["apps"] is not JsonArray apps) return new[] { "The connected apps part couldn't be read; it was skipped." };
        var lines = new List<string>();
        foreach (var a in apps.OfType<JsonObject>())
        {
            var name = (string?)a["app"];
            if (string.IsNullOrWhiteSpace(name)) continue;
            var uses = (a["uses"] as JsonArray)?.Select(u => (string?)u).OfType<string>().ToList() ?? new();
            bool here2 = here.AppFiles.Any(f => f.App == name && AppSettingsCheck.Uses(f.Text, here.Servers, here.McpPort).Count > 0);
            lines.Add($"{name} ({string.Join(", ", uses)}): " + (here2 ? "already set up on this PC." : "set it up on Connect apps."));
        }
        return lines.Count == 0 ? new[] { "No apps were connected on the other PC." } : lines;
    }
}

/// <summary>The file read back: the settings, the other sections it has, and notes about parts this version skips.</summary>
public sealed record MoveFileContents(AppSettings Settings, IReadOnlyDictionary<string, JsonNode> Sections, IReadOnlyList<string> Notes, int Format);

/// <summary>
/// 0.42.0: the saved settings file. Format 2: {"gufoManagerFile":"settings","format":2,"sections":{"settings":{...},
/// "connectApps":{...}}}. "settings" is always there; the others are optional, and a section this version doesn't
/// know is skipped with a note, so older and newer versions read each other's files. Format 1 (a plain settings.json)
/// is still read.
/// </summary>
public static class MoveFile
{
    public const int Format = 2;
    public const string Kind = "settings";
    public const string SettingsKey = "settings";

    /// <summary>The optional sections, in the order they show.</summary>
    public static readonly IReadOnlyList<IMoveSection> Sections = new IMoveSection[] { new ConnectAppsSection() };

    public static string Write(AppSettings s, MoveInfo? move, MoveContext here, IEnumerable<string> keys)
    {
        var sections = new JsonObject { [SettingsKey] = JsonNode.Parse(SettingsTransfer.Export(s, move)) };
        foreach (var section in Sections.Where(x => keys.Contains(x.Key))) sections[section.Key] = section.Save(here);
        return new JsonObject { ["gufoManagerFile"] = Kind, ["format"] = Format, ["sections"] = sections }
            .ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>Reads a file of either format. Throws <see cref="InvalidDataException"/> with a plain message if it isn't one.</summary>
    public static MoveFileContents Read(string json)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(json) as JsonObject; }
        catch (JsonException e) { throw new InvalidDataException("This file isn't valid settings JSON: " + e.Message); }
        if (root is null) throw new InvalidDataException("This file isn't a Gufo Manager settings file.");
        if ((string?)root["gufoManagerFile"] != Kind)
            return new MoveFileContents(SettingsTransfer.Read(json), new Dictionary<string, JsonNode>(), Array.Empty<string>(), 1);

        var format = root["format"] is JsonValue f && f.TryGetValue<int>(out var n) ? n : 0;
        if (root["sections"] is not JsonObject sections || sections[SettingsKey] is not JsonObject settings)
            throw new InvalidDataException("This file has no settings part.");
        var known = new Dictionary<string, JsonNode>();
        var notes = new List<string>();
        foreach (var (key, node) in sections)
        {
            if (key == SettingsKey || node is null) continue;
            if (Sections.Any(x => x.Key == key)) known[key] = node;
            else notes.Add($"This file has a part (\"{key}\") from a newer Gufo Manager; it was skipped.");
        }
        if (format > Format && notes.Count == 0) notes.Add("This file was saved by a newer Gufo Manager; parts this version doesn't know were skipped.");
        return new MoveFileContents(SettingsTransfer.Read(settings.ToJsonString()), known, notes, format);
    }
}
