using System.Text.RegularExpressions;

namespace GufoManager.Core.Gufo;

/// <summary>0.67.2: why `gufo model install` or `update` failed, in plain words, from what it printed.</summary>
public static partial class ModelJobFailure
{
    public const string InUse =
        "Windows didn't let Gufo replace the model's files, most likely because a program still has them open, such as a server " +
        "running this model. The model works as before, and files already downloaded are used again. Stop that program and try again.";

    public static string Reason(string output)
    {
        var last = output.Split('\n').Select(l => l.Trim())
            .LastOrDefault(l => l.Length > 0 && !l.StartsWith("[failed", StringComparison.Ordinal) && !l.StartsWith("> gufo ", StringComparison.Ordinal));
        if (last is null) return "Gufo gave no reason.";
        return InUseRegex().IsMatch(last) ? $"{InUse} (Gufo said: {last})" : last;
    }

    // Windows errors 5 (access denied) and 32 (used by another process), as Rust and C++ write them.
    [GeneratedRegex(@"access is denied|used by another process|\b(os )?error (5|32)\b", RegexOptions.IgnoreCase)]
    private static partial Regex InUseRegex();
}
