using System.Windows;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;
/// <summary>0.62.0: making a profile from the servers and models you have (New profile..., and the starters' preview).</summary>
public sealed partial class MainViewModel
{
    /// <summary>Models you have, by server kind: installed Gufo models and your own (Bring your own model).</summary>
    private List<ModelOption> InstalledOptions()
    {
        var s = _host.Settings;
        var list = new List<ModelOption>();
        var catalog = _host.Servers.Catalog;
        if (InstalledManifest.Load(s.ModelsDir) is { } man)
            foreach (var kind in Enum.GetValues<ServerKind>())
                foreach (var m in man.ServableBy(kind))
                {
                    var name = Display.ModelName(m.Id, catalog?.Models.FirstOrDefault(c => c.Id == m.Id)?.Description);
                    list.Add(new ModelOption(kind, m.Id, name.Equals(m.Id, StringComparison.OrdinalIgnoreCase) ? m.Id : $"{name}  ·  {m.Id}",
                        Bytes: Models.FileBytes(m.Id) ?? 0));
                }
        foreach (var o in s.OwnModels.Where(o => o.Path.Length > 0))
            list.Add(new ModelOption(ServerKind.Llm, o.Path, $"{o.Name}  (your model)", OwnModel: o.Id, Engine: o.Engine, Bytes: Models.FileBytes(o.Path) ?? 0));
        return list;
    }

    /// <summary>Profile tools > New profile...: an empty profile to fill with servers you have or new ones.</summary>
    [RelayCommand]
    private void NewProfile() =>
        OpenProfileEditor("New profile", null, StarterProfiles.UniqueName("New profile", _host.Settings.Profiles), Array.Empty<ServerProfile>(),
            Array.Empty<NewServer>(), Array.Empty<string>());

    /// <summary>Shows the editor; on Create profile adds the new servers (stopped), the profile and any downloads, with an Undo.</summary>
    private void OpenProfileEditor(string heading, string? intro, string name, IReadOnlyCollection<ServerProfile> tick, IReadOnlyList<NewServer> add, IReadOnlyList<string> notes)
    {
        var s = _host.Settings;
        var w = new ProfileEditorWindow(heading, intro, name, s.Servers.ToList(), tick, InstalledOptions(), add, notes,
            s.Profiles.Select(p => p.Name).ToList(), DiskSpace.FreeBytes(s.ModelsDir)) { Owner = Application.Current?.MainWindow };
        if (w.ShowDialog() != true) return;
        var plan = ProfileBuilder.Build(w.ProfileName, w.Included, w.Added, s.Servers, s.Servers.Select(p => p.Port).Concat(OtherServers.Ports),
            ServerManager.PortInUse, s.Profiles);
        s.Servers.AddRange(plan.Added);
        s.Profiles.Add(plan.Profile);
        _host.Save();
        foreach (var id in plan.Downloads)
            Models.Jobs.Enqueue(new GufoJob($"Downloading {id}", ModelParts.InstallArgs(id), id));
        ProfilesChanged();
        var what = string.Join(", ", s.Servers.Where(x => plan.Profile.Servers.Contains(x.Id)).Select(x => x.Name));
        _host.Activity.Record($"Created the profile {plan.Profile.Name}: {what}" +
            (plan.Added.Count > 0 ? $" ({plan.Added.Count} new, stopped)" : "") + (plan.Downloads.Count > 0 ? $"; downloading {string.Join(", ", plan.Downloads)}" : ""));
        UndoBar.Instance.Offer($"Created the \"{plan.Profile.Name}\" profile." + (plan.Downloads.Count > 0 ? " Its downloads run on the Models page." : ""), () =>
        {
            s.Profiles.Remove(plan.Profile);
            // New servers go too, unless they're running or another profile has them since.
            foreach (var a in plan.Added)
                if (!OtherServers.IsRunning(a) && a != TextServer.Profile && !s.Profiles.Any(p => p.Servers.Contains(a.Id))) s.Servers.Remove(a);
            _host.Save();
            ProfilesChanged();
            _host.Activity.Record($"Undid creating the profile {plan.Profile.Name}" + (plan.Downloads.Count > 0 ? " (downloads already queued keep going; cancel them on the Models page)" : ""));
        });
    }

    private void ProfilesChanged()
    {
        OtherServers.Rebuild();
        _chipsKey = "";
        RefreshProfileChips();
        RefreshAddChoices();
    }
}
