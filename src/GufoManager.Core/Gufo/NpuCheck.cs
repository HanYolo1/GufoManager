using System.Text.RegularExpressions;

namespace GufoManager.Core.Gufo;

/// <summary>What Gufo's own NPU check says: passed or not, and its line in words.</summary>
public sealed record NpuState(bool Ok, string Text);

/// <summary>
/// 0.37.0: reads the NPU check from `gufo diagnose --section npu` (Gufo 0.42.0):
/// "  [PASS] npu: XDNA NPU xrt0 opens through XRT", then "      - driver: NPU Strix Halo" and other details.
/// </summary>
public static partial class NpuCheck
{
    public static readonly string[] Command = { "diagnose", "--section", "npu" };

    /// <summary>The NPU check's result, or null when the output has none (an older Gufo, or no such section).</summary>
    public static NpuState? Parse(string output)
    {
        var lines = output.Replace("\r", "").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var m = CheckRegex().Match(lines[i]);
            if (!m.Success) continue;
            var ok = m.Groups[1].Value.Equals("PASS", StringComparison.OrdinalIgnoreCase);
            var text = m.Groups[2].Value.Trim();
            // The driver line names the NPU ("NPU Strix Halo"); it reads better than the device node.
            for (int j = i + 1; j < lines.Length && lines[j].TrimStart().StartsWith('-'); j++)
            {
                var d = DriverRegex().Match(lines[j]);
                if (d.Success && d.Groups[1].Value.Trim() is { Length: > 0 } driver) { text += $" ({driver})"; break; }
            }
            return new NpuState(ok, text);
        }
        return null;
    }

    [GeneratedRegex(@"^\s*\[(PASS|FAIL|WARN|SKIP)\]\s+npu:\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex CheckRegex();

    [GeneratedRegex(@"^\s*-\s*driver:\s*(.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex DriverRegex();
}
