using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.App.Services;
using GufoManager.Core.Servers;

namespace GufoManager.App.ViewModels;

/// <summary>Redesign: a choice in Connect apps' "Model for apps" list ("Automatic" has no setup).</summary>
public sealed record MainChoice(ServerProfile? Setup, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Redesign: the "main" model, the one Connect apps, the tray and the sidebar's foot show: the setup the user pinned,
/// else the active group's chat model, else the first chat model running, else the first chat setup.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>The main model's setup, as a server view model (the text server's or one made for it).</summary>
    public ServerViewModel Main => MainSetup() is { } p && p != TextServer.Profile ? ExtraServer(p) : TextServer;

    private ServerProfile? MainSetup()
    {
        var s = _host.Settings;
        bool chat(ServerProfile p) => p.Kind == ServerKind.Llm && p.Model.Length > 0;
        if (s.MainSetupId is { } pin && s.FindServer(pin) is { } pinned && chat(pinned)) return pinned;
        var now = ServersNow(details: false);
        var active = s.Groups.OrderByDescending(g => g.Id == s.LastGroupId).FirstOrDefault(p => p.Models.Count > 0 && ModelGroups.State(p, now) == GroupState.Running);
        if (active?.Models.Select(s.FindServer).OfType<ServerProfile>().FirstOrDefault(chat) is { } fromProfile) return fromProfile;
        var running = now.Where(x => x.Running).Select(x => s.FindServer(x.Id)).OfType<ServerProfile>().FirstOrDefault(chat);
        return running ?? s.Servers.FirstOrDefault(chat);
    }

    private ServerViewModel? _lastMain;

    /// <summary>On each poll: notices a new main model and keeps its state current.</summary>
    private async Task UpdateMainAsync(IReadOnlyList<Core.Gufo.GufoProcess> procs)
    {
        var main = Main;
        if (main != TextServer && main != SelectedServer) main.ApplyStatus(await _host.Servers.GetStatusAsync(main.Profile, procs));
        if (main == _lastMain) return;
        _lastMain = main;
        OnPropertyChanged(nameof(Main));
        RefreshMainChoices();
    }

    public System.Collections.ObjectModel.ObservableCollection<MainChoice> MainChoices { get; } = new();
    private bool _settingMain;
    [ObservableProperty] private MainChoice? _mainChoice;

    private void RefreshMainChoices()
    {
        var s = _host.Settings;
        var auto = MainSetupWithoutPin();
        var want = new List<MainChoice> { new(null, auto is null ? "Automatic" : $"Automatic (now {Name(auto)})") };
        want.AddRange(s.Servers.Where(p => p.Kind == ServerKind.Llm && p.Model.Length > 0).Select(p => new MainChoice(p, Name(p))));
        if (!want.Select(c => c.Label).SequenceEqual(MainChoices.Select(c => c.Label)))
        {
            MainChoices.Clear();
            foreach (var c in want) MainChoices.Add(c);
        }
        _settingMain = true;
        try { MainChoice = MainChoices.FirstOrDefault(c => c.Setup?.Id == s.MainSetupId && s.MainSetupId is not null) ?? MainChoices[0]; }
        finally { _settingMain = false; }
        static string Name(ServerProfile p) => p.DisplayName;
    }

    private ServerProfile? MainSetupWithoutPin()
    {
        var s = _host.Settings;
        var pin = s.MainSetupId;
        s.MainSetupId = null;
        try { return MainSetup(); }
        finally { s.MainSetupId = pin; }
    }

    partial void OnMainChoiceChanged(MainChoice? value)
    {
        if (_settingMain || value is null) return;
        var s = _host.Settings;
        var before = s.MainSetupId;
        s.MainSetupId = value.Setup?.Id;
        if (before == s.MainSetupId) return;
        _host.Save();
        _host.Activity.Record(value.Setup is null ? "Model for apps: automatic (the active group's chat model)" : $"Model for apps: {value.Label}");
        _lastMain = null;
        OnPropertyChanged(nameof(Main));
        RefreshMainChoices();
        UndoBar.Instance.Offer($"Apps now use {(value.Setup is null ? "the active group's chat model" : value.Label)}.", () =>
        {
            s.MainSetupId = before; _host.Save(); _lastMain = null; OnPropertyChanged(nameof(Main)); RefreshMainChoices();
        });
    }
}
