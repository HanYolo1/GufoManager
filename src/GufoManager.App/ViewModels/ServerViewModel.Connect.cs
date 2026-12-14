using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Mcp;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// 0.55.0, one-click Connect: writes this server's entry into an installed app's settings file. It shows the change
/// first, saves a copy of the file beside it, writes only Gufo's own entry, records it in Activity and offers Undo.
/// </summary>
public sealed partial class ServerViewModel
{
    [ObservableProperty] private bool _copilotInstalled;
    [ObservableProperty] private bool _openCodeInstalled;
    [ObservableProperty] private bool _clineInstalled;
    [ObservableProperty] private bool _openClawInstalled;

    public static IReadOnlyList<ConnectApp> ConnectApps() =>
        AppConnect.Apps(McpClientConfig.Home, Path.GetDirectoryName(McpClientConfig.CopilotConfigPath)!);

    /// <summary>Which of the apps are installed (their settings folder exists); read when Connect apps opens.</summary>
    public void RefreshInstalledApps()
    {
        var apps = ConnectApps().ToDictionary(a => a.Id, a => a.Installed);
        CopilotInstalled = apps["copilot"];
        OpenCodeInstalled = apps["opencode"];
        ClineInstalled = apps["cline"];
        OpenClawInstalled = apps["openclaw"];
    }

    /// <summary>Called after a change, so "Apps' saved settings" reads the files again.</summary>
    public Action? Connected { get; set; }

    [RelayCommand]
    private void ConnectFor(string id)
    {
        if (ServedModel.Length == 0)
        {
            CopiedText = "Start the text server first: the model name comes from the running server.";
            return;
        }
        var app = ConnectApps().First(a => a.Id == id);
        var snippet = id switch
        {
            "copilot" => AgentApps.Copilot(BaseUrl, ServedModel, AppContext),
            "opencode" => AgentApps.OpenCode(BaseUrl, ServedModel, AppContext),
            "cline" => AgentApps.Cline(BaseUrl, ServedModel, AppContext),
            _ => AgentApps.OpenClaw(BaseUrl, ServedModel, AppContext),
        };
        // A symbolic link (a dotfile setup) is followed: the file it points at is changed, and the link stays.
        var path = AppConnect.Resolve(app.Path);
        try
        {
            string? before = File.Exists(path) ? File.ReadAllText(path) : null;
            ConnectPlan plan;
            try { plan = AppConnect.Plan(app, before, snippet); }
            catch (InvalidDataException e)
            {
                Shell.Copy(snippet);
                Shell.Info($"Gufo Manager left {app.Path} alone: {e.Message}.\n\nThe settings are on the clipboard; add the gufo entry by hand.");
                return;
            }
            if (plan.NoChange) { CopiedText = $"{app.Name} already uses {Name} ({ServedModel}); nothing to change."; return; }
            static string Cut(string t) => t.Length > 1200 ? t[..1200] + "\n..." : t;
            var entry = Cut(plan.Entry);
            var old = plan.Replaces && plan.OldEntry.Length > 0 ? $"\n\nIt replaces Gufo's entry the file has now (anything you added to it by hand goes too; the copy keeps it):\n\n{Cut(plan.OldEntry)}" : "";
            if (!Shell.Confirm(
                    $"Connect {app.Name} to {Name} ({ServedModel}, {Limits})?\n\n{app.Path}\n\n" +
                    (plan.Creates ? "The file doesn't exist yet, so Gufo Manager creates it with only this entry:"
                     : plan.Replaces ? "Gufo's entry in it is replaced with this one; everything else in the file stays as it is:"
                     : "This entry is added; everything else in the file stays as it is:") +
                    $"\n\n{entry}{old}\n\n" + (plan.Creates ? "" : "A copy of the file is saved beside it first. ") +
                    $"Undo puts the file back. {app.Name} picks it up when it restarts.", $"Connect {app.Name}")) return;
            // The app may have saved its file while the question was open: then nothing is written.
            string? now = File.Exists(path) ? File.ReadAllText(path) : null;
            if (now != before)
            {
                Shell.Info($"{app.Name} changed {path} while the question was open, so Gufo Manager left it alone. Press Connect again to see the change against the file as it is now.");
                return;
            }
            var backup = McpClientConfig.Backup(path, DateTime.Now);
            McpClientConfig.Write(path, plan.After);
            var done = $"Connected {app.Name} to {Name} ({ServedModel}): {path}" + (backup is null ? " (created)" : $", old file kept as {Path.GetFileName(backup)}");
            CopiedText = done + ".";
            UndoBar.Instance.Offer($"Connected {app.Name} to {Name}.", () =>
            {
                try
                {
                    // Only if the file is still as written: an app that changed it since keeps its change.
                    if (File.Exists(path) && File.ReadAllText(path) != plan.After)
                    {
                        Shell.Info($"{app.Name} changed {path} since, so Gufo Manager left it as it is." + (backup is null ? "" : $" The old file is {backup}."));
                        return false;
                    }
                    if (plan.Before is null) File.Delete(path);
                    else McpClientConfig.Write(path, plan.Before);
                    CopiedText = $"Put {app.Name}'s settings back as they were.";
                    return true;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error($"Couldn't put {path} back: {ErrorHints.Explain(e)}"); return false; }
                finally { Connected?.Invoke(); }
            });
            Connected?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error($"Couldn't change {path}: {ErrorHints.Explain(e)}"); }
    }
}
