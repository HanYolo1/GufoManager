using System.Text;
using System.Text.RegularExpressions;

namespace GufoManager.Core.Util;

/// <summary>What goes into "Copy diagnostics".</summary>
public sealed record DiagnosticsInput(
    string AppVersion,
    string Windows,
    string? GufoVersion,
    string ServerState,
    string? ServerCommandLine,
    string SettingsJson,
    string DiskText,
    string? GufoDiagnose,
    IReadOnlyList<string> ServerLogTail,
    IReadOnlyList<string> AppErrorTail,
    IReadOnlyList<string>? Activity = null);

/// <summary>
/// A text report for asking for help: versions, the server's state and command line, settings
/// (paths and options; nothing secret is stored there), disk space, `gufo diagnose`, and the ends
/// of the server log and Gufo Manager's errors.log. The user's name and anything that looks like
/// a token are replaced, so the report can be pasted into a public issue.
/// </summary>
public static partial class Diagnostics
{
    public static string Build(DiagnosticsInput d, string? userProfile = null, string? userName = null)
    {
        var sb = new StringBuilder();
        void Section(string title) => sb.Append("\r\n## ").Append(title).Append("\r\n");
        sb.Append("# Gufo Manager diagnostics\r\n");
        sb.Append(CultureInfo.InvariantCulture, $"Gufo Manager: {d.AppVersion}\r\nWindows: {d.Windows}\r\nGufo: {d.GufoVersion ?? "not found"}\r\n");
        Section("Text server");
        sb.Append(CultureInfo.InvariantCulture, $"State: {d.ServerState}\r\n");
        if (!string.IsNullOrEmpty(d.ServerCommandLine)) sb.Append(CultureInfo.InvariantCulture, $"Command line: {d.ServerCommandLine}\r\n");
        Section("Disk");
        sb.Append(d.DiskText.TrimEnd()).Append("\r\n");
        Section("Settings");
        sb.Append(d.SettingsJson.TrimEnd()).Append("\r\n");
        Section("gufo diagnose");
        sb.Append(string.IsNullOrWhiteSpace(d.GufoDiagnose) ? "(not run)" : d.GufoDiagnose.TrimEnd()).Append("\r\n");
        Section($"Server log (last {d.ServerLogTail.Count} lines)");
        foreach (var l in d.ServerLogTail) sb.Append(l).Append("\r\n");
        Section($"Gufo Manager errors.log (last {d.AppErrorTail.Count} lines)");
        if (d.AppErrorTail.Count == 0) sb.Append("(empty)\r\n");
        foreach (var l in d.AppErrorTail) sb.Append(l).Append("\r\n");
        if (d.Activity is { Count: > 0 } activity)
        {
            Section($"Activity (last {activity.Count}, newest first)");
            foreach (var l in activity) sb.Append(l).Append("\r\n");
        }
        return Redact(sb.ToString(), userProfile, userName);
    }

    /// <summary>
    /// Replaces the user's profile folder with %USERPROFILE%, the user name with &lt;user&gt;, and
    /// values that look like secrets (Hugging Face and GitHub tokens, --api-key / --hf-token / token= values),
    /// and what identifies this PC in `gufo diagnose` (its fingerprint and PCI ids).
    /// </summary>
    /// <summary>
    /// 0.62.2: the step Diagnostics and MCP answers share: the profile folder (as written, with forward slashes, and
    /// with JSON's doubled backslashes) becomes <paramref name="placeholder"/>, then the user name (3+ characters,
    /// a whole word) becomes &lt;user&gt;.
    /// </summary>
    public static string ProfileAndUser(string text, string? userProfile, string? userName, string placeholder)
    {
        if (!string.IsNullOrEmpty(userProfile) && userProfile.Length > 3)
            foreach (var p in new[] { userProfile.Replace(@"\", @"\\"), userProfile, userProfile.Replace('\\', '/') })
                text = text.Replace(p, placeholder, StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(userName) && userName.Length >= 3)
            text = Regex.Replace(text, @"(?<![\w])" + Regex.Escape(userName) + @"(?![\w])", "<user>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return text;
    }

    public static string Redact(string text, string? userProfile, string? userName)
    {
        text = ProfileAndUser(text, userProfile, userName, "%USERPROFILE%");
        text = TokenRegex().Replace(text, "<token>");
        text = SecretOptionRegex().Replace(text, m => m.Groups[1].Value + "<hidden>");
        text = MachineIdRegex().Replace(text, m => m.Groups[1].Value + "<hidden>");
        return text;
    }

    /// <summary>"Fingerprint ID : &lt;sha256&gt;" and "pciId: 0000:c5:00.0" (but not "unavailable" or empty).</summary>
    [GeneratedRegex(@"^(\s*(?:-\s*)?(?:Fingerprint ID|Machine Fingerprint|pciId|pci_id|PCI ID)\s*:[ \t]*)(?!unavailable\b|<hidden>)(\S[^\r\n]*)(?=\r?\n|\z)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex MachineIdRegex();

    [GeneratedRegex(@"\b(hf_[A-Za-z0-9]{20,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})\b")]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"((?:--api-key|--hf-token|--token)[ =]+|(?:token|api_key|apikey|password)""?\s*[=:]\s*""?)(?!<)[^\s""]+", RegexOptions.IgnoreCase)]
    private static partial Regex SecretOptionRegex();
}
