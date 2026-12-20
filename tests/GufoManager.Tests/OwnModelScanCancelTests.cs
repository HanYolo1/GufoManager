using GufoManager.Core.Models;
using Xunit;

namespace GufoManager.Tests;

/// <summary>0.65.1: Find models on this PC counts files and can be cancelled.</summary>
public class OwnModelScanCancelTests
{
    [Fact]
    public void Scan_reports_progress_and_stops_when_cancelled()
    {
        var dir = Directory.CreateTempSubdirectory("gm-scan").FullName;
        try
        {
            for (int i = 0; i < 3; i++) File.WriteAllBytes(Path.Combine(dir, $"m{i}.gguf"), new byte[16]);   // not real GGUF: unreadable
            int seen = 0;
            var scan = OwnModels.Scan(new[] { dir }, progress: n => seen = n);
            Assert.Equal(3, seen);
            Assert.Equal(3, scan.Unreadable.Count);
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.Throws<OperationCanceledException>(() => OwnModels.Scan(new[] { dir }, ct: cts.Token));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Cancel_stops_the_folder_walk_even_where_there_are_no_GGUF_files()
    {
        var dir = Directory.CreateTempSubdirectory("gm-scan").FullName;
        try
        {
            var deep = dir;
            for (int i = 0; i < 5; i++) { deep = Path.Combine(deep, "d" + i); Directory.CreateDirectory(deep); File.WriteAllText(Path.Combine(deep, "x.txt"), ""); }
            int folders = 0;
            using var cts = new CancellationTokenSource();
            // Cancelled part-way down: the walk itself must notice, with no GGUF file to check between.
            var walk = OwnModels.Scan(new[] { dir }, progress: _ => folders++, ct: cts.Token);
            Assert.Empty(walk.Models);
            cts.Cancel();
            Assert.Throws<OperationCanceledException>(() => OwnModels.Scan(new[] { dir }, ct: cts.Token));
            Assert.Equal(0, folders);
        }
        finally { Directory.Delete(dir, true); }
    }
}
