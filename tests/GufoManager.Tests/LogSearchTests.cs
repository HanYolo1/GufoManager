using GufoManager.Core.Util;

namespace GufoManager.Tests;

public class LogSearchTests
{
    private static GufoLogLine L(string text) => new(text, LogLevel.Info, null, false);
    private static readonly GufoLogLine R21 = L("2026-12-05 14:19:17 [INFO] [http] request=r21 event=received method=POST path=/v1/chat/completions");
    private static readonly GufoLogLine R2 = L("2026-12-05 14:20:01 [INFO] [http] request=r2 event=received method=POST path=/v1/embeddings");
    private static readonly GufoLogLine Marker = L("==== 2026-12-05 14:10:25  gufo serve --port 8080 llm");

    [Fact]
    public void FindsTextInAnyCase() => Assert.True(GufoLog.Matches(R2, "EMBEDDINGS", null));

    [Fact]
    public void ARequestIdFindsOnlyThatRequest()
    {
        Assert.True(GufoLog.Matches(R21, "r21", null));
        Assert.False(GufoLog.Matches(R2, "r21", null));
        Assert.False(GufoLog.Matches(R21, "r2", null));
    }

    [Fact]
    public void TimeRangeAndMarkers()
    {
        Assert.False(GufoLog.Matches(R21, null, new DateTime(2026, 12, 5, 14, 20, 0)));
        Assert.True(GufoLog.Matches(R2, null, new DateTime(2026, 12, 5, 14, 20, 0)));
        Assert.True(GufoLog.Matches(Marker, "", new DateTime(2026, 12, 6)));
        Assert.False(GufoLog.Matches(Marker, "gufo", null));
        Assert.Equal(new DateTime(2026, 12, 5, 14, 19, 17), GufoLog.TimeOf(R21));
    }
}
