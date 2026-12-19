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
}
