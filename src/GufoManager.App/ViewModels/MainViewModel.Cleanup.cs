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
                return list;
            });
        }
        finally { FindingCleanup = false; }

        var chosen = ShowCleanup(items);
        if (chosen.Count == 0) return;
        var size = Format.Size(chosen.Sum(i => i.Bytes));
        if (!Shell.ConfirmRisky($"Delete {chosen.Count} item{(chosen.Count == 1 ? "" : "s")} ({size})?\n\n" +
                string.Join("\n", chosen.Take(12).Select(i => $"   {i.Group}: {i.Label}")) + (chosen.Count > 12 ? $"\n   and {chosen.Count - 12} more" : "") +
                "\n\nThey're deleted for good, not moved to the Recycle Bin.", "Free up disk space")) return;
        var errors = await Task.Run(() => chosen.Select(DiskCleanup.Delete).OfType<string>().ToList());
        _host.Activity.Record($"Freed up disk space: {chosen.Count - errors.Count} item(s), about {size}");
        await Updates.LoadInstalledAsync();
        if (errors.Count > 0) Shell.Error("Some items couldn't be deleted (in use?):\n\n" + string.Join("\n", errors.Take(10)));
        else Shell.Info($"Deleted {chosen.Count} item{(chosen.Count == 1 ? "" : "s")}, about {size}.");
    }
}
