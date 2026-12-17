using GufoManager.Core.Servers;

namespace GufoManager.Tests;

/// <summary>0.49.0: what Undo puts back is exactly what was there.</summary>
public class UndoTests
{
    [Fact]
    public void Resetting_a_server_s_options_can_be_undone()
    {
        var p = new ServerProfile { Context = 131072, Sessions = 2, Mtp = true, ExtraArgs = "--x", DiskCache = true, DiskCacheGb = 20 };
        var before = p.Clone();
        p.ResetGufoOptions();
        Assert.Empty(p.ChangesFromGufoDefaults());
        p.RestoreGufoOptions(before);
        Assert.Equal((131072, 2, true, "--x", true, 20), (p.Context, p.Sessions, p.Mtp, p.ExtraArgs, p.DiskCache, p.DiskCacheGb));
    }

    [Fact]
    public void Cleared_usage_comes_back_added_to_what_was_counted_since()
    {
        var path = Path.Combine(Path.GetTempPath(), $"usage-{Guid.NewGuid():N}.json");
        var book = new UsageBook(path);
        var old = new UsageRow("2026-12-14", "text", "Hermes", 3, 100, 50);
        book.Restore(new[] { old });
        var saved = book.Rows.ToList();
        book.Clear();
        book.Restore(new[] { new UsageRow("2026-12-14", "text", "Hermes", 1, 10, 5) });
        book.Restore(saved);
        var r = Assert.Single(book.Rows);
        Assert.Equal((4, 110L, 55L), (r.Requests, r.PromptTokens, r.GeneratedTokens));
    }
}
