using System.Windows;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>Redesign: Edit profile and New profile (Start empty / Copy what's running), on the Profiles page.</summary>
public sealed partial class MainViewModel
{
    private long? EstimateBytes(ServerProfile p) =>
        MemoryPlan.Estimate(p.Model, _host.Settings.MeasuredGpuBytes, Models.FileBytes(p.Model), Models.Streams(p.Model))?.Bytes;

    /// <summary>The setups a profile can tick: every installed model's, in the order of the Ready to run list.</summary>
    private List<ServerProfile> AllSetups()
    {
        var runnable = Runnable();
        return runnable.SelectMany(m => Setups.For(_host.Settings, m)).Distinct().ToList();
    }

    private ProfileEditWindow EditWindow(string heading, string save, string name, ISet<string> included, IReadOnlyDictionary<string, int> context, TaskProfile? editing) =>
        new(heading, save, name, AllSetups(), included, context, EstimateBytes, _memory?.Total ?? _host.Settings.GpuTotalBytes,
            _host.Settings.Profiles.Where(p => p != editing).Select(p => p.Name).ToList()) { Owner = Application.Current?.MainWindow };

    [RelayCommand]
    private void EditProfile(object? arg)
    {
        if (ChipFor(arg)?.Profile is not { } p) return;
        var w = EditWindow($"Edit {p.Name}", "Save", p.Name, p.Servers.ToHashSet(), p.Context, p);
        if (w.ShowDialog() != true) return;
        EditProfileCore(p, w.ProfileName, w.Included.ToList(), w.Contexts, "");
    }

    /// <summary>The edit itself, with Activity (<paramref name="how"/>: who, for MCP) and Undo.</summary>
    private void EditProfileCore(TaskProfile p, string name, List<string> servers, Dictionary<string, int> context, string how)
    {
        var before = (p.Name, Servers: p.Servers.ToList(), Context: new Dictionary<string, int>(p.Context));
        p.Name = name;
        p.Servers = servers;
        p.Context = context;
        _host.Save(); _chipsKey = ""; RefreshProfileChips();
        _host.Activity.Record($"Edited the profile {p.Name}{how}: {Describe(p)}");
        UndoBar.Instance.Offer($"Saved \"{p.Name}\".", () =>
        {
            p.Name = before.Name; p.Servers = before.Servers; p.Context = before.Context;
            _host.Save(); _chipsKey = ""; RefreshProfileChips();
            _host.Activity.Record($"Undid editing the profile {p.Name}");
        });
    }

    /// <summary>New profile > Help me pick: uses, a suggested model each, a name; Create only saves it.</summary>
    [RelayCommand]
    private void HelpMePick()
    {
        var s = _host.Settings;
        long total = _memory?.Total ?? s.GpuTotalBytes;
        long Bytes(RunnableModel m) => Setups.For(s, m).FirstOrDefault() is { } p && EstimateBytes(p) is { } b ? b : m.Bytes;
        long room = _memory is { Total: > 0 } m ? Math.Max(0, m.Total - m.Other) : total;   // what other programs use stays used
        var runs = TextServer.AllBenchmarkRuns();
        var w = new ProfileBuilderWindow(Runnable(), Bytes, total, room, s.Profiles.Select(p => p.Name).ToList(), m => Benchmarks.MeasuredText(runs, m.Model),
            m => Benchmarks.QualityScore(runs, m.Model))
        { Owner = Application.Current?.MainWindow };
        if (w.ShowDialog() != true)
        {
            if (w.GetKind is { } kind) { SelectedTab = Pages.Models; Models.ShowKind(kind); }
            return;
        }
        var setups = w.Picked.Select(m => Setups.For(s, m).FirstOrDefault()).OfType<ServerProfile>().Select(p => p.Id).Distinct().ToList();
        AddProfile(w.ProfileName, setups, new Dictionary<string, int>(), w.Uses.Select(u => u.ToString()));
    }

    /// <summary>New profile > Start empty: a name and the checklist, nothing ticked.</summary>
    [RelayCommand]
    private void NewEmptyProfile() => CreateWith("New profile", ProfileSwitch.UniqueName("New profile", _host.Settings.Profiles), new HashSet<string>(), "empty");

    /// <summary>New profile > Copy what's running: the checklist with what runs now ticked.</summary>
    [RelayCommand]
    private void NewProfileFromRunning()
    {
        var running = ServersNow(details: false).Where(x => x.Running).Select(x => x.Id).ToHashSet();
        CreateWith("Copy what's running", ProfileSwitch.UniqueName("My profile", _host.Settings.Profiles), running, "copy");
    }

    private void CreateWith(string heading, string name, ISet<string> ticked, string how, IReadOnlyDictionary<string, int>? context = null)
    {
        var w = EditWindow(heading, "Create", name, ticked, context ?? new Dictionary<string, int>(), null);
        if (w.ShowDialog() != true) return;
        AddProfile(w.ProfileName, w.Included, w.Contexts, new[] { how });
    }

    /// <summary>Adds a made profile (never starts anything), with Activity and an Undo.</summary>
    private TaskProfile AddProfile(string name, IEnumerable<string> setups, Dictionary<string, int> context, IEnumerable<string> uses, string how = "")
    {
        var profiles = _host.Settings.Profiles;
        var p = new TaskProfile { Id = ProfileSwitch.NewId(name, profiles), Name = name, Servers = setups.ToList(), Context = context, Uses = uses.ToList() };
        profiles.Add(p);
        _host.Save(); _chipsKey = ""; RefreshProfileChips();
        _host.Activity.Record($"Created the profile {p.Name}{how}: {Describe(p)}");
        UndoBar.Instance.Offer($"Created \"{p.Name}\". Switch to it on the Server page or here.", () =>
        {
            profiles.Remove(p);
            if (_host.Settings.StartupProfileId == p.Id) _host.Settings.StartupProfileId = null;
            _host.Save(); _chipsKey = ""; RefreshProfileChips();
            _host.Activity.Record($"Undid creating the profile {p.Name}");
        });
        return p;
    }

    private string Describe(TaskProfile p)
    {
        var names = p.Servers.Select(id => _host.Settings.FindServer(id)).OfType<ServerProfile>()
            .Select(x => (x.Nickname.Length > 0 ? x.Nickname : x.Name) + (p.Context.TryGetValue(x.Id, out var c) && c > 0 ? $" ({Display.ContextShort(c)} context)" : "")).ToList();
        return names.Count == 0 ? "runs nothing" : string.Join(", ", names);
    }
}
