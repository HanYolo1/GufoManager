using GufoManager.Core.Gufo;
using GufoManager.Core.Models;
using Xunit;

namespace GufoManager.Tests;

/// <summary>0.63.0: what Cancel deletes after a stopped download, and which process it may stop.</summary>
public class CancelDownloadTests
{
    [Fact]
    public void Deletes_only_the_partly_downloaded_files_it_is_given()
    {
        var dir = Directory.CreateTempSubdirectory("gm-cancel").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "aa.part"), new byte[1000]);
            File.WriteAllText(Path.Combine(dir, "aa.progress"), "{}");
            File.WriteAllBytes(Path.Combine(dir, "bb.part"), new byte[500]);
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "keep");
            Assert.Equal(3, DownloadMonitor.PartialFiles(dir).Count);
            var list = new DirectoryInfo(dir).GetFiles();   // includes notes.txt, which must be skipped
            var (deleted, bytes, failed) = DownloadMonitor.DeletePartial(list, tries: 1);
            Assert.Equal(3, deleted);
            Assert.Equal(1502, bytes);
            Assert.Empty(failed);
            Assert.Equal(new[] { "notes.txt" }, Directory.GetFiles(dir).Select(Path.GetFileName));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Only_files_new_or_written_since_the_snapshot_are_picked()
    {
        var dir = Directory.CreateTempSubdirectory("gm-cancel").FullName;
        try
        {
            // Another model's parts, kept a moment ago (well inside any time window), and this model's earlier part.
            File.WriteAllBytes(Path.Combine(dir, "kept.part"), new byte[100]);
            File.WriteAllText(Path.Combine(dir, "kept.progress"), "{}");
            var resumed = Path.Combine(dir, "resumed.part");
            File.WriteAllBytes(resumed, new byte[100]);
            File.SetLastWriteTimeUtc(resumed, DateTime.UtcNow.AddMinutes(-5));
            var before = DownloadMonitor.Snapshot(dir);
            Assert.Equal(3, before.Count);
            // The download: writes to its earlier part and makes a new one.
            File.WriteAllBytes(resumed, new byte[300]);
            File.SetLastWriteTimeUtc(resumed, DateTime.UtcNow);
            File.WriteAllBytes(Path.Combine(dir, "new.part"), new byte[200]);
            var picked = DownloadMonitor.PartialFilesChanged(dir, before);
            Assert.Equal(new[] { "new.part", "resumed.part" }, picked.Select(f => f.Name).Order());
            Assert.Equal(500, DownloadMonitor.SizeOf(picked));
            DownloadMonitor.DeletePartial(picked, tries: 1);
            Assert.Equal(new[] { "kept.part", "kept.progress" }, Directory.GetFiles(dir).Select(Path.GetFileName).Order());
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_part_and_its_progress_go_together()
    {
        var dir = Directory.CreateTempSubdirectory("gm-cancel").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "x.part"), new byte[10]);
            var before = DownloadMonitor.Snapshot(dir);
            File.WriteAllText(Path.Combine(dir, "x.progress"), "{}");   // new since; the unchanged .part goes with it
            Assert.Equal(2, DownloadMonitor.PartialFilesChanged(dir, before).Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Locked_files_are_retried_together_and_reported()
    {
        var dir = Directory.CreateTempSubdirectory("gm-cancel").FullName;
        try
        {
            var a = Path.Combine(dir, "a.part"); var b = Path.Combine(dir, "b.part");
            File.WriteAllBytes(a, new byte[10]); File.WriteAllBytes(b, new byte[10]);
            using (new FileStream(a, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            using (new FileStream(b, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var (deleted, _, failed) = DownloadMonitor.DeletePartial(DownloadMonitor.PartialFiles(dir), tries: 3, waitMs: 100);
                Assert.Equal(0, deleted);
                Assert.Equal(new[] { "a.part", "b.part" }, failed.Order());
                Assert.True(sw.ElapsedMilliseconds < 1000, "rounds, not per-file waits");
            }
            Assert.True(File.Exists(a));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_missing_folder_has_nothing_to_delete()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gm-no-such-" + Guid.NewGuid());
        Assert.Empty(DownloadMonitor.PartialFiles(dir));
        Assert.Empty(DownloadMonitor.PartialFilesChanged(dir, DownloadMonitor.Snapshot(dir)));
    }

    private static readonly DateTime T0 = new(2026, 12, 20, 10, 0, 0);
    private static GufoProcess P(int pid, string cmd, DateTime? at, bool gufo = true) => new(pid, 1, cmd, @"C:\gufo\gufo.exe") { StartedAt = at, IsGufo = gufo };

    [Fact]
    public void A_download_elsewhere_is_stopped_only_if_it_is_still_the_same_process()
    {
        const string cmd = @"C:\gufo\gufo.exe model install qwen4-35b";
        Assert.True(DownloadMonitor.SameDownload(P(42, cmd, T0), 42, T0, "qwen4-35b"));
        Assert.False(DownloadMonitor.SameDownload(null, 42, T0, "qwen4-35b"));                                   // gone
        Assert.False(DownloadMonitor.SameDownload(P(42, cmd, T0.AddMinutes(5)), 42, T0, "qwen4-35b"));           // pid reused
        Assert.False(DownloadMonitor.SameDownload(P(42, @"C:\gufo\gufo.exe serve qwen4", T0), 42, T0, "qwen4-35b")); // not a download
        Assert.False(DownloadMonitor.SameDownload(P(42, cmd, T0, gufo: false), 42, T0, "qwen4-35b"));            // not gufo
        Assert.False(DownloadMonitor.SameDownload(P(42, @"C:\gufo\gufo.exe model install other", T0), 42, T0, "qwen4-35b"));
        Assert.False(DownloadMonitor.SameDownload(P(42, cmd, null), 42, null, "qwen4-35b"));                    // start time unknown
    }
}
