using System.Text;
using System.Text.RegularExpressions;

namespace GufoManager.Core.Servers;

/// <summary>Builds and reads `gufo serve` command lines.</summary>
public static partial class ServerArgs
{
    /// <summary>Only Qwen4 models carry an MTP head; other models refuse to start with --speculative mtp.</summary>
    public static bool SupportsMtp(string model) =>
        model.Contains("qwen4", StringComparison.OrdinalIgnoreCase);

    /// <param name="mtpModel">First weight shard to pass as --mtp-model, or null to run without MTP.</param>
    public static List<string> Build(ServerProfile p, string? mtpModel)
    {
        var a = new List<string> { "serve", "--port", p.Port.ToString() };
        if (!string.IsNullOrWhiteSpace(p.Host)) { a.Add("--host"); a.Add(p.Host.Trim()); }
        a.Add(p.Kind.Subcommand());
        a.Add("--model");
        a.Add(p.Model.Trim());
        if (p.Kind == ServerKind.Llm)
        {
            if (p.Mtp && mtpModel is not null) { a.AddRange(new[] { "--speculative", "mtp", "--mtp-model", mtpModel }); }
            if (p.Sessions > 0) { a.Add("--sessions"); a.Add(p.Sessions.ToString()); }
            if (p.Context > 0) { a.Add("--context"); a.Add(p.Context.ToString()); }
        }
        else if (p.Sessions > 0)
        {
            a.Add("--sessions"); a.Add(p.Sessions.ToString());
        }
        a.AddRange(Split(p.ExtraArgs));
        return a;
    }

    /// <summary>Splits a typed command line into arguments; double quotes group words.</summary>
    public static List<string> Split(string? line)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(line)) return result;
        var cur = new StringBuilder();
        bool inQuotes = false, any = false;
        foreach (var ch in line)
        {
            if (ch == '"') { inQuotes = !inQuotes; any = true; continue; }
            if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                if (any) { result.Add(cur.ToString()); cur.Clear(); any = false; }
                continue;
            }
            cur.Append(ch); any = true;
        }
        if (any) result.Add(cur.ToString());
        return result;
    }

    /// <summary>Quotes one argument the way Windows programs (and gufo) parse it.</summary>
    public static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return arg;
        var sb = new StringBuilder("\"");
        int backslashes = 0;
        foreach (var ch in arg)
        {
            if (ch == '\\') { backslashes++; continue; }
            if (ch == '"') { sb.Append('\\', backslashes * 2 + 1); sb.Append('"'); backslashes = 0; continue; }
            sb.Append('\\', backslashes); backslashes = 0; sb.Append(ch);
        }
        sb.Append('\\', backslashes * 2);
        sb.Append('"');
        return sb.ToString();
    }

    public static string Join(IEnumerable<string> args) => string.Join(' ', args.Select(Quote));

    /// <summary>What a running gufo process's command line says about the server it is.</summary>
    public sealed record ServeInfo(int Port, ServerKind Kind, string? Model);

    /// <summary>Reads port, kind and model from a `gufo serve` command line; null if it isn't one.</summary>
    public static ServeInfo? ParseServe(string? commandLine)
    {
        if (string.IsNullOrEmpty(commandLine)) return null;
        if (!ServeRegex().IsMatch(commandLine)) return null;
        int port = 8080;
        var pm = PortRegex().Match(commandLine);
        if (pm.Success) port = int.Parse(pm.Groups[1].Value);
        var kind = ServerKind.Llm;
        var km = KindRegex().Match(commandLine);
        if (km.Success && ServerKinds.Parse(km.Groups[1].Value) is { } k) kind = k;
        string? model = null;
        var mm = ModelRegex().Match(commandLine);
        if (mm.Success) model = mm.Groups[1].Success ? mm.Groups[1].Value : mm.Groups[2].Value;
        return new ServeInfo(port, kind, model);
    }

    [GeneratedRegex(@"(^|[\s""])serve(\s|$)")]
    private static partial Regex ServeRegex();
    [GeneratedRegex(@"(?:--port|-p)[\s=]+(\d+)")]
    private static partial Regex PortRegex();
    [GeneratedRegex(@"\s(llm|asr|tts|embedding|rerank|image|video|decision)(\s|$)")]
    private static partial Regex KindRegex();
    [GeneratedRegex(@"(?:--model|-m)[\s=]+(?:""([^""]+)""|(\S+))")]
    private static partial Regex ModelRegex();
}
