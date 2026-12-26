using GufoManager.Core.Servers;
using GufoManager.Core.Settings;

namespace GufoManager.App.ViewModels;

/// <summary>One entry of the Ctrl+K command search: what it says, a grey hint, and what it does.</summary>
public sealed record PaletteCommand(string Title, string Hint, Action Run)
{
    /// <summary>What a screen reader says for the line: its title and its kind.</summary>
    public string Spoken => Hint.Length > 0 ? $"{Title}, {Hint}" : Title;
    public override string ToString() => Spoken;
}

/// <summary>Ctrl+K: pages, servers, actions (Stop all among them) and settings, found by typing.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Set by the window: opens the Ctrl+K command search.</summary>
    public Action? ShowCommandSearch { get; set; }

    [CommunityToolkit.Mvvm.Input.RelayCommand] private void OpenCommandSearch() => ShowCommandSearch?.Invoke();

    public IReadOnlyList<PaletteCommand> PaletteCommands(Action showWindow)
    {
        var list = new List<PaletteCommand>();
        void Go(string page, int tab, string hint = "Page") => list.Add(new($"Go to {page}", hint, () => SelectedTab = tab));
        Go("Run", Pages.Server); Go("Models", Pages.Models);
        list.Add(new("Go to Connect: connections", "Page: phones, PCs, apps and agents with their own keys", () => { ConnectList = true; SelectedTab = Pages.Connect; }));
        Cmd("Add a connection...", "Connect: a phone, another PC, an app or an agent", Pages.Connect, Gateway.AddConnectionCommand);
        list.Add(new("Go to Connect: on this PC", "Page: set up apps on this PC", () => { ConnectOnPc = true; SelectedTab = Pages.Connect; }));
        Go("Connect: other devices (Gateway)", Pages.Gateway); Go("Settings: privacy", Pages.Privacy);
        Go("Work", Pages.Work, "Page: what your agents do, task by task");
        Cmd("Start a task...", "Work: a goal for an agent on this PC", Pages.Work, StartTaskCommand);
        Cmd("Task settings...", "Work: which agents and folders, and whether devices may start tasks", Pages.Work, EditTaskSettingsCommand);
        Cmd("Stop all tasks", "Work", Pages.Work, StopAllTasksCommand);
        Cmd("Clear the list of agents' tasks...", "Work, asks first", Pages.Work, Work.ClearWorkCommand);
        Go("Monitor: live", Pages.Live); Go("Monitor: requests", Pages.Requests); Go("Monitor: speed and benchmarks", Pages.Benchmarks);
        Go("Monitor: usage", Pages.Usage); Go("Monitor: hardware", Pages.Hardware); Go("Monitor: activity", Pages.Activity);
        Cmd("Clear the list of requests", "Monitor > Requests", Pages.Requests, Monitor.ClearRequestsCommand);
        list.Add(new("Copy the activity list", "Monitor > Activity", () => { SelectedTab = Pages.Activity; CopyActivityCommand.Execute(null); }));
        list.Add(new("Go to Settings", "Page", () => SelectedTab = Pages.Options));
        Go("Settings: updates", Pages.Updates); Go("Help", Pages.Help);

        foreach (var s in TrayServers(showWindow, all: true))
        {
            if (s.ToggleText is { } toggle) list.Add(new($"{toggle} {s.Title}", s.State, s.Toggle));
            list.Add(new($"Show {s.Title}", s.State, s.Show));
        }
        foreach (var card in GroupCards.ToList())
        {
            if (card.CanStart) list.Add(new($"{card.StartText}: group {card.Name}", card.StateText, () => StartGroupCommand.Execute(card)));
            if (card.AnyRunning) list.Add(new($"Stop the group {card.Name}", card.StateText, () => StopGroupCommand.Execute(card)));
            if (card.CanSwitch) list.Add(new($"Switch to the group {card.Name}", "Stops the other models", () => SwitchGroupCommand.Execute(card)));
        }

        void Act(string title, string hint, Action run) => list.Add(new(title, hint, run));
        Act("Stop all servers...", "Asks first", () => StopAllCommand.Execute(null));
        Act("Suggest settings from usage", "Text server, from its log", () => { SelectedTab = Pages.Server; TextServer.SuggestSettingsCommand.Execute(null); });
        Act("Measure the text server's speed...", "Run page, Benchmarks", () => { SelectedTab = Pages.Server; SelectServer(TextServer); ServerPage = ServerPage.Benchmarks; if (TextServer.MeasureSpeedCommand.CanExecute(null)) TextServer.MeasureSpeedCommand.Execute(null); });
        void Quality(string title, string hint, System.Windows.Input.ICommand command) =>
            list.Add(new(title, hint, () => { SelectedTab = Pages.Server; SelectServer(TextServer); ServerPage = ServerPage.Benchmarks; if (command.CanExecute(null)) command.Execute(null); }));
        list.Add(new("Benchmarks: speed and quality checks", "Run page, the text server's measurements", () => { SelectedTab = Pages.Server; SelectServer(TextServer); ServerPage = ServerPage.Benchmarks; }));
        list.Add(new("Test chat with the text server", "Run page", () => { SelectedTab = Pages.Server; SelectServer(TextServer); ServerPage = ServerPage.Chat; }));
        Quality("Run a quality check on the text server...", "Run page, asks first", TextServer.QualityRunCommand);
        Quality("Import a gufo eval result...", "Run page, Benchmarks", TextServer.QualityImportCommand);
        Quality("Open the quality check results folder", "Run page, Benchmarks", TextServer.QualityOpenFolderCommand);
        Act("Check for Gufo updates", "Settings > Updates", () => { SelectedTab = Pages.Updates; _ = Updates.CheckForUpdatesAsync(quiet: false); });
        Act("Free up disk space...", "Models page", () => FreeUpSpaceCommand.Execute(null));
        foreach (var (id, app) in new[] { ("copilot", "GitHub Copilot"), ("opencode", "OpenCode"), ("cline", "Cline"), ("openclaw", "OpenClaw") })
            Act($"Connect {app}", "Write the text server into its settings (shows the change first, with Undo)", () =>
            {
                if (TextServer.ConnectForCommand.CanExecute(id)) TextServer.ConnectForCommand.Execute(id);
                else Services.Shell.Info(TextServer.ConnectTip, $"Connect {app}");
            });
        Act("Find duplicate models...", "Gufo's models folder, the GGUF folder, LM Studio", () => FindDuplicateModelsCommand.Execute(null));
        Act("Bring your own model", "Models page: your own GGUF models, with engine, speed-up and samplers", () => { SelectedTab = Pages.Models; Models.View = ModelsView.Experimental; });
        Act("Find models on this PC", "Bring your own model: GGUF folder, LM Studio, the Hugging Face cache and folders you added", () => { SelectedTab = Pages.Models; Models.View = ModelsView.Experimental; Models.FindOwnModelsCommand.Execute(null); });
        Act("Add a folder of models...", "Bring your own model: one more folder to look in", () => { SelectedTab = Pages.Models; Models.View = ModelsView.Experimental; Models.AddOwnFolderCommand.Execute(null); });
        Act("Add a GGUF file...", "Bring your own model", () => { SelectedTab = Pages.Models; Models.View = ModelsView.Experimental; Models.AddOwnFileCommand.Execute(null); });
        Act("Check all installed models", "Models page", () => { SelectedTab = Pages.Models; Models.CheckAllCommand.Execute(null); });
        Act("Check this PC", "Help: Troubleshoot", () => { SelectedTab = Pages.Help; CheckHardwareCommand.Execute(null); });
        Act("Copy diagnostics", "Help: Troubleshoot", () => { SelectedTab = Pages.Help; CopyDiagnosticsCommand.Execute(null); });
        Act("Setup summary...", "Help: Troubleshoot", () => ShowSummaryCommand.Execute(null));

        // The rest of the app's buttons that work without picking a row first. CommandSearchCoverageTests checks
        // every command of the view models is here or named there with the reason it isn't.
        void Cmd(string title, string hint, int page, System.Windows.Input.ICommand command) =>
            list.Add(new(title, hint, () => { SelectedTab = page; if (command.CanExecute(null)) command.Execute(null); }));
        Cmd("New group: help me pick...", "Run page", Pages.Server, HelpMePickCommand);
        foreach (var use in Enum.GetValues<GroupUse>())
            Act($"New group: starter for {GroupPicker.UseName(use)}...", "Shows its models and downloads first", () => { SelectedTab = Pages.Server; StarterGroupCommand.Execute(use); });
        Cmd("New group: copy what's running...", "Run page", Pages.Server, NewGroupFromRunningCommand);
        Cmd("New group: start empty...", "Run page", Pages.Server, NewEmptyGroupCommand);
        Cmd("Import a group...", "Run page", Pages.Server, ImportGroupCommand);
        Cmd("Restart the text server", "Run page", Pages.Server, TextServer.RestartCommand);
        Cmd("Open the text server's log", "Run page", Pages.Server, TextServer.OpenLogCommand);
        Cmd("Open the log folder", "Run page", Pages.Server, TextServer.OpenLogFolderCommand);
        Cmd("Speed history of the text server", "Run page", Pages.Server, TextServer.OpenSpeedHistoryCommand);
        Cmd("Copy the text server's address", "Connect apps", Pages.Connect, TextServer.CopyBaseUrlCommand);
        Cmd("Copy the text server's model name", "Connect apps", Pages.Connect, TextServer.CopyModelNameCommand);
        Cmd("Copy the text server's API key", "Connect apps", Pages.Connect, TextServer.CopyApiKeyCommand);
        Cmd("Copy for Hermes, all roles", "Connect apps", Pages.Connect, CopyHermesRolesCommand);
        foreach (var (app, name) in new[] { ("copilot", "GitHub Copilot (app and CLI)"), ("opencode", "OpenCode"), ("cline", "Cline"), ("openclaw", "OpenClaw") })
            list.Add(new($"Copy for {name}", "Connect apps, the text server's model and limits", () => { SelectedTab = Pages.Connect; TextServer.CopyForCommand.Execute(app); }));
        Cmd("Copy for Continue, all roles", "Connect apps", Pages.Connect, CopyContinueRolesCommand);
        Cmd("Open servers.json", "Connect apps", Pages.Connect, OpenServerDirectoryCommand);
        Cmd("Copy the path of servers.json", "Connect apps", Pages.Connect, CopyServerDirectoryPathCommand);
        Cmd("Check the apps' saved settings", "Connect apps, read only", Pages.Connect, CheckAppsCommand);
        Cmd("Copy the MCP setting for Claude Code", "Connect apps, agent tools", Pages.Connect, CopyMcpClaudeCodeCommand);
        Cmd("Copy the MCP setting for Copilot (VS Code, app, CLI)", "Connect apps, agent tools", Pages.Connect, CopyMcpVsCodeCommand);
        Cmd("Copy the MCP setting for Hermes", "Connect apps, agent tools", Pages.Connect, CopyMcpHermesCommand);
        Cmd("Copy the MCP setting for Continue", "Connect apps, agent tools", Pages.Connect, CopyMcpContinueCommand);
        Cmd("Copy the MCP setting for LM Studio", "Connect apps, agent tools", Pages.Connect, CopyMcpLmStudioCommand);
        Cmd("Add Gufo Manager to Copilot...", "Connect apps, asks first", Pages.Connect, WriteMcpVsCodeCommand);
        Cmd("Add Gufo Manager to Hermes...", "Connect apps, asks first", Pages.Connect, WriteMcpHermesCommand);
        Cmd("Add Gufo Manager to Continue...", "Connect apps, asks first", Pages.Connect, WriteMcpContinueCommand);
        Cmd("Add Gufo Manager to LM Studio...", "Connect apps, asks first", Pages.Connect, WriteMcpLmStudioCommand);
        Act("What agents may do", "Connect > Connections: agent tools (MCP), their token and port, start and stop, edit groups", () => SelectedTab = Pages.Connections);
        Cmd("Clear usage counts...", "Monitor > Usage, asks first", Pages.Usage, Usage.ClearCommand);
        Cmd("Privacy check", "Settings > Privacy: who can reach your servers, the firewall, what goes over the internet", Pages.Privacy, Privacy.RunCheckCommand);
        Cmd("Measure a power mode...", "Monitor > Hardware: speed and power in Silent, Performance or Turbo", Pages.Hardware, Hardware.MeasureModeCommand);
        Act("Why is it slow?", "The text server: heat, power, other programs on the GPU, memory, context", () => WhySlowCommand.Execute(TextServer));
        Act("Undo the last change", "Ctrl+Z, while the Undo bar shows", () => Services.UndoBar.Instance.UndoNow());
        Cmd("Turn the Gateway on", "Connect > Other devices: one address for every Gufo server", Pages.Gateway, Gateway.TurnOnCommand);
        Cmd("Turn the Gateway off", "Connect > Other devices: apps go back to each server's own address", Pages.Gateway, Gateway.TurnOffCommand);
        Cmd("Copy the Gateway address", "Connect > Other devices: the base URL apps use", Pages.Gateway, Gateway.CopyAddressCommand);
        Cmd("Update all models", "Models page", Pages.Models, Models.UpdateAllCommand);
        Cmd("Download all missing model files...", "Models page", Pages.Models, Models.RepairAllCommand);
        Cmd("Refresh the model list", "Models page", Pages.Models, Models.RefreshCommand);
        Cmd("Open the models folder", "Models page", Pages.Models, Models.OpenFolderCommand);
        Cmd("Open the downloads folder", "Models page", Pages.Models, Models.OpenDownloadsCommand);
        Cmd("Update Gufo now", "Settings > Updates", Pages.Updates, Updates.UpdateCommand);
        if (Updates.CanScheduleTonight) Cmd("Install the Gufo update tonight...", "Settings > Updates", Pages.Updates, Updates.ScheduleTonightCommand);
        if (Updates.CanPin) Cmd(Updates.PinButtonText, "Settings > Updates", Pages.Updates, Updates.PinCommand);
        Cmd("Check server options", "Settings > Updates, against the installed Gufo", Pages.Updates, Updates.CheckOptionsCommand);
        Cmd("Add another engine (llama.cpp, Lemonade, a custom program)...", "Settings page: Other engines; picks a program already on this PC", Pages.Settings, Settings.AddEngineCommand);
        Cmd("GPU memory split (GPU and Windows)", "Settings page: whether the split suits your servers", Pages.Settings, Settings.ShowMemorySplitCommand);
        Cmd("Mark the setup as known good", "Settings > Updates: settings, Gufo version and model files", Pages.Updates, Updates.MarkKnownGoodCommand);
        if (Updates.HasKnownGood) Cmd("Return to the known-good setup...", "Settings > Updates", Pages.Updates, Updates.ReturnToKnownGoodCommand);
        Cmd("Install Gufo from a ZIP...", "Settings > Updates", Pages.Updates, Updates.InstallFromZipCommand);
        Cmd("Update Gufo's extensions", "Settings > Updates", Pages.Updates, Updates.UpdateExtensionsCommand);
        Cmd("Open the Gufo folder", "Settings > Updates", Pages.Updates, Updates.OpenGufoFolderCommand);
        Cmd("Open the folder of kept Gufo versions", "Settings > Updates", Pages.Updates, Updates.OpenBackupsCommand);
        Cmd("Open Gufo's release page", "Settings > Updates", Pages.Updates, Updates.OpenReleasePageCommand);
        if (Updates.AppUpdateAvailable) Cmd("Install the Gufo Manager update...", "Settings > Updates", Pages.Updates, Updates.InstallAppUpdateCommand);
        Cmd("Open Gufo Manager's release page", "Settings > Updates", Pages.Updates, Updates.OpenAppReleasePageCommand);
        Cmd("Save settings to a file...", "Settings: export, or move to another PC", Pages.Settings, Settings.ExportCommand);
        Cmd("Load settings from a file...", "Settings: import, or set up this PC from another", Pages.Settings, Settings.ImportCommand);
        Cmd("Restore a settings backup...", "Settings page", Pages.Settings, Settings.RestoreBackupCommand);
        Cmd("Open the settings backups folder", "Settings page", Pages.Settings, Settings.OpenBackupsFolderCommand);
        Cmd("Open the settings folder", "Settings page", Pages.Settings, Settings.OpenSettingsFileCommand);

        foreach (var (title, hint) in new[]
        {
            ("Folders", "Gufo, models, Hugging Face cache, logs"), ("Startup and closing", "start with Windows, close to tray"),
            ("Notifications", "what shows a notification"), ("Updates", "checks, pre-releases, versions kept, speed check"),
            ("GPU memory and sleep", "memory warning, keep the PC awake"),
            ("Backups", "settings backups and restore"),
        })
            list.Add(new($"Settings: {title}", hint, () => SelectedTab = Pages.Settings));
        return list;
    }
}
