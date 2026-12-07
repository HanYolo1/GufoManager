using System.Text;
using System.Text.RegularExpressions;

namespace GufoManager.Core.Gufo;

/// <summary>
/// Reads the "Compatibility Verdict" of `gufo diagnose`. Only a clear "unsupported" counts: a verdict
/// that's missing or reads differently (a newer Gufo, a partial result) never stops servers from starting.
/// </summary>
public static class HardwareCheck
{
    private static readonly Regex Verdict = new(@"^=+\s*Compatibility Verdict:\s*\[(?<v>[^\]]+)\]", RegexOptions.Multiline);
    private static readonly Regex Item = new(@"^\s*-\s+(?<name>[\w ]+?)\s+\[(?<st>[^\]]+)\]\s*$", RegexOptions.Multiline);
    private static readonly Regex Field = new(@"^\s*(?<k>Detected|Required)\s*:\s*(?<v>.*)$");

    /// <summary>A message for the user when Gufo says this PC isn't supported; otherwise null.</summary>
    public static string? ProblemFrom(string? diagnoseOutput)
    {
        if (string.IsNullOrWhiteSpace(diagnoseOutput)) return null;
        var v = Verdict.Match(diagnoseOutput);
        if (!v.Success) return null;
        var verdict = v.Groups["v"].Value.Trim();
        if (!IsUnsupported(verdict)) return null;

        var details = new List<string>();
        var section = diagnoseOutput[(v.Index + v.Length)..];
        var lines = section.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("---", StringComparison.Ordinal)) break;
            var m = Item.Match(lines[i]);
            if (!m.Success || !IsUnsupported(m.Groups["st"].Value)) continue;
            string? detected = null, required = null;
            for (int j = i + 1; j < lines.Length && j <= i + 3; j++)
            {
                var f = Field.Match(lines[j]);
                if (!f.Success) break;
                if (f.Groups["k"].Value == "Detected") detected = f.Groups["v"].Value.Trim();
                else required = f.Groups["v"].Value.Trim();
            }
            var line = new StringBuilder("   ").Append(m.Groups["name"].Value.Trim());
            if (detected is not null) line.Append(": found ").Append(detected);
            if (required is not null) line.Append(detected is null ? ": needs " : ", needs ").Append(required);
            details.Add(line.ToString());
        }

        // What Gufo itself says it needs; the fixed wording only when diagnose doesn't list it
        // (so a later Gufo that supports more GPUs isn't contradicted).
        return "Gufo says this PC isn't supported, so its servers can't run here." +
               (details.Count > 0
                   ? "\n\nWhat gufo diagnose found:\n" + string.Join("\n", details)
                   : " Gufo 0.40 needs an AMD Strix Halo GPU (gfx1151, such as the Radeon 8060S) with the AMD display driver.") +
               "\n\nIf this is wrong (for example after a driver update), use \"Check this PC\" on the Help page.";
    }

    private static bool IsUnsupported(string status)
    {
        var s = status.Trim().ToLowerInvariant();
        return s is "unsupported" or "not supported" or "not_supported" or "fail" or "failed";
    }
}
