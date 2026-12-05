using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>The Settings tab: folders, startup behaviour, updates and environment variables.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppHost _host;

    [ObservableProperty] private string _gufoDir = "";
    [ObservableProperty] private string _modelsDir = "";
    [ObservableProperty] private string _ggufDir = "";
    [ObservableProperty] private string _hfHome = "";
    [ObservableProperty] private string _logDir = "";
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private bool _closeToTray;
    [ObservableProperty] private bool _stopServersOnExit;
    [ObservableProperty] private bool _checkForUpdatesOnStart;
    [ObservableProperty] private bool _includePrereleases;
    [ObservableProperty] private int _keepBackups;
    [ObservableProperty] private string _releaseRepo = "";
    [ObservableProperty] private string _environmentText = "";
    [ObservableProperty] private bool _environmentNeedsFix;
    [ObservableProperty] private string _savedText = "";

    /// <summary>Raised after settings were saved.</summary>
    public event Action? Saved;

    public string SettingsFile => _host.Store.FilePath;

    public SettingsViewModel(AppHost host)
    {
        _host = host;
        Load();
    }

    public void Load()
    {
        var s = _host.Settings;
        GufoDir = s.GufoDir; ModelsDir = s.ModelsDir; GgufDir = s.GgufDir; HfHome = s.HfHome; LogDir = s.LogDir;
        StartWithWindows = Autostart.IsEnabled();
        CloseToTray = s.CloseToTray; StopServersOnExit = s.StopServersOnExit;
        CheckForUpdatesOnStart = s.CheckForUpdatesOnStart; IncludePrereleases = s.IncludePrereleases;
        KeepBackups = s.KeepBackups; ReleaseRepo = s.ReleaseRepo;
        RefreshEnvironment();
    }

    public void RefreshEnvironment()
    {
        var plan = EnvironmentSetup.Plan(_host.Settings);
        EnvironmentNeedsFix = plan.Count > 0;
        EnvironmentText = plan.Count == 0
            ? "Your user environment matches these settings, so gufo works the same from any terminal."
            : "So gufo works the same from a terminal, these user environment variables should change:\n" +
              string.Join("\n", plan.Select(c => c.Name == "PATH"
                  ? $"   PATH: add {c.Wanted} ({c.Description.Replace($"adds {c.Wanted} ", "")})"
                  : $"   {c.Name} = {c.Wanted}   (now {(string.IsNullOrEmpty(c.Current) ? "not set" : c.Current)}; {c.Description})"));
    }

    [RelayCommand]
    private void Save()
    {
        if (string.IsNullOrWhiteSpace(GufoDir) || string.IsNullOrWhiteSpace(ModelsDir)) { Shell.Info("The Gufo and models folders can't be empty."); return; }
        if (!System.Text.RegularExpressions.Regex.IsMatch(ReleaseRepo.Trim(), @"^[\w.-]+/[\w.-]+$")) { Shell.Info("The release repository must look like owner/name, for example gufo-org/gufo."); return; }
        var s = _host.Settings;
        s.GufoDir = GufoDir.Trim().TrimEnd('\\'); s.ModelsDir = ModelsDir.Trim(); s.GgufDir = GgufDir.Trim(); s.HfHome = HfHome.Trim(); s.LogDir = LogDir.Trim();
        s.CloseToTray = CloseToTray; s.StopServersOnExit = StopServersOnExit;
        s.CheckForUpdatesOnStart = CheckForUpdatesOnStart; s.IncludePrereleases = IncludePrereleases;
        s.KeepBackups = Math.Clamp(KeepBackups, 0, 10); s.ReleaseRepo = ReleaseRepo.Trim();
        s.StartWithWindows = StartWithWindows;
        try { Autostart.Set(StartWithWindows, AppHost.ExePath); }
        catch (Exception e) { Shell.Error("Couldn't change starting with Windows: " + ErrorHints.Explain(e)); }
        _host.Save();
        RefreshEnvironment();
        SavedText = $"Saved at {DateTime.Now:HH:mm:ss}.";
        Saved?.Invoke();
    }

    [RelayCommand]
    private void FixEnvironment()
    {
        var plan = EnvironmentSetup.Plan(_host.Settings);
        if (plan.Count == 0) { RefreshEnvironment(); return; }
        if (!Shell.Confirm(EnvironmentText + "\n\nChange them now? Terminals you open afterwards see the change.")) return;
        try
        {
            EnvironmentSetup.EnsureFolders(_host.Settings);
            EnvironmentSetup.Apply(plan);
        }
        catch (Exception e) { Shell.Error("Couldn't change the environment: " + ErrorHints.Explain(e)); }
        RefreshEnvironment();
    }

    public string AppVersion => MainViewModel.AppVersion;
    public string AppPath => AppHost.ExePath;

    [RelayCommand]
    private void ResetToDefaults()
    {
        if (!Shell.Confirm(
            "Put the options on this page back to their defaults?\n\n" +
            "The folders, starting with Windows, closing to the tray, stopping servers on quit and the update options are reset. " +
            "Each server's Gufo options (context, sessions, speed-up, extra options and so on) go back to Gufo's defaults; which model and port it serves stay. Running servers keep their settings until they restart.\n\n" +
            "A copy of your current settings is saved first, next to settings.json.", "Reset to defaults")) return;
        string backup;
        try { backup = _host.Store.Backup(_host.Settings, DateTime.Now); }
        catch (Exception e) { Shell.Error("Couldn't save a copy of the current settings, so nothing was reset: " + ErrorHints.Explain(e)); return; }

        SettingsStore.ResetAppOptions(_host.Settings);
        try { Autostart.Set(_host.Settings.StartWithWindows, AppHost.ExePath); }
        catch (Exception e) { Shell.Error("Couldn't change starting with Windows: " + ErrorHints.Explain(e)); }
        _host.Save();
        Load();
        SavedText = $"Reset to defaults at {DateTime.Now:HH:mm:ss}. Your previous settings: {Path.GetFileName(backup)}";
        Saved?.Invoke();
    }

    [RelayCommand] private void BrowseGufo() { if (Shell.PickFolder("Gufo folder (where gufo.exe is)", GufoDir) is { } d) GufoDir = d; }
    [RelayCommand] private void BrowseModels() { if (Shell.PickFolder("Models folder (GUFO_MODELS_DIR)", ModelsDir) is { } d) ModelsDir = d; }
    [RelayCommand] private void BrowseGguf() { if (Shell.PickFolder("Folder of your own GGUF files", GgufDir) is { } d) GgufDir = d; }
    [RelayCommand] private void BrowseHf() { if (Shell.PickFolder("Hugging Face cache (HF_HOME)", HfHome) is { } d) HfHome = d; }
    [RelayCommand] private void BrowseLogs() { if (Shell.PickFolder("Folder for server logs", LogDir) is { } d) LogDir = d; }
    [RelayCommand] private void OpenSettingsFile() => Shell.OpenFolder(Path.GetDirectoryName(SettingsFile)!);
}
