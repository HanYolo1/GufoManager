using GufoManager.Core.Models;
using Xunit;

namespace GufoManager.Tests;

/// <summary>0.63.0: what Cancel deletes after a stopped download.</summary>
public class CancelDownloadTests
{
    [Fact]
    public void Deletes_only_the_partly_downloaded_files()
    {
        var dir = Directory.CreateTempSubdirectory("gm-cancel").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "aa.part"), new byte[1000]);
            File.WriteAllText(Path.Combine(dir, "aa.progress"), "{}");
            File.WriteAllBytes(Path.Combine(dir, "bb.part"), new byte[500]);
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "keep");
            Assert.Equal(3, DownloadMonitor.PartialFiles(dir).Count);
            var (deleted, bytes, failed) = DownloadMonitor.DeletePartial(dir, tries: 1);
            Assert.Equal(3, deleted);
            Assert.Equal(1502, bytes);
            Assert.Empty(failed);
            Assert.Equal(new[] { "notes.txt" }, Directory.GetFiles(dir).Select(Path.GetFileName));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_file_still_in_use_is_reported_not_deleted()
    {
        var dir = Directory.CreateTempSubdirectory("gm-cancel").FullName;
        try
        {
            var p = Path.Combine(dir, "cc.part");
            File.WriteAllBytes(p, new byte[10]);
            using (new FileStream(p, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var (deleted, _, failed) = DownloadMonitor.DeletePartial(dir, tries: 2, waitMs: 10);
                Assert.Equal(0, deleted);
                Assert.Equal(new[] { "cc.part" }, failed);
            }
            Assert.True(File.Exists(p));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_missing_folder_has_nothing_to_delete() =>
        Assert.Empty(DownloadMonitor.PartialFiles(Path.Combine(Path.GetTempPath(), "gm-no-such-" + Guid.NewGuid())));
}
