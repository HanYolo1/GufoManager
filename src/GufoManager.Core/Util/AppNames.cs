namespace GufoManager.Core.Util;

/// <summary>
/// 0.59.2: a program's name as people know it. Usage records the process name ("Code", "hermes"); this shows
/// "VS Code" and "Hermes". Names it doesn't know keep their own spelling, with a capital first letter.
/// </summary>
public static class AppNames
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["code"] = "VS Code",
        ["code - insiders"] = "VS Code Insiders",
        ["code-insiders"] = "VS Code Insiders",
        ["hermes"] = "Hermes",
        ["opencode"] = "OpenCode",
        ["cline"] = "Cline",
        ["openclaw"] = "OpenClaw",
        ["copilot"] = "GitHub Copilot",
        ["github copilot"] = "GitHub Copilot",
        ["claude"] = "Claude",
        ["python"] = "Python",
        ["pythonw"] = "Python",
        ["node"] = "Node.js",
        ["lm studio"] = "LM Studio",
        ["lmstudio"] = "LM Studio",
        ["unsloth"] = "Unsloth Studio",
        ["curl"] = "curl",
        ["pwsh"] = "PowerShell",
        ["powershell"] = "PowerShell",
    };

    public static string Display(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return name;
        var n = name.Trim();
        if (Known.TryGetValue(n, out var known)) return known;
        return char.IsLower(n[0]) ? char.ToUpperInvariant(n[0]) + n[1..] : n;
    }
}
