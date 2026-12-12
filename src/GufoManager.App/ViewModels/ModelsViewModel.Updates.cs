using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.Core.Gufo;
using GufoManager.Core.Models;
using GufoManager.Core.Servers;

namespace GufoManager.App.ViewModels;

/// <summary>
/// 0.29.0: newer files for installed models, and Gufo's own builds of experimental models, made hard to miss: a count
/// on the Models item in the navigation, one notification for each, and a note on the cards of the servers that use them.
/// </summary>
public sealed partial class ModelsViewModel
{
    /// <summary>The count on the Models navigation item ("" for none).</summary>
    [ObservableProperty] private string _navBadge = "";
    /// <summary>What the count is, for its tooltip and screen readers.</summary>
    [ObservableProperty] private string _navBadgeTip = "";

    /// <summary>Experimental models on disk that Gufo's catalog now has its own build of.</summary>
    private List<ExperimentalModel> SupersededOnDisk(ModelCatalog? cat) =>
        ExperimentalModels.All.Where(x => x.OfficialIn(cat) is not null && ExperimentalModels.State(x, GgufDir) != ExperimentalState.NotDownloaded).ToList();

    /// <summary>Sets the count and notifies once for each update (and each official build) not announced before.</summary>
    private void Announce(IReadOnlyList<ModelUpdate> updates, ModelCatalog cat)
    {
        var superseded = SupersededOnDisk(cat);
        int n = updates.Count + superseded.Count;
        NavBadge = n == 0 ? "" : n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        NavBadgeTip = string.Join("; ", new[]
        {
            updates.Count == 0 ? "" : $"{updates.Count} installed model{(updates.Count == 1 ? " has" : "s have")} newer files from Gufo",
            superseded.Count == 0 ? "" : $"Gufo now has its own build of {superseded.Count} experimental model{(superseded.Count == 1 ? "" : "s")}",
        }.Where(s => s.Length > 0));

        var seen = _host.Settings.AnnouncedModelNotes;
        var current = new HashSet<string>(StringComparer.Ordinal);
        bool changed = false;
        foreach (var u in updates)
        {
            current.Add(u.Key);
            if (seen.Contains(u.Key)) continue;
            seen.Add(u.Key); changed = true;
            _host.RaiseNotify("Newer model files from Gufo", $"{u.Id}: {u.What}. Update it on the Models page.", page: Pages.Models);
        }
        foreach (var x in superseded)
        {
            var key = "official|" + x.Id + "|" + x.SupersededBy;
            current.Add(key);
            if (seen.Contains(key)) continue;
            seen.Add(key); changed = true;
            _host.RaiseNotify("Gufo has its own build", $"Gufo's catalog now has {x.SupersededBy}, its own build of {x.Name} (experimental). See the Models page.", page: Pages.Models);
        }
        // Forget what's no longer pending, so the list stays short and a later update is announced again.
        if (seen.RemoveAll(k => !current.Contains(k)) > 0) changed = true;
        if (changed) _host.Save();
    }

    /// <summary>A server card's note was pressed: show the model, and for newer files, offer Update.</summary>
    public void ActOn(ModelNotice notice)
    {
        if (notice.IsUpdate)
        {
            View = ModelsView.Installed;
            if (InstalledRows.FirstOrDefault(r => r.Id == notice.ModelId) is { } row && UpdateModelCommand.CanExecute(row)) UpdateModelCommand.Execute(row);
            return;
        }
        if (Rows.FirstOrDefault(r => r.Id == notice.ModelId) is { Installed: true }) { View = ModelsView.Installed; return; }
        View = ModelsView.Catalog;
        Search = notice.ModelId;
    }
}

/// <summary>A server type to pick for a model type Gufo Manager doesn't know (0.30.0).</summary>
public sealed record KindChoice(GufoManager.Core.Servers.ServerKind Kind)
{
    public string Name => GufoManager.Core.Servers.ServerKinds.DisplayName(Kind);
    public override string ToString() => Name;
    public static IReadOnlyList<KindChoice> All { get; } =
        Enum.GetValues<GufoManager.Core.Servers.ServerKind>().Select(k => new KindChoice(k)).ToList();
}

public sealed partial class ModelsViewModel
{
    /// <summary>Notes the Gufo version each model type this version doesn't know first came with (0.30.0).</summary>
    private async Task NoteNewKindsAsync(ModelCatalog cat)
    {
        var fresh = cat.Models.Select(m => m.Extension).Where(e => ModelKinds.IsNew(e) && !_host.Settings.NewKindsSeen.ContainsKey(e))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (fresh.Count == 0) return;
        var v = (await _host.Cli.GetVersionAsync())?.Version;
        if (v is null) return;
        foreach (var e in fresh) _host.Settings.NewKindsSeen[e] = v;
        _host.Save();
    }

    /// <summary>The server type picked for a model type Gufo Manager doesn't know: kept, and the lists redone.</summary>
    private void PickKind(ModelRowViewModel row, GufoManager.Core.Servers.ServerKind kind)
    {
        _host.Settings.ExtensionKinds[row.Model.Extension] = kind.Subcommand();
        _host.ApplyExtensionKinds();
        _host.Save();
        CatalogChanged?.Invoke();
        _ = RefreshAsync();
    }

    /// <summary>Forgets the server type picked for a model type, so it can be picked again.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private async Task ForgetKind(ModelRowViewModel? row)
    {
        if (row is null || !_host.Settings.ExtensionKinds.Remove(row.Model.Extension)) return;
        _host.ApplyExtensionKinds();
        _host.Save();
        CatalogChanged?.Invoke();
        await RefreshAsync();
    }
}
