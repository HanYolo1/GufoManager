using System.Windows;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>Redesign: Edit group and New group (Start empty / Copy what's running), on the Run page.</summary>
public sealed partial class MainViewModel
{
    private long? EstimateBytes(ServerProfile p) => EstimateFor(p)?.Bytes;

    /// <summary>The setups a group can tick: every installed model's, in the order of the Ready to run list.</summary>
    private List<ServerProfile> AllSetups()
    {
        var runnable = Runnable();
        return runnable.SelectMany(m => Setups.For(_host.Settings, m)).Distinct().ToList();
    }

    /// <summary>The checklist's setups: those, and the group's own whose model isn't downloaded (or is gone), so saving keeps them.</summary>
    private List<ServerProfile> SetupsToTick(IEnumerable<string> included) =>
        AllSetups().Union(included.Select(_host.Settings.FindServer).OfType<ServerProfile>()).ToList();

    private GroupEditWindow EditWindow(string heading, string save, string name, ISet<string> included, ModelGroup? editing) =>
        new(heading, save, name, SetupsToTick(included), included, EstimateBytes, _memory?.Total ?? _host.Settings.GpuTotalBytes,
            _host.Settings.Groups.Where(p => p != editing).ToList(), (editing?.Rules ?? _host.Settings.NewGroupRules).Copy()) { Owner = Application.Current?.MainWindow };

    [RelayCommand]
    private void EditGroup(object? arg)
    {
        if (ChipFor(arg)?.Group is not { } p) return;
        var w = EditWindow($"Edit {p.Name}", "Save", p.Name, p.Models.ToHashSet(), p);
        if (w.ShowDialog() != true) return;
        EditGroupCore(p, w.GroupName, w.Included.ToList(), "", w.Rules);
        KeepForNewGroups(w);
    }

    /// <summary>The edit itself, with Activity (<paramref name="how"/>: who, for MCP) and Undo.</summary>
    private void EditGroupCore(ModelGroup p, string name, List<string> models, string how, GroupRules? rules = null)
    {
        var before = (p.Name, Models: p.Models.ToList(), p.Rules);
        if (rules is not null && !rules.Same(p.Rules)) p.Rules = rules;
        p.Name = name;
        p.Models = models;
        _host.Save(); _chipsKey = ""; RefreshGroupChips();
        _host.Activity.Record($"Edited the group {p.Name}{how}: {Describe(p)}" + (p.Rules != before.Rules ? $"; {p.Rules.Describe()}" : ""));
        UndoBar.Instance.Offer($"Saved \"{p.Name}\".", () =>
        {
            p.Name = before.Name; p.Models = before.Models; p.Rules = before.Rules;
            _host.Save(); _chipsKey = ""; RefreshGroupChips();
            _host.Activity.Record($"Undid editing the group {p.Name}");
        });
    }

    /// <summary>New group > Help me pick: uses, a suggested model each, a name; Create only saves it.</summary>
    [RelayCommand]
    private void HelpMePick()
    {
        var w = Builder(_memory?.Total ?? _host.Settings.GpuTotalBytes, null);
        if (w.ShowDialog() != true) { ShowKindAsked(w); return; }
        var setups = w.Picked.Select(m => Setups.For(_host.Settings, m).FirstOrDefault()).OfType<ServerProfile>().Select(p => p.Id).Distinct().ToList();
        AddGroup(w.GroupName, setups);
    }

    /// <summary>"Get one..." closed the window: the Models page with that type.</summary>
    private void ShowKindAsked(GroupBuilderWindow w)
    {
        if (w.GetKind is { } kind) { SelectedTab = Pages.Models; Models.View = ModelsView.Catalog; Models.ShowKind(kind); }
    }

    /// <summary>The window of Help me pick and, with <paramref name="starter"/>, of a starter group.</summary>
    private GroupBuilderWindow Builder(long total, StarterOptions? starter)
    {
        var s = _host.Settings;
        long Bytes(RunnableModel m) => Setups.For(s, m).FirstOrDefault() is { } p && EstimateBytes(p) is { } b ? b : m.Bytes;
        long room = _memory is { Total: > 0 } m ? Math.Max(0, m.Total - m.Other) : total;   // what other programs use stays used
        var runs = TextServer.AllBenchmarkRuns();
        return new GroupBuilderWindow(Runnable(), Bytes, total, room, s.Groups.Select(p => p.Name).ToList(), m => Benchmarks.MeasuredText(runs, m.Model),
            m => Benchmarks.QualityScore(runs, m.Model), starter)
        { Owner = Application.Current?.MainWindow };
    }

    /// <summary>New group > Start empty: a name and the checklist, nothing ticked.</summary>
    [RelayCommand]
    private void NewEmptyGroup() => CreateWith("New group", GroupSwitch.UniqueName("New group", _host.Settings.Groups), new HashSet<string>());

    /// <summary>New group > Copy what's running: the checklist with what runs now ticked.</summary>
    [RelayCommand]
    private void NewGroupFromRunning()
    {
        var running = ServersNow(details: false).Where(x => x.Running).Select(x => x.Id).ToHashSet();
        CreateWith("Copy what's running", GroupSwitch.UniqueName("My group", _host.Settings.Groups), running);
    }

    private void CreateWith(string heading, string name, ISet<string> ticked)
    {
        var w = EditWindow(heading, "Create", name, ticked, null);
        if (w.ShowDialog() != true) return;
        AddGroup(w.GroupName, w.Included, rules: w.Rules);
        KeepForNewGroups(w);
    }

    /// <summary>"Use for new groups too" was ticked: new groups start with these rules.</summary>
    private void KeepForNewGroups(GroupEditWindow w)
    {
        if (!w.ForNewGroups || w.Rules.Same(_host.Settings.NewGroupRules)) return;
        _host.Settings.NewGroupRules = w.Rules.Copy();
        _host.Save();
        _host.Activity.Record($"New groups: {w.Rules.Describe()}");
    }

    /// <summary>Adds a made group (never starts anything), with Activity and an Undo.</summary>
    private ModelGroup AddGroup(string name, IEnumerable<string> models, string how = "", GroupRules? rules = null)
    {
        var groups = _host.Settings.Groups;
        var p = new ModelGroup { Id = ModelGroups.NewId(name, groups), Name = name, Models = models.ToList(), Rules = rules ?? _host.Settings.NewGroupRules.Copy() };
        groups.Add(p);
        _host.Save(); _chipsKey = ""; RefreshGroupChips();
        _host.Activity.Record($"Created the group {p.Name}{how}: {Describe(p)}");
        UndoBar.Instance.Offer($"Created \"{p.Name}\". Start it on the Run page.", () =>
        {
            groups.Remove(p);
            if (_host.Settings.StartupGroupId == p.Id) _host.Settings.StartupGroupId = null;
            _host.Save(); _chipsKey = ""; RefreshGroupChips();
            _host.Activity.Record($"Undid creating the group {p.Name}");
        });
        return p;
    }

    private string Describe(ModelGroup p)
    {
        var names = p.Models.Select(id => _host.Settings.FindServer(id)).OfType<ServerProfile>()
            .Select(x => x.Nickname.Length > 0 ? x.Nickname : x.Name).ToList();
        return names.Count == 0 ? "no models yet" : string.Join(", ", names);
    }
}
