using System.Text.RegularExpressions;
using GufoManager.Core.Servers;

namespace GufoManager.Tests;

/// <summary>0.52.0: each stop reason links to a section of the guide that exists.</summary>
public sealed class StopGuideTests
{
    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "docs", "guide.md"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("docs/guide.md not found above the test folder");
    }

    /// <summary>GitHub's anchor for a heading: lower case, punctuation dropped, spaces to hyphens.</summary>
    private static string Anchor(string heading) =>
        Regex.Replace(heading.Trim().ToLowerInvariant(), @"[^\p{L}\p{Nd}\s-]", "").Replace(' ', '-');

    [Fact]
    public void Every_stop_reason_section_is_a_heading_in_the_guide()
    {
        var anchors = File.ReadLines(Path.Combine(RepoRoot(), "docs", "guide.md"))
            .Where(l => l.StartsWith('#')).Select(l => Anchor(l.TrimStart('#'))).ToList();
        foreach (var s in StopReasons.GuideSections)
            Assert.True(anchors.Count(a => a == s) == 1, $"The guide needs exactly one heading for #{s}");
    }

    [Fact]
    public void Causes_link_to_their_own_section()
    {
        Assert.Equal(StopReasons.GuideMemory, StopReasons.Explain(new[] { "==== start", "[ERROR] hipErrorOutOfMemory" }).Guide);
        Assert.Equal(StopReasons.GuidePort, StopReasons.Explain(new[] { "error: address already in use" }).Guide);
        Assert.Equal(StopReasons.GuideOther, StopReasons.Explain(new[] { "==== start", "hello" }).Guide);
        Assert.Equal(StopReasons.GuideDriver, StopReasons.ExplainEngine(new[] { "device lost" }, "llama.cpp").Guide);
        Assert.StartsWith("https://github.com/HanYolo1/GufoManager/blob/main/docs/guide.md#", StopReasons.GuideUrl(StopReasons.GuideFiles));
        StopReasons.GuideRef = "v0.55.0";
        try { Assert.StartsWith("https://github.com/HanYolo1/GufoManager/blob/v0.55.0/docs/guide.md#", StopReasons.GuideUrl(StopReasons.GuideFiles)); }
        finally { StopReasons.GuideRef = "main"; }
    }
}
