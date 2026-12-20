using GufoManager.Core.Util;
using Xunit;

namespace GufoManager.Tests;

public class ElapsedFormatTests
{
    [Theory]
    [InlineData(42, "0:42")]
    [InlineData(725, "12:05")]
    [InlineData(3725, "1:02:05")]
    [InlineData(-5, "0:00")]
    public void Clock(int seconds, string expected) => Assert.Equal(expected, Format.Elapsed(TimeSpan.FromSeconds(seconds)));
}
