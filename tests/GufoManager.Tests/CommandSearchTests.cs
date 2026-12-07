using GufoManager.Core.Util;

namespace GufoManager.Tests;

public class CommandSearchTests
{
    private static readonly string[] Titles = { "Go to Server", "Go to Models", "Stop all servers...", "Start Text server", "Settings: Check for Gufo Manager updates" };

    private static string[] Find(string q) => CommandSearch.Rank(Titles, q).Select(i => Titles[i]).ToArray();

    [Fact]
    public void WordStartsInAnyOrderAndCase()
    {
        Assert.Equal(new[] { "Stop all servers..." }, Find("st al"));
        Assert.Equal(new[] { "Go to Models" }, Find("MOD"));
        Assert.Contains("Settings: Check for Gufo Manager updates", Find("updates gufo"));
    }

    [Fact]
    public void FirstWordMatchesComeFirst() =>
        Assert.Equal(new[] { "Stop all servers...", "Start Text server", "Settings: Check for Gufo Manager updates", "Go to Server" }, Find("s"));

    [Fact]
    public void EmptyQueryListsEverything() => Assert.Equal(Titles.Length, Find(" ").Length);
}
