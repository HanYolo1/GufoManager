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
    public void Only_this_downloads_files_are_picked_and_other_models_kept_parts_survive()
    {
        var dir = Directory.CreateTempSubdirectory("gm-cancel").FullName;
        try
        {
            var start = DateTime.UtcNow;
            void Old(string name) { var p = Path.Combine(dir, name); File.WriteAllBytes(p, new byte[100]); File.SetLastWriteTimeUtc(p, start.AddHours(-3)); File.SetCreationTimeUtc(p, start.AddHours(-3)); }
            Old("kept.part"); Old("kept.progress");       // another model's download, kept earlier
            Old("resumed.part");                          // this model's earlier part, written to again now
            File.WriteAllBytes(Path.Combine(dir, "resumed.part"), new byte[300]);
            File.SetCreationTimeUtc(Path.Combine(dir, "resumed.part"), start.AddHours(-3));
            File.WriteAllBytes(Path.Combine(dir, "new.part"), new byte[200]);
            var picked = DownloadMonitor.PartialFilesSince(dir, start).Select(f => f.Name).Order().ToList();
            Assert.Equal(new[] { "new.part", "resumed.part" }, picked);
            Assert.Equal(500, DownloadMonitor.SizeOf(DownloadMonitor.PartialFilesSince(dir, start)));
            DownloadMonitor.DeletePartial(DownloadMonitor.PartialFilesSince(dir, start), tries: 1);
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
            var start = DateTime.UtcNow;
            var part = Path.Combine(dir, "x.part");
            File.WriteAllBytes(part, new byte[10]);
            File.SetLastWriteTimeUtc(part, start.AddHours(-1)); File.SetCreationTimeUtc(part, start.AddHours(-1));
            File.WriteAllText(Path.Combine(dir, "x.progress"), "{}");   // written now
            Assert.Equal(2, DownloadMonitor.PartialFilesSince(dir, start).Count);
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
        Assert.Empty(DownloadMonitor.PartialFilesSince(dir, DateTime.UtcNow));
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
