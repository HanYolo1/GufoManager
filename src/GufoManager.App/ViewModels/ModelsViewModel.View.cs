using CommunityToolkit.Mvvm.ComponentModel;

namespace GufoManager.App.ViewModels;

/// <summary>Which view of the Models page shows. Experimental is "Bring your own model" (its name since 0.41.0).</summary>
public enum ModelsView { Installed, Catalog, Experimental }

public sealed partial class ModelsViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowInstalled), nameof(ShowCatalog), nameof(ShowOwn))]
    private ModelsView _view = ModelsView.Installed;
    partial void OnViewChanged(ModelsView value)
    {
        _viewChosen = true;
        if (value == ModelsView.Experimental) _ = RefreshOwnAsync();
    }

    /// <summary>The views' radio buttons: setting one to true shows it (an unticked one is ignored).</summary>
    public bool ShowInstalled { get => View == ModelsView.Installed; set { if (value) View = ModelsView.Installed; } }
    public bool ShowCatalog { get => View == ModelsView.Catalog; set { if (value) View = ModelsView.Catalog; } }

    public string GgufDir => _host.Settings.GgufDir;
}
