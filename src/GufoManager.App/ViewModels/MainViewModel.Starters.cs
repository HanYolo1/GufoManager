using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;
/// <summary>Starter profiles: a ready-made profile for one use, with the servers and downloads it needs.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Qwen4 35B-A3B Q4 needs about this much GPU memory; below it the starters use the smaller text model.</summary>
    private const long BigTextGpuBytes = 24L << 30;

    /// <summary>The starters for the "Starter profiles" menu.</summary>
    public IReadOnlyList<Starter> Starters => StarterProfiles.All(BigTextFits());

    private bool BigTextFits() => _memory is not { Total: > 0 } m || m.Total >= BigTextGpuBytes;

    /// <summary>
    /// Shows what the starter would add, download and reuse; on Yes it adds the servers (stopped), the profile, and
    /// queues the downloads on the Models page. Nothing starts until the user switches to the profile.
    /// </summary>
    [RelayCommand]
    private void AddStarter(Starter? starter)
    {
        if (starter is null) return;
        // The menu's list is bound once; the GPU memory known now decides the text model.
        starter = StarterProfiles.All(BigTextFits()).FirstOrDefault(x => x.Name == starter.Name) ?? starter;
        var s = _host.Settings;
        var installed = (InstalledManifest.Load(s.ModelsDir)?.Models.Select(m => m.Id) ?? Enumerable.Empty<string>())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sizes = Models.Rows.ToDictionary(r => r.Model.Id, r => r.Model.DefaultBytes, StringComparer.OrdinalIgnoreCase);
        long? free = null;
        try { free = new DriveInfo(Path.GetFullPath(s.ModelsDir)).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { }
        var plan = StarterProfiles.Plan(starter, s.Servers, installed, id => sizes.TryGetValue(id, out var b) && b > 0 ? b : null,
            s.Servers.Select(p => p.Port).Concat(OtherServers.Ports), ServerManager.PortInUse, free, s.Profiles);
        var text = StarterProfiles.Preview(plan);
        if (!BigTextFits()) text += $"\n\nThis GPU has less than {MemoryPlan.Gb(BigTextGpuBytes)}, so the text model is the smaller {StarterProfiles.SmallText}.";
        if (!Shell.Confirm(text, $"Starter profile: {starter.Name}")) return;
        s.Servers.AddRange(plan.Added);
        s.Profiles.Add(plan.Profile);
        _host.Save();
        foreach (var id in plan.Downloads)
            Models.Jobs.Enqueue(new GufoJob($"Downloading {id}", ModelParts.InstallArgs(id), id));
        OtherServers.Rebuild();
        _chipsKey = "";
        RefreshProfileChips();
        RefreshAddChoices();
        if (plan.Downloads.Count > 0)
            Shell.Info($"The \"{plan.Profile.Name}\" profile is ready. Its downloads run on the Models page; switch to the profile once they're done.");
    }
}
