using System.Collections.ObjectModel;
using GufoManager.Core.Models;
using GufoManager.Core.Servers;

namespace GufoManager.App.ViewModels;

/// <summary>A model in the library, whatever runs it.</summary>
public interface ILibraryRow
{
    string LibraryName { get; }
    string LibraryKind { get; }
    long LibraryBytes { get; }
}

/// <summary>One library: Gufo's installed models and the user's own, with what runs each, its measured speed and its groups.</summary>
public sealed partial class ModelsViewModel
{
    public ObservableCollection<ILibraryRow> LibraryRows { get; } = new();

    /// <summary>Set by the main view model: reads the measured runs once, and says what each model measured.</summary>
    public Func<Func<string, string>>? MeasuredHere { get; set; }

    private void FillLibrary()
    {
        var measured = MeasuredHere?.Invoke() ?? (_ => "");
        foreach (var r in InstalledRows) r.Measured = measured(r.Id);
        foreach (var r in OwnRows)
        {
            r.Measured = measured(r.Model.Path);
            r.Unused = Setups.UnusedText(Setups.LastUsed(_host.Settings, r.Model.Path), DateTime.Now);
        }
        // A file of an installed model that was also added by hand is that model: shown once.
        var own = OwnRows.Where(r => !InstalledRows.Any(i => OwnModels.Inside(r.Model.Path, Path.Combine(_host.Settings.ModelsDir, i.Id))));
        var all = InstalledRows.Cast<ILibraryRow>().Concat(own);   // the installed ones are sorted already
        all = InstalledSort switch
        {
            "Name" => all.OrderBy(r => r.LibraryName, StringComparer.CurrentCultureIgnoreCase),
            "Size, largest first" => all.OrderByDescending(r => r.LibraryBytes).ThenBy(r => r.LibraryName),
            "Type" => all.OrderBy(r => r.LibraryKind).ThenBy(r => r.LibraryName, StringComparer.CurrentCultureIgnoreCase),
            _ => all,
        };
        LibraryRows.Clear();
        foreach (var r in all) LibraryRows.Add(r);
        OnPropertyChanged(nameof(InstalledTitle));
    }
}
