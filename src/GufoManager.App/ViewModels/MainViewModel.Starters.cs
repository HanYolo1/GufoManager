using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;
/// <summary>Starter profiles: a ready-made profile for one use, with the servers and downloads it needs.</summary>
public sealed partial class MainViewModel
{
    /// <summary>The starters for the "Starter profiles" menu.</summary>
    public IReadOnlyList<Starter> Starters => StarterProfiles.For(ReachableGpu());

    /// <summary>
    /// The GPU memory a model can use: Gufo's measurement once a server ran, otherwise an estimate from the GPU's own
    /// share and Windows' memory. On a clean PC nothing is measured yet, and a guess must not offer a 24 GB model to a
    /// 32 GB PC.
    /// </summary>
    private long? ReachableGpu() =>
        StarterProfiles.ReachableGpuBytes(_memory is { Total: > 0 } m ? m.Total : _host.Settings.GpuTotalBytes, MemorySplit.ReadDedicated(), MemorySplit.WindowsMemory());


    /// <summary>
    /// The first-run step after finding Gufo and checking the PC: pick a use, which creates its starter profile
    /// (after the usual preview), then Connect apps shows how to point an app at it. Skipping leaves everything as is.
    /// </summary>
    public void PickFirstUse()
    {
        var starters = Starters;
        var choices = starters.Select(s => (s.Name, s.Use + ": " + string.Join(", ", s.Parts.Select(p => p.Model)))).ToList();
        var i = Shell.AskChoice("Get started",
            "What will you use Gufo for first? Gufo Manager sets up the servers for it and downloads the models " +
            "(you see everything before anything is added). The models are Gufo Manager's suggestion; more uses can be added later " +
            "from \"Starter profiles...\" on the Server page.", choices, "Set it up...", "Skip");
        if (i is not { } picked) return;
        int before = _host.Settings.Profiles.Count;
        AddStarter(starters[picked]);
        if (_host.Settings.Profiles.Count > before)
        {
            SelectedTab = Pages.Connect;
            Shell.Info("Once the downloads are done, switch to the profile on the Server page and send a message in its test chat to check it answers. " +
                       "This page, Connect apps, shows the address to give your apps.");
        }
    }

    /// <summary>
    /// Shows what the starter would add, download and reuse; on Yes it adds the servers (stopped), the profile, and
    /// queues the downloads on the Models page. Nothing starts until the user switches to the profile.
    /// </summary>
    [RelayCommand]
    private void AddStarter(Starter? starter)
    {
        if (starter is null) return;
        // The menu's list is bound once; the GPU memory known now decides the text model.
        var reachable = ReachableGpu();
        starter = StarterProfiles.For(reachable).FirstOrDefault(x => x.Name == starter.Name) ?? starter;
        var s = _host.Settings;
        var installed = (InstalledManifest.Load(s.ModelsDir)?.Models.Select(m => m.Id) ?? Enumerable.Empty<string>())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sizes = Models.Rows.ToDictionary(r => r.Model.Id, r => r.Model.DefaultBytes, StringComparer.OrdinalIgnoreCase);
        // Model ids are Gufo Manager's choice; check them against the Gufo installed here before queueing anything.
        var (checkedStarter, notes) = StarterProfiles.Available(starter, Models.Rows.Select(r => (r.Model.Id, r.Model.ServerKind)).ToList(), installed);
        if (checkedStarter.Parts.Count == 0)
        {
            Shell.Info($"This Gufo has none of the models the {starter.Name} starter uses:\n\n" + string.Join("\n", notes), $"Starter profile: {starter.Name}");
            return;
        }
        starter = checkedStarter;
        // 0.62.0: models you have of each kind take the place of downloads; the window lets you swap any of them.
        var options = InstalledOptions();
        Func<ModelOption, bool>? fits = reachable is { } r ? o => o.Bytes == 0 || o.Bytes <= r * 0.85 : null;
        var (servers, swapped) = ProfileBuilder.FromStarter(starter, options, id => sizes.TryGetValue(id, out var b) && b > 0 ? b : null, fits);
        // A server you have with the same model (and context) is ticked rather than added again.
        var tick = new List<ServerProfile>();
        var add = new List<NewServer>();
        foreach (var n in servers)
        {
            var same = s.Servers.FirstOrDefault(x => x.Kind == n.Kind && string.Equals(x.Model, n.Model.Model, StringComparison.OrdinalIgnoreCase)
                                                     && (n.Kind != ServerKind.Llm || x.Context == n.Context));
            if (same is not null) { if (!tick.Contains(same)) tick.Add(same); }
            else add.Add(n);
        }
        var allNotes = swapped.Concat(notes).ToList();
        if (reachable is null)
            allNotes.Add($"The GPU memory isn't known yet (no server has run), so the suggested text model is the smaller {StarterProfiles.SmallText}.");
        OpenProfileEditor($"Starter profile: {starter.Name}",
            $"{starter.Use}. The models are Gufo Manager's suggestion, with yours used where you have one; change any of them before creating it. Afterwards the profile is yours to change.",
            StarterProfiles.UniqueName(starter.Name, s.Profiles), tick, add, allNotes);
    }
}
