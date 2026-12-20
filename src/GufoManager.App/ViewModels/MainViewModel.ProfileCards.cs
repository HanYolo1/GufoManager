using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>Redesign: a profile on the Profiles page: what it runs, the memory that takes, and whether it's the active one.</summary>
public sealed record ProfileCard(TaskProfile Profile, ProfileChip Chip, string Name, bool IsActive, bool IsStartup, string ModelsText,
    string MemoryText, bool Fits, bool CanMoveUp, bool CanMoveDown)
{
    public string SwitchName => $"Switch to {Name}";
    public string EditName => $"Edit {Name}";
    public string MoreName => $"More for {Name}";
    public bool HasMemory => MemoryText.Length > 0;
    public override string ToString() => Name;
}

public sealed partial class MainViewModel
{
    /// <summary>Redesign: the Profiles page's cards, in the user's order.</summary>
    public ObservableCollection<ProfileCard> ProfileCards { get; } = new();
    public bool NoProfiles => ProfileCards.Count == 0;

    /// <summary>Redesign: the Server page's picker: the profiles, with the active one (if any) picked.</summary>
    public ObservableCollection<ProfileChip> ProfilePicks => ProfileChips;
    private bool _settingPick;
    [ObservableProperty] private ProfileChip? _pickedProfile;
    partial void OnPickedProfileChanged(ProfileChip? value)
    {
        if (_settingPick || value is null || value.IsActive) return;
        _ = PickAsync(value);
    }
    private async Task PickAsync(ProfileChip chip)
    {
        await SwitchProfile(chip);
        _chipsKey = ""; RefreshProfileChips();   // shows the active one again (or none) when the switch was declined
    }

    /// <summary>"No profile" for the picker's placeholder.</summary>
    public string PickerHint => ProfileChips.Count == 0 ? "No profiles yet" : ProfileChips.Any(c => c.IsActive) ? "" : "None";

    private ProfileChip? ChipFor(object? arg) => arg switch
    {
        ProfileChip c => c,
        ProfileCard card => card.Chip,
        _ => null,
    };

    private void RefreshProfileCards(List<ServerNow> now)
    {
        var s = _host.Settings;
        var profiles = s.Profiles;
        var cards = new List<ProfileCard>();
        var rate = LoadRate();
        for (int i = 0; i < profiles.Count; i++)
        {
            var p = profiles[i];
            var chip = ProfileChips.FirstOrDefault(c => c.Profile == p) ?? new ProfileChip(p, p.Name, false, "");
            var setups = p.Servers.Select(id => s.FindServer(id)).OfType<ServerProfile>().ToList();
            var models = setups.Count == 0 ? "Runs nothing (switching to it stops everything)"
                : string.Join(", ", setups.Select(x => x.DisplayName));
            long bytes = 0; bool known = setups.Count > 0;
            foreach (var x in setups)
            {
                if (MemoryPlan.Estimate(x.Model, s.MeasuredGpuBytes, Models.FileBytes(x.Model), Models.Streams(x.Model)) is { } e) bytes += e.Bytes;
                else known = false;
            }
            long total = _memory?.Total ?? 0;
            string mem = bytes == 0 ? "" : total > 0 ? $"{(known ? "" : "at least ")}{MemoryPlan.Gb(bytes)} of {MemoryPlan.Gb(total)} GPU memory" : $"about {MemoryPlan.Gb(bytes)}";
            // Ideas: setups that never ran here get an estimate from the ones that did ("roughly")
            var (secs, estimated) = LoadTimes.Sum(setups.Select(x => (Models.FileBytes(x.Model) ?? 0, x.LoadSeconds)), rate);
            if (secs > 0) mem = string.Join("  ·  ", new[] { mem, LoadTimes.Text(secs, estimated) }.Where(x => x.Length > 0));
            bool fits = total == 0 || bytes <= total * (_memory?.WarnFraction ?? 1);
            cards.Add(new ProfileCard(p, chip, p.Name, chip.IsActive, s.StartupProfileId == p.Id, models, mem, fits, i > 0, i < profiles.Count - 1));
        }
        ProfileCards.Clear();
        foreach (var c in cards) ProfileCards.Add(c);
        OnPropertyChanged(nameof(NoProfiles));
        OnPropertyChanged(nameof(StartupChoices));
        OnPropertyChanged(nameof(StartupPick));
        _settingPick = true;
        try { PickedProfile = ProfileChips.FirstOrDefault(c => c.IsActive); }
        finally { _settingPick = false; }
        OnPropertyChanged(nameof(PickerHint));
    }


    [RelayCommand]
    private void DuplicateProfile(object? arg)
    {
        if (ChipFor(arg)?.Profile is not { } p) return;
        var profiles = _host.Settings.Profiles;
        var copy = new TaskProfile
        {
            Name = ProfileSwitch.UniqueName(p.Name + " copy", profiles),
            Servers = p.Servers.ToList(),
            Context = new(p.Context),
            Uses = p.Uses.ToList(),
        };
        copy.Id = ProfileSwitch.NewId(copy.Name, profiles);
        profiles.Insert(profiles.IndexOf(p) + 1, copy);
        _host.Save(); _chipsKey = ""; RefreshProfileChips();
        _host.Activity.Record($"Duplicated the profile {p.Name} as {copy.Name}");
        UndoBar.Instance.Offer($"Made \"{copy.Name}\".", () =>
        {
            profiles.Remove(copy);
            _host.Save(); _chipsKey = ""; RefreshProfileChips();
            _host.Activity.Record($"Undid duplicating the profile {p.Name}");
        });
    }

    /// <summary>A profile card's menu: the profile and its setups as a file (no keys, addresses, ports or folders).</summary>
    [RelayCommand]
    private void ExportProfile(object? arg)
    {
        if (ChipFor(arg)?.Profile is not { } p) return;
        var safe = new string(p.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c).ToArray());
        if (Shell.PickSaveFile("Export profile", $"Gufo Manager profile|*{ProfileFiles.Extension}", safe + ProfileFiles.Extension, null) is not { } file) return;
        try
        {
            File.WriteAllText(file, ProfileFiles.Export(p, _host.Settings));
            _host.Activity.Record($"Exported the profile {p.Name} to {file}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error($"Couldn't save the profile: {e.Message}"); }
    }

    /// <summary>Profiles page: a profile file. Setups are made only for models installed here; nothing starts.</summary>
    [RelayCommand]
    private void ImportProfile()
    {
        if (Shell.PickFile("Import a profile", $"Gufo Manager profile|*{ProfileFiles.Extension}|All files|*.*", null) is not { } file) return;
        var s = _host.Settings;
        ProfileImport r;
        try { r = ProfileFiles.Import(ProfileFiles.ReadFile(file), s, Runnable(), OtherServers.Ports, ServerManager.PortInUse); }
        catch (FormatException e) { Shell.Info(e.Message, "Import a profile"); return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error($"Couldn't read the file: {e.Message}"); return; }
        _host.Save(); OtherServers.Rebuild(); _chipsKey = ""; RefreshProfileChips();
        _host.Activity.Record($"Imported the profile {r.Profile.Name} from {file}" + (r.Added.Count > 0 ? $"; new setups: {string.Join(", ", r.Added.Select(a => a.Name))}" : "") +
                              (r.Skipped.Count > 0 ? $"; skipped (not installed here): {string.Join(", ", r.Skipped)}" : ""));
        if (r.Skipped.Count > 0)
            Shell.Info($"Imported \"{r.Profile.Name}\". These models aren't installed here, so they were left out: {string.Join(", ", r.Skipped)}. Get them on the Models page, then edit the profile.", "Import a profile");
        UndoBar.Instance.Offer($"Imported \"{r.Profile.Name}\".", () =>
        {
            s.Profiles.Remove(r.Profile);
            foreach (var a in r.Added) if (!OtherServers.IsRunning(a) && !s.Profiles.Any(p => p.Servers.Contains(a.Id))) s.Servers.Remove(a);
            _host.Save(); OtherServers.Rebuild(); _chipsKey = ""; RefreshProfileChips();
            _host.Activity.Record($"Undid importing the profile {r.Profile.Name}");
        });
    }

    /// <summary>Profiles page: ask before a switch (what stops and starts), or switch at once when nothing is at risk.</summary>
    public bool AskBeforeSwitch
    {
        get => _host.Settings.AskBeforeSwitch;
        set
        {
            if (_host.Settings.AskBeforeSwitch == value) return;
            _host.Settings.AskBeforeSwitch = value;
            _host.Save();
            _host.Activity.Record(value ? "Profiles: ask before switching" : "Profiles: switch without asking (still asks when a switch would cut something off or pass the memory warning)");
            OnPropertyChanged();
        }
    }

    /// <summary>Profiles page: the profile that starts with Gufo Manager, or none (the first entry).</summary>
    public IReadOnlyList<ProfileChip> StartupChoices => new[] { NoProfile }.Concat(ProfileChips).ToList();
    /// <summary>"None": the startup picker's first entry.</summary>
    private static readonly ProfileChip NoProfile = new(new TaskProfile { Id = "", Name = "None" }, "None", false, "");
    public ProfileChip? StartupPick
    {
        get => ProfileChips.FirstOrDefault(c => c.Profile.Id == _host.Settings.StartupProfileId) ?? NoProfile;
        set
        {
            if (value == NoProfile) value = null;
            var id = value?.Profile.Id;
            if (_host.Settings.StartupProfileId == id) return;
            _host.Settings.StartupProfileId = id;
            _host.Save(); _chipsKey = ""; RefreshProfileChips();
            _host.Activity.Record(value is null ? "No profile starts with Gufo Manager" : $"{value.Name} starts with Gufo Manager");
        }
    }

    [RelayCommand] private void MoveProfileUp(object? arg) => MoveProfile(arg, -1);
    [RelayCommand] private void MoveProfileDown(object? arg) => MoveProfile(arg, +1);
    private void MoveProfile(object? arg, int by)
    {
        if (ChipFor(arg)?.Profile is not { } p) return;
        var profiles = _host.Settings.Profiles;
        int at = profiles.IndexOf(p), to = at + by;
        if (at < 0 || to < 0 || to >= profiles.Count) return;
        profiles.RemoveAt(at);
        profiles.Insert(to, p);
        _host.Save(); _chipsKey = ""; RefreshProfileChips();
    }

    /// <summary>On start: switch to the startup profile, without asking, when nothing it would stop is running.</summary>
    private async Task RunStartupProfileAsync()
    {
        var s = _host.Settings;
        if (s.StartupProfileId is not { } id || s.Profiles.FirstOrDefault(p => p.Id == id) is not { } profile) return;
        var plan = ProfileSwitch.Plan(profile, ServersNow());
        if (plan.NothingToDo) return;
        if (plan.Stop.Count > 0)
        {
            _host.RaiseNotify("Startup profile not switched", $"\"{profile.Name}\" would stop servers that already run, so it wasn't switched to. Switch on the Server page.", page: Pages.Server);
            return;
        }
        _host.Activity.Record($"Starting the startup profile {profile.Name}");
        var errors = await RunSwitchAsync(profile, plan);
        await PollAsync();
        if (errors.Count > 0) _host.RaiseNotify("Startup profile", $"Some of \"{profile.Name}\" didn't start: {string.Join("; ", errors)}", problem: true, page: Pages.Server);
    }
}
