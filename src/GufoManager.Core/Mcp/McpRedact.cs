using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GufoManager.Core.Mcp;

/// <summary>
/// 0.62.0 review: what MCP answers to another device leave out: file paths (drive, UNC and the user's profile) become
/// "<path>" (the file name kept), and a command line becomes "<command line>". Error text otherwise stays.
/// </summary>
public static partial class McpRedact
{
    // 0.65.3: a space goes along when a backslash follows on the same line ("D:\My Models\x.gguf"), so no folder is left behind.
    private const string Rest = @"(?:[^\s""'<>|]|[ ](?=[^""'<>|:\r\n]*\\))*";

    [GeneratedRegex(@"(?:(?<![A-Za-z0-9])[A-Za-z]:|\\\\[^\\/\s]+)[\\/]" + Rest, RegexOptions.CultureInvariant)]
    private static partial Regex WindowsPath();

    [GeneratedRegex(@"(?<![\w.])/(?:home|Users|mnt|opt|usr|var|tmp)/[^\s""'<>|]*", RegexOptions.CultureInvariant)]
    private static partial Regex UnixPath();

    [GeneratedRegex(@"\b\S*(?:gufo|llama-server|python)(?:\.exe)?\s+(?:serve|--)\S*(?:\s+\S+)*", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CommandLine();

    public static string Text(string s) => Text(s, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName);

    /// <summary>The same with a given profile folder and user name (tests).</summary>
    public static string Text(string s, string? profile, string? user)
    {
        if (string.IsNullOrEmpty(s)) return s;
        // 0.62.1 review: the profile folder and the user name first: a path with a space in it ("C:\Users\John Smith\...")
        // ends the path patterns at the space, which would leave the name behind.
        s = Util.Diagnostics.ProfileAndUser(s, profile, user, "<home>");
        s = Regex.Replace(s, @"(?i)(?:(?<![a-z0-9])[a-z]:)?[\\/](?:Users|home)[\\/][^\\/""'<>|]+(?=[\\/])", "<home>");   // someone else's folder
        s = CommandLine().Replace(s, "<command line>");
        s = WindowsPath().Replace(s, m => "<path>" + Tail(m.Value));
        s = UnixPath().Replace(s, m => "<path>" + Tail(m.Value));
        s = Regex.Replace(s, @"<home>[\\/]" + Rest, m => "<path>" + Tail(m.Value));
        return s;
    }

    /// <summary>0.62.1 review: a model as another device sees it: a file's name instead of its path; an id as it is.</summary>
    public static string Model(string model)
    {
        // A path: a drive, a backslash, or a leading slash. "org/model" (a Hugging Face id) stays as it is.
        if (string.IsNullOrEmpty(model) || !(model.Contains('\\') || model.Contains(':') || model.StartsWith('/') || model.StartsWith('~'))) return model;
        var name = model.TrimEnd('\\', '/');
        var cut = name.LastIndexOfAny(new[] { '\\', '/' });
        return cut >= 0 ? name[(cut + 1)..] : name;
    }

    /// <summary>Free-text fields of an answer that may hold a path or a name; everything else (ids, kinds, server-id
    /// lists, URLs, times) keeps names as they are, so another device can still use it, but loses file paths too (0.65.3).</summary>
    private static readonly HashSet<string> FreeText = new(StringComparer.OrdinalIgnoreCase) { "name", "kindName", "about", "log", "path", "file", "exe", "folder", "settings", "note" };

    /// <summary>0.62.1 review: an MCP answer for another device: "model" fields become a file name, free-text fields go
    /// through <see cref="Text(string)"/>, and from ids, kinds and other fields only file paths and command lines go.</summary>
    public static JsonNode? Json(JsonNode? node, string? key = null)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (k, v) in o.ToList()) o[k] = Json(v?.DeepClone(), k);
                return o;
            case JsonArray a:
                for (int i = 0; i < a.Count; i++) a[i] = Json(a[i]?.DeepClone(), key);
                return a;
            case JsonValue v when v.GetValueKind() == System.Text.Json.JsonValueKind.String:
                var s = (string)v!;
                return JsonValue.Create(string.Equals(key, "model", StringComparison.OrdinalIgnoreCase) ? Model(s)
                    : key is not null && FreeText.Contains(key) ? Text(s) : PathsOnly(s));
            default:
                return node;
        }
    }

    /// <summary>0.65.3: a whole tool answer (JSON or a sentence) as another device gets it.</summary>
    public static string Answer(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is JsonNode n and (JsonObject or JsonArray)) return Json(n)!.ToJsonString(McpJson.Indented);
        }
        catch (System.Text.Json.JsonException) { }
        return Text(text);
    }

    /// <summary>Paths and command lines out, but not the user's name on its own: it may be part of an id ("qwen").</summary>
    private static string PathsOnly(string s) => Text(s, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), null);

    private static string Tail(string path)
    {
        var name = path.TrimEnd('\\', '/', '.', ',', ';', ')');
        var cut = name.LastIndexOfAny(new[] { '\\', '/' });
        name = cut >= 0 ? name[(cut + 1)..] : "";
        return name.Length == 0 ? "" : "/" + name;
    }
}
