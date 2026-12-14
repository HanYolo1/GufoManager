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

    /// <summary>Why Connect is greyed out, or what it does (shown on the button, also when it's disabled).</summary>
    public string ConnectTip =>
        ServedModel.Length == 0 ? "Start the text server first: Connect writes the model it serves and its address."
        : AppContext is null ? NoContext
        : "Adds this server to the app's settings file: shows the change first, keeps a copy of the file, changes nothing else, and offers Undo";

    private bool CanConnect(string? id) => ServedModel.Length > 0 && AppContext is not null;

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private void ConnectFor(string? id)
    {
        if (id is null || !CanConnect(id) || AppContext is not { } ctx) return;
        var app = ConnectApps().First(a => a.Id == id);
        var title = $"Connect {app.Name}";
        var snippet = id switch
        {
            "copilot" => AgentApps.Copilot(BaseUrl, ServedModel, ctx),
            "opencode" => AgentApps.OpenCode(BaseUrl, ServedModel, ctx),
            "cline" => AgentApps.Cline(BaseUrl, ServedModel, ctx),
            _ => AgentApps.OpenClaw(BaseUrl, ServedModel, ctx),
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
                if (Shell.Confirm($"Gufo Manager left {path} alone: {e.Message}.\n\nCopy {app.Name}'s settings to the clipboard, to add the gufo entry by hand?", title))
                {
                    Shell.Copy(snippet);
                    CopiedText = $"Copied {app.Name}'s settings ({ServedModel}).";
                }
                return;
            }
            if (plan.NoChange) { Shell.Info($"{app.Name} already uses {Name} ({ServedModel}, {Limits}). Nothing to change.", title); return; }
            var where = AppConnect.Location(id);
            var intro = $"{app.Name} will use {Name} ({ServedModel}, {Limits})." +
                        (plan.Creates ? " Its settings file doesn't exist yet, so Gufo Manager creates it with only this entry."
                         : plan.Replaces ? $" Gufo's entry ({where}) is replaced; everything else in the file stays exactly as it is."
                         : $" This entry is added {where}; everything else in the file stays exactly as it is.");
            var outro = (plan.Creates ? "" : "A copy of the file is saved beside it first. ") + $"Undo puts the file back. {app.Name} picks it up when it restarts.";
            if (!Shell.ConfirmConnect(title, intro, path, "The entry Gufo Manager writes:", plan.Entry,
                    plan.Replaces && plan.OldEntry.Length > 0 ? "It replaces the entry the file has now (anything added to it by hand goes too; the copy keeps it):" : null,
                    plan.Replaces ? plan.OldEntry : null, outro, "Connect")) return;
            // The app may have saved its file while the question was open: then nothing is written.
            string? now = File.Exists(path) ? File.ReadAllText(path) : null;
            if (now != before)
            {
                Shell.Info($"{app.Name} changed {path} while the question was open, so Gufo Manager left it alone. Press Connect again to see the change against the file as it is now.", title);
                return;
            }
            var backup = McpClientConfig.Backup(path, DateTime.Now);
            McpClientConfig.Write(path, plan.After);
            CopiedText = $"Connected {app.Name} to {Name} ({ServedModel}): {path}" + (backup is null ? " (created)." : $", old file kept as {Path.GetFileName(backup)}.");
            // The Undo bar is the visible result, at the bottom of the window; the line under the buttons keeps the details.
            UndoBar.Instance.Offer($"Connected {app.Name} to {Name}.", () =>
            {
                try
                {
                    // Only if the file is still as written: an app that changed it since keeps its change.
                    if (File.Exists(path) && File.ReadAllText(path) != plan.After)
                    {
                        Shell.Info($"{app.Name} changed {path} since, so Gufo Manager left it as it is." + (backup is null ? "" : $" The old file is {backup}."), title);
                        return false;
                    }
                    if (plan.Before is null) File.Delete(path);
                    else McpClientConfig.Write(path, plan.Before);
                    if (backup is not null) File.Delete(backup);   // put back exactly: no copy left over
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
