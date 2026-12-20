using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;

namespace GufoManager.App.ViewModels;

/// <summary>One program on the Connect apps page: which server it uses and since when, or when it was last seen.</summary>
public sealed record AppLine(string Program, string Server, string Detail);

/// <summary>"Connected now" and "Seen earlier today" on the Connect apps page.</summary>
public sealed partial class ConnectedAppsViewModel : ObservableObject
{
    private readonly AppHost _host;

    public ConnectedAppsViewModel(AppHost host) => _host = host;

    public ObservableCollection<AppLine> Now { get; } = new();
    public ObservableCollection<AppLine> Recent { get; } = new();
    public bool HasNow => Now.Count > 0;
    public bool HasRecent => Recent.Count > 0;
    /// <summary>For the setup guides: VS Code or Hermes has a connection open now.</summary>
    [ObservableProperty] private bool _vsCodeConnected;
    [ObservableProperty] private bool _hermesConnected;

    /// <summary>Rebuilds the lists (called every couple of seconds while the page is open, and when it opens).</summary>
    public void Refresh()
    {
        var now = DateTime.Now;
        var seen = _host.Apps.List(now);
        var today = _host.UsageBook.Totals(DateTime.Today)
            .GroupBy(t => t.Client, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(t => t.Requests), StringComparer.OrdinalIgnoreCase);
        string Requests(string program) => today.TryGetValue(program, out var n) && n > 0 ? $" · {n:N0} request{(n == 1 ? "" : "s")} today" : "";

        var nowLines = seen.Where(s => s.Now).Select(s => new AppLine(s.Program, ServerOf(s.Port),
            $"{s.Connections} connection{(s.Connections == 1 ? "" : "s")} · since {s.Since:HH:mm}" + Requests(s.Program))).ToList();
        var recentLines = seen.Where(s => !s.Now).Select(s => new AppLine(s.Program, ServerOf(s.Port),
            $"last seen {s.LastSeen:HH:mm}" + Requests(s.Program))).ToList();
        Replace(Now, nowLines);
        Replace(Recent, recentLines);
        OnPropertyChanged(nameof(HasNow));
        OnPropertyChanged(nameof(HasRecent));
        VsCodeConnected = seen.Any(s => s.Now && AppConnections.GuideOf(s.Program) == "vscode");
        HermesConnected = seen.Any(s => s.Now && AppConnections.GuideOf(s.Program) == "hermes");
    }

    /// <summary>0.65.0: empties "Seen earlier today" (kept in memory only; the Usage page's counts stay); written to Activity.</summary>
    [RelayCommand]
    private void ClearSeen()
    {
        _host.Apps.ForgetEarlier();
        Refresh();
        _host.Activity.Record("Connect apps: \"Seen earlier today\" cleared");
    }

    private string ServerOf(int port) =>
        _host.Settings.Servers.FirstOrDefault(p => p.Port == port) is { } p ? $"{p.Name} (port {port})" : $"Server on port {port}";

    // Only touch the list when it changed, so the page doesn't flicker every 2 seconds.
    private static void Replace(ObservableCollection<AppLine> list, IReadOnlyList<AppLine> lines)
    {
        if (list.SequenceEqual(lines)) return;
        list.Clear();
        foreach (var l in lines) list.Add(l);
    }
}
