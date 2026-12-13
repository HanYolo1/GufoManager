using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// 0.35.0: the known-good setup. "Mark as known good" saves the settings, the Gufo version and the model files as they
/// are; "Return to known good..." shows what differs and puts back what can be put back: the settings (Gufo Manager
/// restarts, as for a settings backup) and Gufo (when that version is among the previous versions kept).
/// </summary>
public sealed partial class UpdatesViewModel
{
    /// <summary>"13 Dec 2026 14:02 · Gufo 0.41.0 · 3 servers · 8 models", or what to do when none was marked.</summary>
    [ObservableProperty] private string _knownGoodText = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ReturnToKnownGoodCommand))] private bool _hasKnownGood;

    private void LoadKnownGood()
    {
        var kg = _host.KnownGood.Load();
        HasKnownGood = kg is not null;
        KnownGoodText = kg is { } k
            ? "Marked " + k.Info.Describe(k.Settings.Servers.Count) + "."
            : "None yet. When everything works as you want, mark it: you can come back to it after a change goes wrong.";
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task MarkKnownGoodAsync()
    {
        if (_host.KnownGood.Load() is { } old &&
            !Shell.Confirm($"Replace the known-good setup from {old.Info.Time:d MMM HH:mm} with the setup as it is now?", "Mark as known good")) return;
        try
        {
            _host.Save();
            var modelsDir = _host.Settings.ModelsDir;
            var models = await Task.Run(() => KnownGood.ModelsNow(modelsDir));
            var gufo = _installedVersion ?? (await _host.Cli.GetVersionAsync())?.Version;
            _host.KnownGood.Mark(_host.Settings, AppHost.Version, gufo, models, DateTime.Now);
            LoadKnownGood();
            if (_host.KnownGood.Load() is { } now)
                _host.Activity.Record("Marked the setup as known good: " + now.Info.Describe(now.Settings.Servers.Count));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Shell.Error("Couldn't save the known-good setup: " + ErrorHints.Explain(e));
        }
    }

    private bool CanReturnToKnownGood() => !Busy && HasKnownGood;

    [RelayCommand(CanExecute = nameof(CanReturnToKnownGood))]
    private async Task ReturnToKnownGoodAsync()
    {
        if (_host.KnownGood.Load() is not { } kg) { LoadKnownGood(); return; }
        var settings = SettingsHistory.Changes(_host.Settings, kg.Settings);
        var gufo = kg.Info.GufoVersion is { } gv && gv != _installedVersion ? gv : null;
        var gufoBackup = gufo is null ? null : Backups.FirstOrDefault(b => b.Version == gufo);
        var modelsDir = _host.Settings.ModelsDir;
        var models = KnownGood.ModelDifferences(kg.Info.Models, await Task.Run(() => KnownGood.ModelsNow(modelsDir)));

        string Bullets(IReadOnlyList<string> items, int show = 10) =>
            string.Join("\n", items.Take(show).Select(i => "  • " + i)) + (items.Count > show ? $"\n  • and {items.Count - show} more" : "");
        var modelText = models.Count == 0 ? "" :
            "\n\nModels (these can't be put back: Gufo keeps only each model's current files):\n" + Bullets(models);

        if (settings.Count == 0 && gufoBackup is null)
        {
            Shell.Info((gufo is null ? "The settings and Gufo are as they were marked known good." :
                        $"The settings are as they were marked. Gufo {gufo} isn't among the previous versions kept, so Gufo can't go back to it here " +
                        "(Install from ZIP on this page can, with that version's ZIP).") + modelText);
            return;
        }

        var text = $"Return to the setup marked known good on {kg.Info.Time:d MMM yyyy HH:mm}?\n\n";
        if (settings.Count > 0) text += "Settings that go back:\n" + Bullets(settings) + "\n\n";
        if (gufoBackup is not null) text += $"Gufo goes back from {_installedVersion ?? "the current version"} to {gufo}; running servers are stopped and started again.\n\n";
        else if (gufo is not null) text += $"Gufo {gufo} isn't among the previous versions kept, so Gufo stays at {_installedVersion}.\n\n";
        if (settings.Count > 0) text += "Gufo Manager then restarts to put the settings back. The current settings are kept as a backup (Settings > Updates). " +
                                        "Running servers keep running until they're restarted.";
        text += modelText;
        if (!Shell.Confirm(text.TrimEnd(), "Return to known good")) return;

        if (gufoBackup is not null)
        {
            await RunAsync($"rollback to {gufoBackup.Version}", async (p, ct) => { await _host.Updates.RollbackAsync(gufoBackup, p, ct); return null; });
            if (_installedVersion != gufo)
            {
                Shell.Error($"Gufo didn't go back to {gufo} (What happened on this page says why), so the settings were left as they are.");
                return;
            }
        }
        _host.Activity.Record($"Returned to the known-good setup from {kg.Info.Time:d MMM yyyy HH:mm}" +
                              (gufoBackup is not null ? $" (Gufo {gufo})" : "") + (settings.Count > 0 ? ", settings restored" : ""));
        if (settings.Count == 0) return;
        try { await ((App)System.Windows.Application.Current).RestartToRestoreAsync(kg.Folder); }
        catch (Exception e) { Shell.Error("Couldn't restart Gufo Manager to put the settings back: " + ErrorHints.Explain(e)); }
    }
}
