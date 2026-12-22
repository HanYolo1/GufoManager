namespace GufoManager.Core.Util;

/// <summary>What Gufo Manager found, for the summary after the first start (and Help, "Setup summary...").</summary>
public sealed record SummaryFacts(
    string? GufoVersion, string GufoDir, long GpuTotalBytes,
    int ModelsInstalled, long ModelsBytes, string ModelsDir,
    IReadOnlyList<string> RunningServers, string TextServerSetup, bool TextServerRunning,
    string SettingsFile, string LogDir);

public sealed record SummarySection(string Heading, string Text);

public static class SetupSummary
{
    public static IReadOnlyList<SummarySection> Sections(SummaryFacts f)
    {
        var list = new List<SummarySection>
        {
            new("Gufo", f.GufoVersion is { Length: > 0 } v
                ? $"Gufo {v}, in {f.GufoDir}."
                : $"Gufo isn't installed yet (looked in {f.GufoDir}). The Settings > Updates installs it."),
            new("GPU memory", f.GpuTotalBytes > 0
                ? $"{MemoryPlan.Gb(f.GpuTotalBytes)} for models (from Gufo's log when the text server loaded)."
                : "Known once the text server has loaded a model: Windows doesn't report it for this kind of GPU."),
            new("Models", f.ModelsInstalled > 0
                ? $"{f.ModelsInstalled} installed{(f.ModelsBytes > 0 ? $", {Format.Size(f.ModelsBytes)}" : "")}, in {f.ModelsDir}."
                : $"None installed yet. The Models page downloads them (into {f.ModelsDir})."),
            new("Servers running now", f.RunningServers.Count > 0
                ? string.Join("\n", f.RunningServers)
                : "None."),
            new("Text server", f.TextServerSetup + (f.TextServerRunning ? "" : "\nIt isn't running: Start is on the Server page.")),
            new("Where things are", $"Settings: {f.SettingsFile}\nServer logs: {f.LogDir}"),
            new("Next", "Connect apps gives each app its base URL and model name. Settings can start Gufo Manager with Windows and " +
                        "start the text server with it. Task profiles on the Server page switch between sets of servers."),
        };
        return list;
    }
}
