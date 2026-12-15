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
                list.AddRange(DiskCleanup.RetiredDownloads(s.GgufDir, s.Servers.Select(p => p.Model)));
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
        List<Core.Models.VariantGroup> variants;
        try
        {
            (items, variants) = await Task.Run(() => (DiskCleanup.DuplicateModels(FindDuplicates()).ToList(), Core.Models.DuplicateModels.Variants(DuplicateRoots(), UsedByName())));
        }
        finally { FindingCleanup = false; }
        if (items.Count == 0 && variants.Count == 0)
        {
            Shell.Info("No model is in more than one place or version (Gufo's models folder, the GGUF folder and LM Studio's models folder were checked).");
            return;
        }
        // 0.55.0: the same model in other versions: information only, nothing to tick.
        if (variants.Count > 0)
            ShowSummary("Same model, different versions",
                [.. Core.Models.DuplicateModels.Describe(variants),
                 new SummarySection("Nothing is removed here",
                     "These are different files of the same model, so none is ticked or deleted. To free the space, remove the one you don't use: " +
                     "Gufo's own models on the Models page, a file you added under Models > Bring your own model, or a file in LM Studio from LM Studio." +
                     (items.Count > 0 ? "\n\nExact copies come next, in the clean-up list." : ""))]);
        if (items.Count > 0) await DeleteChosenAsync(ShowCleanup(items));
    }

    private List<Core.Models.ModelRoot> DuplicateRoots()
    {
        var s = _host.Settings;
        var roots = new List<Core.Models.ModelRoot> { new(s.ModelsDir, "Gufo's models folder", Protected: true) };
        foreach (var f in Core.Models.OwnModels.SearchFolders(s.GgufDir, Core.Mcp.McpClientConfig.Home))   // a test copy: its own Home, never the real LM Studio folder)
            roots.Add(new(f, f.Contains(".lmstudio", StringComparison.OrdinalIgnoreCase) ? "LM Studio's models folder" : "the GGUF folder"));
        return roots;
    }

    /// <summary>Which servers or own models use a model file (by its first part), for "Same model, different versions".</summary>
    private Func<string, string?> UsedByName()
    {
        var s = _host.Settings;
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        void Use(string? path, string name)
        {
            if (string.IsNullOrWhiteSpace(path) || !ServerArgs.IsGgufPath(path)) return;
            var key = Path.GetFullPath(GgufFiles.FirstPart(path));
            if (!map.TryGetValue(key, out var l)) map[key] = l = new();
            if (!l.Contains(name)) l.Add(name);
        }
        foreach (var m in s.OwnModels) Use(m.Path, $"your model {m.Name}");
        foreach (var p in s.Servers) Use(p.Model, p.Name);
        var installed = InstalledManifest.Load(s.ModelsDir);
        foreach (var p in s.Servers.Where(p => !ServerArgs.IsGgufPath(p.Model)))
            if (installed?.WeightsPath(s.ModelsDir, p.Model) is { } w) Use(w, p.Name);
        return path => map.TryGetValue(path, out var l) ? string.Join(", ", l) : null;
    }

    /// <summary>Copies of the same model file in Gufo's models folder (kept: Gufo manages them), the GGUF folder and LM Studio's.</summary>
    private List<Core.Models.DuplicateGroup> FindDuplicates()
    {
        var s = _host.Settings;
        var roots = DuplicateRoots();
        var inUse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Use(string? p) { if (!string.IsNullOrWhiteSpace(p) && File.Exists(p)) inUse.Add(Path.GetFullPath(p)); }
        foreach (var m in s.OwnModels) { Use(m.Path); Use(m.Drafter); Use(m.Mmproj); }
        foreach (var p in s.Servers)
        {
            Use(p.Model);
            // Drafters or vision parts given in Extra options: each .gguf path in them (quoted or not).
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(p.ExtraArgs ?? "", "\"([^\"]+\\.gguf)\"|(\\S+\\.gguf)",
                         System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                Use(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        }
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
