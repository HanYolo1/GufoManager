using GufoManager.Core.Util;
using Xunit;

namespace GufoManager.Tests;

public class ActivityClearTests
{
    [Fact]
    public void Clear_empties_and_restore_puts_the_old_entries_first()
    {
        var path = Path.Combine(Path.GetTempPath(), "gm-activity-" + Guid.NewGuid().ToString("N"), "activity.jsonl");
        try
        {
            var log = new ActivityLog(path);
            log.Record("one"); log.Record("two", problem: true);
            var old = log.Clear();
            Assert.Equal(new[] { "one", "two" }, old.Select(e => e.Text));
            Assert.Empty(log.Recent(10));
            log.Record("after");
            log.Restore(old);
            Assert.Equal(new[] { "after", "two", "one" }, log.Recent(10).Select(e => e.Text));
            Assert.True(log.Recent(10)[1].Problem);
            Assert.DoesNotContain("When", File.ReadAllText(path));   // display-only
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }
}
