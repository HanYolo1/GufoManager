using System.Text.Json;
using System.Text.Json.Serialization;

namespace GufoManager.Core.Servers;

/// <summary>One server in servers.json.</summary>
/// <param name="Id">Gufo Manager's id for it; null for a server started elsewhere.</param>
/// <param name="Kind">Gufo's subcommand: llm, asr, tts, embedding, rerank, image, video or decision.</param>
/// <param name="Model">The model name to send in requests (what the server reports, else what it was started with).</param>
/// <param name="Outside">Started outside Gufo Manager: it can't stop, start or change it.</param>
/// <param name="Nickname">Redesign: the setup's name for apps ("" for a server started elsewhere).</param>
/// <param name="IsDefault">Redesign: the model's default setup (what the plain model name means).</param>
public sealed record DirectoryServer(
    string? Id, string Name, string Kind, string KindName, int Port, string BaseUrl, string Model, bool Running, bool Outside,
    string Nickname = "", bool IsDefault = false);

/// <summary>A task profile in servers.json.</summary>
public sealed record DirectoryProfile(string Id, string Name, IReadOnlyList<string> Servers);

/// <summary>
/// servers.json: a read-only list of the Gufo servers Gufo Manager knows about, for agent harnesses
/// (Hermes, VS Code tools, Continue) to see what's available and choose the model themselves. Gufo
/// Manager never routes requests or picks a model for them. Written beside settings.json whenever
/// something in it changes, and on exit. It never holds tokens or keys.
/// </summary>
public static class ServerDirectory
{
    /// <summary>Raised when a field changes meaning or is removed; new fields keep the number.</summary>
    public const int FormatVersion = 1;
    public const string FileName = "servers.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string BaseUrl(int port) => $"http://127.0.0.1:{port}/v1";

    /// <summary>The file's contents. <paramref name="updated"/> is left out of <see cref="SameExceptTime"/>.</summary>
    public static string Build(IEnumerable<DirectoryServer> servers, IEnumerable<DirectoryProfile> profiles,
        string? activeProfileId, bool managerRunning, string writtenBy, DateTimeOffset updated)
    {
        var list = profiles.ToList();
        var active = list.FirstOrDefault(p => p.Id == activeProfileId);
        var doc = new
        {
            format = FormatVersion,
            about = "Gufo servers known to Gufo Manager. Read-only: Gufo Manager never routes requests or picks a model; " +
                    "choose the server and model yourself. 'running' is as of 'updated' and while 'managerRunning' is true.",
            writtenBy,
            updated = updated.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
            managerRunning,
            activeProfile = active is null ? null : new { id = active.Id, name = active.Name },
            servers = servers.OrderBy(s => s.Port).ToList(),
            profiles = list,
        };
        return JsonSerializer.Serialize(doc, Json);
    }

    /// <summary>Whether two versions of the file differ only in their "updated" time.</summary>
    public static bool SameExceptTime(string? a, string? b) => a is not null && b is not null && WithoutTime(a) == WithoutTime(b);

    private static string WithoutTime(string json) =>
        System.Text.RegularExpressions.Regex.Replace(json, "\"updated\": \"[^\"]*\"", "");

    /// <summary>Writes the file through a temporary one, so a harness never reads half of it.</summary>
    public static void Write(string path, string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }
}
