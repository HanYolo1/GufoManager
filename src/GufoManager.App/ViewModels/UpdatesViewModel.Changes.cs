using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.Core.Gufo;
using GufoManager.Core.Updates;

namespace GufoManager.App.ViewModels;

/// <summary>
/// 0.31.0: what a new Gufo changed, as far as Gufo Manager can see: new and removed models, new model types, draft
/// methods and server options, and options your servers pass that its help no longer lists. Worked out the first
/// time the app sees a new Gufo version (whoever installed it), and shown on Settings > Updates until dismissed.
/// </summary>
public sealed partial class UpdatesViewModel
{
    [ObservableProperty] private string _changesTitle = "";
    [ObservableProperty] private string _changesSummary = "";
    [ObservableProperty] private string _changesText = "";
    [ObservableProperty] private bool _changesConcernYou;
    public bool HasChanges => ChangesTitle.Length > 0;
    partial void OnChangesTitleChanged(string value) => OnPropertyChanged(nameof(HasChanges));

    private string SurfacePath => Path.Combine(_host.Store.Machine.AppData, "gufo-surface.json");
    private string BeforePath => Path.Combine(_host.Store.Machine.AppData, "gufo-surface-before.json");

    /// <summary>Reads the installed Gufo again when its version changed, and shows what changed since the last one.</summary>
    public async Task RefreshChangesAsync()
    {
        if (_installedVersion is not { Length: > 0 } version) return;
        try
        {
            var current = GufoSurface.Load(SurfacePath);
            bool fresh = false;
            if (current?.Version != version)
            {
                var now = await GufoSurface.CaptureAsync(_host.Cli);
                if (now is null) return;
                if (current is not null) { current.Save(BeforePath); _host.Settings.DismissedGufoChanges = null; _host.Save(); }
                now.Save(SurfacePath);
                fresh = current is not null;
                current = now;
            }
            var before = GufoSurface.Load(BeforePath);
            if (before is null || before.Version == current.Version || _host.Settings.DismissedGufoChanges == current.Version) { ChangesTitle = ""; return; }

            var used = _host.Settings.Servers.Where(p => !string.IsNullOrWhiteSpace(p.Model))
                .GroupBy(p => Core.Servers.ServerKinds.Subcommand(p.Kind))
                .ToDictionary(g => g.Key, g => (IReadOnlyCollection<string>)g.SelectMany(p => UpdatePolicy.UsedOptions(_host.Servers.ArgumentsFor(p))).ToHashSet(), StringComparer.Ordinal);
            var c = GufoChanges.Between(before, current, used);
            var names = before.Names.Concat(current.Names).GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.Last().Value);
            ChangesConcernYou = c.GoneOptionsYouUse.Count > 0;
            ChangesSummary = c.Summary + ".";
            ChangesText = string.Join("\n", c.Lines(names).Select(l => "•  " + l));
            ChangesTitle = $"What changed from Gufo {c.From} to {c.To}";
            // An option your servers pass that the new Gufo no longer lists may stop a server starting: say so once.
            if (fresh && ChangesConcernYou)
                _host.RaiseNotify($"Gufo {c.To}: check your servers", c.Lines(names)[0] + " See Updates.", problem: true, page: Pages.Updates);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    [RelayCommand]
    private void DismissChanges()
    {
        _host.Settings.DismissedGufoChanges = GufoSurface.Load(SurfacePath)?.Version;
        _host.Save();
        ChangesTitle = "";
    }
}
