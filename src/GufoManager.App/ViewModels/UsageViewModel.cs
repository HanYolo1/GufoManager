using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>One row of the usage table, formatted.</summary>
public sealed record UsageLine(string Client, string Server, string Requests, string PromptTokens, string GeneratedTokens, string Tip);

/// <summary>The Usage page: requests and tokens per program over a period.</summary>
public sealed partial class UsageViewModel : ObservableObject
{
    private readonly AppHost _host;

    public UsageViewModel(AppHost host)
    {
        _host = host;
        Refresh();
    }

    public IReadOnlyList<string> Periods { get; } = new[] { "Today", "Last 7 days", "Last 30 days", "Last 90 days" };
    [ObservableProperty] private int _periodIndex = 1;
    partial void OnPeriodIndexChanged(int value) => Refresh();

    public ObservableCollection<UsageLine> Lines { get; } = new();
    [ObservableProperty] private string _totalText = "";
    public bool HasLines => Lines.Count > 0;

    private DateTime From => DateTime.Today.AddDays(-(PeriodIndex switch { 0 => 0, 1 => 6, 2 => 29, _ => 89 }));

    public void Refresh()
    {
        RefreshWeek();
        var totals = _host.UsageBook.Totals(From);
        Lines.Clear();
        foreach (var t in totals)
            Lines.Add(new UsageLine(AppNames.Display(t.Client), t.Server, t.Requests.ToString("N0", CultureInfo.CurrentCulture), Tokens(t.PromptTokens), Tokens(t.GeneratedTokens), TipFor(t.Client)));
        TotalText = totals.Count == 0 ? "" :
            // 0.59.2: names the period, so it isn't read against "Your week", which counts Monday to Sunday.
            $"{Periods[PeriodIndex]}, in all: {totals.Sum(t => t.Requests):N0} requests, {Tokens(totals.Sum(t => t.PromptTokens))} prompt tokens, {Tokens(totals.Sum(t => t.GeneratedTokens))} generated.";
        OnPropertyChanged(nameof(HasLines));
    }

    private static string Tokens(long n) => n >= 10_000_000 ? $"{n / 1e6:N0}M" : n >= 100_000 ? $"{n / 1e3:N0}k" : n.ToString("N0", CultureInfo.CurrentCulture);

    private static string TipFor(string client) => client switch
    {
        UsageTracker.Shared => "Two or more programs were connected while these requests ran, so they can't be told apart",
        UsageTracker.NotSeen => "These requests came and went between two checks (every 2 seconds) with no program connected before or after",
        UsageTracker.Self => "Gufo Manager's own requests: the test chat and speed measurements",
        _ => "",
    };

    [RelayCommand]
    private void Clear()
    {
        if (!UndoBar.Instance.Proceed("Clear the counted requests and tokens for every program?\n\nCounting goes on from now.", "Clear usage")) return;
        var before = _host.UsageBook.Rows.ToList();
        _host.UsageBook.Clear();
        _host.UsageBook.Save(DateTime.Now);
        Refresh();
        UndoBar.Instance.Offer("Cleared the usage counts.", () => { _host.UsageBook.Restore(before); _host.UsageBook.Save(DateTime.Now); Refresh(); });
    }
}
