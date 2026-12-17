using GufoManager.Core.Updates;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

public class DiskCleanupTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("gm-cleanup").FullName;
    [Fact]
    public void An_old_Experimental_download_is_offered_only_while_no_server_uses_it()
    {
        var gguf = Path.Combine(_root, "gguf");
        var m = Core.Models.RetiredDownloads.All[0];
        Directory.CreateDirectory(m.Dir(gguf));
        var file = Path.Combine(m.Dir(gguf), m.FileNames[0]);
        System.IO.File.WriteAllBytes(file, new byte[10]);

        var item = Assert.Single(DiskCleanup.RetiredDownloads(gguf, new[] { "qwen4-35b-a3b-q4" }));
        Assert.Equal(m.Dir(gguf), item.Path);
        Assert.Contains(m.SupersededBy, item.Note);
        Assert.Empty(DiskCleanup.RetiredDownloads(gguf, new[] { file }));
        Assert.Empty(DiskCleanup.RetiredDownloads(Path.Combine(_root, "empty"), Array.Empty<string>()));
    }

    public void Dispose() => Directory.Delete(_root, true);

    private string File(string rel, int bytes)
    {
        var p = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllBytes(p, new byte[bytes]);
        return p;
    }

    [Fact]
    public void ListsBackupsWithTheirSize()
    {
        File(@"backups\gufo-0.39.0\gufo.exe", 300);
        var items = DiskCleanup.GufoBackups(new[] { new BackupInfo(Path.Combine(_root, @"backups\gufo-0.39.0"), "0.39.0", new DateTime(2026, 11, 2)) }).ToList();
        Assert.Single(items);
        Assert.Equal(300, items[0].Bytes);
        Assert.Contains("0.39.0", items[0].Label);
    }

    [Fact]
    public void KeepsTheDownloadBeingInstalled()
    {
        var keep = File(@"downloads\gufo-0.41.0.zip", 10);
        File(@"downloads\gufo-0.40.0.zip", 20);
        var items = DiskCleanup.DownloadedReleases(Path.Combine(_root, "downloads"), keep).ToList();
        Assert.Equal("gufo-0.40.0.zip", Assert.Single(items).Label);
    }

    [Fact]
    public void UnfinishedDownloadsOnlyWhileNoDownloadRuns()
    {
        File(@"models\downloads\part-1", 5);
        Assert.Single(DiskCleanup.UnfinishedDownloads(Path.Combine(_root, "models"), downloadRunning: false));
        Assert.Empty(DiskCleanup.UnfinishedDownloads(Path.Combine(_root, "models"), downloadRunning: true));
    }

    [Fact]
    public void NamesHuggingFaceModelsAndSkipsOtherEntries()
    {
        File(@"hf\hub\models--Qwen--Qwen3-0.6B\blobs\a", 7);
        File(@"hf\hub\version.txt", 1);
        var item = Assert.Single(DiskCleanup.HuggingFaceCache(Path.Combine(_root, "hf")));
        Assert.Equal("Qwen/Qwen3-0.6B", item.Label);
        Assert.Equal(7, item.Bytes);
    }

    [Fact]
    public void LeavesOutAPromptCacheARunningServerUses()
    {
        File(@"cache\a\x", 4);
        File(@"cache\b\y", 4);
        var a = Path.Combine(_root, @"cache\a");
        var b = Path.Combine(_root, @"cache\b");
        var items = DiskCleanup.PromptCaches(new[] { (a, false), (a + "\\", true), (b, false) }).ToList();
        Assert.Equal(b, Assert.Single(items).Path);
    }

    [Fact]
    public void DeletesFilesAndFolders()
    {
        var f = File(@"downloads\x.zip", 1);
        File(@"backups\old\gufo.exe", 1);
        Assert.Null(DiskCleanup.Delete(new CleanupItem("", "x", f, 1)));
        Assert.Null(DiskCleanup.Delete(new CleanupItem("", "old", Path.Combine(_root, @"backups\old"), 1)));
        Assert.False(System.IO.File.Exists(f));
        Assert.False(Directory.Exists(Path.Combine(_root, @"backups\old")));
    }
}
