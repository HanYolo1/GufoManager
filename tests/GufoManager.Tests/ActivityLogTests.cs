using GufoManager.Core.Util;

namespace GufoManager.Tests;

public class ActivityLogTests
{
    [Fact]
    public void KeepsTheLatestEntriesNewestFirst()
    {
        var dir = Directory.CreateTempSubdirectory("gm-activity").FullName;
        try
        {
            var log = new ActivityLog(Path.Combine(dir, "activity.jsonl"));
            for (int i = 0; i < ActivityLog.Keep + ActivityLog.Keep / 5 + 3; i++)
                log.Record(new ActivityEntry(new DateTime(2026, 12, 1).AddMinutes(i), "entry " + i, i % 2 == 0));
            var all = log.Recent(int.MaxValue);
            Assert.InRange(all.Count, ActivityLog.Keep, ActivityLog.Keep + ActivityLog.Keep / 5);
            Assert.Equal("entry " + (ActivityLog.Keep + ActivityLog.Keep / 5 + 2), all[0].Text);
            Assert.True(all[0].Problem);
            Assert.Equal(3, log.Recent(3).Count);
            // A new log object on the same file goes on where the other stopped.
            new ActivityLog(log.Path).Record("again");
            Assert.Equal("again", log.Recent(1)[0].Text);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ADamagedLineIsSkipped()
    {
        var dir = Directory.CreateTempSubdirectory("gm-activity").FullName;
        try
        {
            var path = Path.Combine(dir, "activity.jsonl");
            File.WriteAllText(path, "not json\n");
            var log = new ActivityLog(path);
            log.Record("Started the text server");
            Assert.Single(log.Recent(10));
            Assert.Contains("Started the text server", log.Recent(1)[0].Line);
        }
        finally { Directory.Delete(dir, true); }
    }
}
