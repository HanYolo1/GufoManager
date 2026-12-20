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
        Go("Server", Pages.Server); Go("Profiles", Pages.Profiles); Go("Models", Pages.Models); Go("Connect apps", Pages.Connect); Go("Gateway", Pages.Gateway); Go("Usage", Pages.Usage); Go("Hardware", Pages.Hardware); Go("Privacy", Pages.Privacy);
        Go("Updates", Pages.Updates); Go("Settings", Pages.Settings); Go("Help", Pages.Help);

        foreach (var s in TrayServers(showWindow, all: true))
        {
            if (s.ToggleText is { } toggle) list.Add(new($"{toggle} {s.Title}", s.State, s.Toggle));
            list.Add(new($"Show {s.Title}", s.State, s.Show));
        }
        foreach (var chip in ProfileChips.ToList())
            list.Add(new($"Switch to the profile {chip.Name}", chip.IsActive ? "Profile, matches what runs now" : "Profile", () => SwitchProfileCommand.Execute(chip)));

        void Act(string title, string hint, Action run) => list.Add(new(title, hint, run));
        Act("Stop all servers...", "Asks first", () => StopAllCommand.Execute(null));
        foreach (var starter in Starters)
            Act($"Starter profile: {starter.Name}...", "Shows what it adds first", () => { SelectedTab = Pages.Server; AddStarterCommand.Execute(starter); });
        Act("Suggest settings from usage", "Text server, from its log", () => { SelectedTab = Pages.Server; TextServer.SuggestSettingsCommand.Execute(null); });
        Act("Measure the text server's speed...", "Server page, Benchmarks", () => { SelectedTab = Pages.Server; SelectServer(TextServer); ServerPage = ServerPage.Benchmarks; if (TextServer.MeasureSpeedCommand.CanExecute(null)) TextServer.MeasureSpeedCommand.Execute(null); });
        void Quality(string title, string hint, System.Windows.Input.ICommand command) =>
            list.Add(new(title, hint, () => { SelectedTab = Pages.Server; SelectServer(TextServer); ServerPage = ServerPage.Benchmarks; if (command.CanExecute(null)) command.Execute(null); }));
        list.Add(new("Benchmarks: speed and quality checks", "Server page, the text server's measurements", () => { SelectedTab = Pages.Server; SelectServer(TextServer); ServerPage = ServerPage.Benchmarks; }));
        list.Add(new("Test chat with the text server", "Server page", () => { SelectedTab = Pages.Server; SelectServer(TextServer); ServerPage = ServerPage.Chat; }));
        Quality("Run a quality check on the text server...", "Server page, asks first", TextServer.QualityRunCommand);
        Quality("Import a gufo eval result...", "Server page, Benchmarks", TextServer.QualityImportCommand);
        Quality("Open the quality check results folder", "Server page, Benchmarks", TextServer.QualityOpenFolderCommand);
        Act("Check for Gufo updates", "Updates page", () => { SelectedTab = Pages.Updates; _ = Updates.CheckForUpdatesAsync(quiet: false); });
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
        Act("Check this PC", "Help page", () => { SelectedTab = Pages.Help; CheckHardwareCommand.Execute(null); });
        Act("Copy diagnostics", "Help page", () => { SelectedTab = Pages.Help; CopyDiagnosticsCommand.Execute(null); });
        Act("Setup summary...", "Help page", () => ShowSummaryCommand.Execute(null));

        // The rest of the app's buttons that work without picking a row first. CommandSearchCoverageTests checks
        // every command of the view models is here or named there with the reason it isn't.
        void Cmd(string title, string hint, int page, System.Windows.Input.ICommand command) =>
            list.Add(new(title, hint, () => { SelectedTab = page; if (command.CanExecute(null)) command.Execute(null); }));
        Cmd("New profile from servers and models you have...", "Server page", Pages.Server, NewProfileCommand);
        Cmd("Save what runs now as a profile...", "Server page", Pages.Server, SaveProfileCommand);
        Cmd("New profile: help me pick...", "Profiles page", Pages.Profiles, HelpMePickCommand);
        Cmd("New profile: copy what's running...", "Profiles page", Pages.Profiles, NewProfileFromRunningCommand);
        Cmd("New profile: start empty...", "Profiles page", Pages.Profiles, NewEmptyProfileCommand);
        Cmd("Restart the text server", "Server page", Pages.Server, TextServer.RestartCommand);
        Cmd("Open the text server's log", "Server page", Pages.Server, TextServer.OpenLogCommand);
        Cmd("Open the log folder", "Server page", Pages.Server, TextServer.OpenLogFolderCommand);
        Cmd("Speed history of the text server", "Server page", Pages.Server, TextServer.OpenSpeedHistoryCommand);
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
        Cmd("Clear usage counts...", "Usage page, asks first", Pages.Usage, Usage.ClearCommand);
        Cmd("Privacy check", "Privacy page: who can reach your servers, the firewall, what goes over the internet", Pages.Privacy, Privacy.RunCheckCommand);
        Cmd("Measure a power mode...", "Hardware page: speed and power in Silent, Performance or Turbo", Pages.Hardware, Hardware.MeasureModeCommand);
        Act("Profile rules...", "Suggest or switch profiles by time or power", () => EditProfileRulesCommand.Execute(null));
        Act("Why is it slow?", "The text server: heat, power, other programs on the GPU, memory, context", () => WhySlowCommand.Execute(TextServer));
        Act("Undo the last change", "Ctrl+Z, while the Undo bar shows", () => Services.UndoBar.Instance.UndoNow());
        Cmd("Turn the Gateway on", "Gateway page: one address for every Gufo server", Pages.Gateway, Gateway.TurnOnCommand);
        Cmd("Turn the Gateway off", "Gateway page: apps go back to each server's own address", Pages.Gateway, Gateway.TurnOffCommand);
        Cmd("Copy the Gateway address", "Gateway page: the base URL apps use", Pages.Gateway, Gateway.CopyAddressCommand);
        Cmd("Update all models", "Models page", Pages.Models, Models.UpdateAllCommand);
        Cmd("Download all missing model files...", "Models page", Pages.Models, Models.RepairAllCommand);
        Cmd("Refresh the model list", "Models page", Pages.Models, Models.RefreshCommand);
        Cmd("Open the models folder", "Models page", Pages.Models, Models.OpenFolderCommand);
        Cmd("Open the downloads folder", "Models page", Pages.Models, Models.OpenDownloadsCommand);
        Cmd("Update Gufo now", "Updates page", Pages.Updates, Updates.UpdateCommand);
        if (Updates.CanScheduleTonight) Cmd("Install the Gufo update tonight...", "Updates page", Pages.Updates, Updates.ScheduleTonightCommand);
        if (Updates.CanPin) Cmd(Updates.PinButtonText, "Updates page", Pages.Updates, Updates.PinCommand);
        Cmd("Check server options", "Updates page, against the installed Gufo", Pages.Updates, Updates.CheckOptionsCommand);
        Cmd("Add another engine (llama.cpp, Lemonade, a custom program)...", "Settings page: Other engines; picks a program already on this PC", Pages.Settings, Settings.AddEngineCommand);
        Cmd("GPU memory split (GPU and Windows)", "Settings page: whether the split suits your servers", Pages.Settings, Settings.ShowMemorySplitCommand);
        Cmd("Mark the setup as known good", "Updates page: settings, Gufo version and model files", Pages.Updates, Updates.MarkKnownGoodCommand);
        if (Updates.HasKnownGood) Cmd("Return to the known-good setup...", "Updates page", Pages.Updates, Updates.ReturnToKnownGoodCommand);
        Cmd("Install Gufo from a ZIP...", "Updates page", Pages.Updates, Updates.InstallFromZipCommand);
        Cmd("Update Gufo's extensions", "Updates page", Pages.Updates, Updates.UpdateExtensionsCommand);
        Cmd("Open the Gufo folder", "Updates page", Pages.Updates, Updates.OpenGufoFolderCommand);
        Cmd("Open the folder of kept Gufo versions", "Updates page", Pages.Updates, Updates.OpenBackupsCommand);
        Cmd("Open Gufo's release page", "Updates page", Pages.Updates, Updates.OpenReleasePageCommand);
        if (Updates.AppUpdateAvailable) Cmd("Install the Gufo Manager update...", "Updates page", Pages.Updates, Updates.InstallAppUpdateCommand);
        Cmd("Open Gufo Manager's release page", "Updates page", Pages.Updates, Updates.OpenAppReleasePageCommand);
        Cmd("Save settings to a file...", "Help page: export, or move to another PC", Pages.Help, Settings.ExportCommand);
        Cmd("Load settings from a file...", "Help page: import, or set up this PC from another", Pages.Help, Settings.ImportCommand);
        Cmd("Restore a settings backup...", "Settings page", Pages.Settings, Settings.RestoreBackupCommand);
        Cmd("Open the settings backups folder", "Settings page", Pages.Settings, Settings.OpenBackupsFolderCommand);
        Cmd("Open the settings folder", "Settings page", Pages.Settings, Settings.OpenSettingsFileCommand);

        foreach (var (title, hint) in new[]
        {
            ("Folders", "Gufo, models, Hugging Face cache, logs"), ("Startup and closing", "start with Windows, close to tray"),
            ("Notifications", "what shows a notification"), ("Updates", "checks, pre-releases, versions kept, speed check"),
            ("GPU memory and sleep", "memory warning, keep the PC awake"), ("Gufo Manager for agents (MCP)", "agent tools"),
            ("Backups", "settings backups and restore"),
        })
            list.Add(new($"Settings: {title}", hint, () => SelectedTab = Pages.Settings));
        return list;
    }
}
