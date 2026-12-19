using System.Text.RegularExpressions;

namespace GufoManager.Core.Mcp;

/// <summary>
/// 0.62.0 review: what MCP answers to another device leave out: file paths (drive, UNC and the user's profile) become
/// "<path>" (the file name kept), and a command line becomes "<command line>". Error text otherwise stays.
/// </summary>
public static partial class McpRedact
{
    [GeneratedRegex(@"(?:[A-Za-z]:|\\\\[^\\/\s]+)[\\/][^\s""'<>|]*", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsPath();

    [GeneratedRegex(@"(?<![\w.])/(?:home|Users|mnt|opt|usr|var|tmp)/[^\s""'<>|]*", RegexOptions.CultureInvariant)]
    private static partial Regex UnixPath();

    [GeneratedRegex(@"\b\S*(?:gufo|llama-server|python)(?:\.exe)?\s+(?:serve|--)\S*(?:\s+\S+)*", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CommandLine();

    public static string Text(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        s = CommandLine().Replace(s, "<command line>");
        s = WindowsPath().Replace(s, m => "<path>" + Tail(m.Value));
        s = UnixPath().Replace(s, m => "<path>" + Tail(m.Value));
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length > 3) s = s.Replace(profile, "<path>", StringComparison.OrdinalIgnoreCase);
        return s;
    }

    private static string Tail(string path)
    {
        var name = path.TrimEnd('\\', '/', '.', ',', ';', ')');
        var cut = name.LastIndexOfAny(new[] { '\\', '/' });
        name = cut >= 0 ? name[(cut + 1)..] : "";
        return name.Length == 0 ? "" : "/" + name;
    }
}
