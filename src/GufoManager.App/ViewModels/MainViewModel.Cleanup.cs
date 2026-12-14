using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>"Free up disk space..." on the Models page: what can go, nothing ticked, sizes shown.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Set by the app: shows the clean-up list and returns what the user ticked (empty when closed).</summary>
    public Func<IReadOnlyList<CleanupItem>, IReadOnlyList<CleanupItem>>? ShowCleanup { get; set; }

    [ObservableProperty] private bool _findingCleanup;

    [RelayCommand]
    private async Task FreeUpSpaceAsync()
    {
        if (ShowCleanup is null || FindingCleanup) return;
        FindingCleanup = true;
        List<CleanupItem> items;
        try
        {
            var s = _host.Settings;
            var procs = await Task.Run(GufoProcesses.List);
            bool downloading = Models.Jobs.IsBusy || procs.Any(p => p.IsGufo && Core.Models.DownloadMonitor.ParseInstallTarget(p.CommandLine) is not null);
            var running = s.Servers.Where(p => ServerManager.FindProcess(p, procs) is not null).ToHashSet();
            bool updating = Updates.Busy;
            items = await Task.Run(() =>
            {
                var list = new List<CleanupItem>();
                list.AddRange(DiskCleanup.GufoBackups(_host.Updates.Installer.ListBackups().OrderBy(b => b.Created)));
                if (!updating)
                    foreach (var dir in new[] { Core.Updates.ReleaseDownloader.DefaultCacheDir, Path.Combine(_host.Store.Machine.AppData, "downloads") }
                                 .Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
                        list.AddRange(DiskCleanup.DownloadedReleases(dir));
                list.AddRange(DiskCleanup.UnfinishedDownloads(s.ModelsDir, downloading));
                list.AddRange(DiskCleanup.HuggingFaceCache(s.HfHome));
                list.AddRange(DiskCleanup.PromptCaches(s.Servers.Where(p => p.Kind == ServerKind.Llm)
                    .Select(p => (ServerManager.DiskCacheDirFor(p, s), running.Contains(p)))));
                list.AddRange(DiskCleanup.DuplicateModels(FindDuplicates()));
                return list;
            });
        }
        finally { FindingCleanup = false; }
        await DeleteChosenAsync(ShowCleanup(items));
    }

    /// <summary>0.51.0: the same list, with only the duplicate model files.</summary>
    [RelayCommand]
    private async Task FindDuplicateModelsAsync()
    {
        if (ShowCleanup is null || FindingCleanup) return;
        FindingCleanup = true;
        List<CleanupItem> items;
        try { items = await Task.Run(() => DiskCleanup.DuplicateModels(FindDuplicates()).ToList()); }
        finally { FindingCleanup = false; }
        if (items.Count == 0)
        {
            Shell.Info("No model file is in more than one place (Gufo's models folder, the GGUF folder and LM Studio's models folder were checked).");
            return;
        }
        await DeleteChosenAsync(ShowCleanup(items));
    }

    /// <summary>Copies of the same model file in Gufo's models folder (kept: Gufo manages them), the GGUF folder and LM Studio's.</summary>
    private List<Core.Models.DuplicateGroup> FindDuplicates()
    {
        var s = _host.Settings;
        var roots = new List<Core.Models.ModelRoot> { new(s.ModelsDir, "Gufo's models folder", Protected: true) };
        foreach (var f in Core.Models.OwnModels.SearchFolders(s.GgufDir, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)))
            roots.Add(new(f, f.Contains(".lmstudio", StringComparison.OrdinalIgnoreCase) ? "LM Studio's models folder" : "the GGUF folder"));
        var inUse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Use(string? p) { if (!string.IsNullOrWhiteSpace(p) && File.Exists(p)) inUse.Add(Path.GetFullPath(p)); }
        foreach (var m in s.OwnModels) { Use(m.Path); Use(m.Drafter); Use(m.Mmproj); }
        foreach (var p in s.Servers) { Use(p.Model); Use(p.ExtraArgs); }
        return Core.Models.DuplicateModels.Find(roots, inUse);
    }

    private async Task DeleteChosenAsync(IReadOnlyList<CleanupItem> chosen)
    {
        if (chosen.Count == 0) return;
        var size = Format.Size(chosen.Sum(i => i.Bytes));
        if (!Shell.ConfirmRisky($"Delete {chosen.Count} item{(chosen.Count == 1 ? "" : "s")} ({size})?\n\n" +
                string.Join("\n", chosen.Take(12).Select(i => $"   {i.Group}: {i.Label}")) + (chosen.Count > 12 ? $"\n   and {chosen.Count - 12} more" : "") +
                "\n\nThey're deleted for good, not moved to the Recycle Bin.", "Free up disk space")) return;
        bool dupes = chosen.Any(i => i.SameAs is not null);
        if (dupes) FindingCleanup = true;   // a duplicate is compared in full with the kept copy first: that takes a while
        List<string> errors;
        try { errors = await Task.Run(() => chosen.Select(DiskCleanup.Delete).OfType<string>().ToList()); }
        finally { FindingCleanup = false; }
        _host.Activity.Record($"Freed up disk space: {chosen.Count - errors.Count} item(s), about {size}" +
                              (dupes ? $"; duplicate model files removed: {string.Join(", ", chosen.Where(i => i.SameAs is not null && !errors.Any(e => e.StartsWith(i.Label, StringComparison.Ordinal))).Select(i => i.Path))}" : ""));
        await Updates.LoadInstalledAsync();
        if (errors.Count > 0) Shell.Error("Some items couldn't be deleted (in use?):\n\n" + string.Join("\n", errors.Take(10)));
        else Shell.Info($"Deleted {chosen.Count} item{(chosen.Count == 1 ? "" : "s")}, about {size}.");
    }
}
