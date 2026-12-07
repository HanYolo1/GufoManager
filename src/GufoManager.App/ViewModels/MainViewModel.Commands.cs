using GufoManager.Core.Settings;

namespace GufoManager.App.ViewModels;

/// <summary>One entry of the Ctrl+K command search: what it says, a grey hint, and what it does.</summary>
public sealed record PaletteCommand(string Title, string Hint, Action Run);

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
        Go("Server", Pages.Server); Go("Models", Pages.Models); Go("Connect apps", Pages.Connect); Go("Usage", Pages.Usage);
        Go("Updates", Pages.Updates); Go("Settings", Pages.Settings); Go("Help", Pages.Help);

        foreach (var s in TrayServers(showWindow))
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
        Act("Measure the text server's speed...", "Server page", () => { SelectedTab = Pages.Server; if (TextServer.MeasureSpeedCommand.CanExecute(null)) TextServer.MeasureSpeedCommand.Execute(null); });
        Act("Check for Gufo updates", "Updates page", () => { SelectedTab = Pages.Updates; _ = Updates.CheckForUpdatesAsync(quiet: false); });
        Act("Free up disk space...", "Models page", () => FreeUpSpaceCommand.Execute(null));
        Act("Check all installed models", "Models page", () => { SelectedTab = Pages.Models; Models.CheckAllCommand.Execute(null); });
        Act("Check this PC", "Help page", () => { SelectedTab = Pages.Help; CheckHardwareCommand.Execute(null); });
        Act("Copy diagnostics", "Help page", () => { SelectedTab = Pages.Help; CopyDiagnosticsCommand.Execute(null); });
        Act("Setup summary...", "Help page", () => ShowSummaryCommand.Execute(null));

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
