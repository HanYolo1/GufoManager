namespace GufoManager.Core.Util;

/// <summary>What a text server's log shows about how it is used.</summary>
public sealed record UsageMeasure(int Requests, int LargestTokens, int MostAtOnce, string? Since);

/// <summary>
/// Settings advice from real usage: how much of the context the largest request filled and how many requests ran at
/// once, from Gufo's log on this machine. Only suggestions, never applied; Gufo's own recommendations stay as they are.
/// </summary>
public static class SettingsAdvice
{
    /// <summary>Fewer finished requests than this say too little to advise on.</summary>
    public const int MinRequests = 20;

    public static UsageMeasure Measure(IReadOnlyList<GufoLogLine> lines)
    {
        var finished = GufoLog.Finished(lines).Where(f => f.PromptTokens is not null).ToList();
        int largest = finished.Count == 0 ? 0 : finished.Max(f => f.PromptTokens!.Value + (f.GeneratedTokens ?? 0));
        return new UsageMeasure(finished.Count, largest, GufoLog.MostOpen(lines), finished.FirstOrDefault()?.Time);
    }

    /// <summary>The advice lines, or one line saying there isn't enough to go on yet.</summary>
    public static List<string> Advise(UsageMeasure m, int context, int sessions)
    {
        if (m.Requests < MinRequests)
            return new() { $"Not enough to go on yet: {m.Requests} finished request{(m.Requests == 1 ? "" : "s")} in the log, at least {MinRequests} are needed." };
        var advice = new List<string>();
        if (context > 0)
        {
            var share = (double)m.LargestTokens / context;
            var used = $"The largest of {m.Requests} requests used {Display.ContextShort(m.LargestTokens)} of the {Display.ContextShort(context)} context ({Math.Min(share, 1):P0}).";
            if (share >= ContextMeter.WarnAt)
                advice.Add(used + " Longer conversations may get cut or refused: a larger context would help, if GPU memory allows.");
            else if (share < 0.25 && context > 16 * 1024)
                advice.Add(used + $" A context of {Display.ContextShort(Smaller(m.LargestTokens))} would still fit it twice over and leave GPU memory free.");
            else
                advice.Add(used + " The context suits how the server is used.");
        }
        if (sessions > 0)
        {
            if (m.MostAtOnce > sessions)
                advice.Add($"Up to {m.MostAtOnce} requests ran at once with {sessions} session{(sessions == 1 ? "" : "s")}: the others waited. More sessions would answer them together, using more GPU memory.");
            else if (sessions > 1 && m.MostAtOnce <= 1)
                advice.Add($"Requests never overlapped, yet {sessions} sessions are set: 1 session would leave GPU memory free (or allow a larger context).");
            else
                advice.Add($"Up to {m.MostAtOnce} request{(m.MostAtOnce == 1 ? "" : "s")} ran at once with {sessions} session{(sessions == 1 ? "" : "s")}: that fits.");
        }
        return advice;
    }

    /// <summary>The next power of two (in k) at least twice <paramref name="tokens"/>, from 8k.</summary>
    public static int Smaller(int tokens)
    {
        int k = 8 * 1024;
        while (k < tokens * 2) k *= 2;
        return k;
    }
}
