using GufoManager.Core.Servers;
using GufoManager.Core.Updates;

namespace GufoManager.Tests;

public class ReleaseRelevanceTests
{
    private static readonly List<NoteLine> Notes = GitHubReleases.NoteLines(
        "## [0.41.0](https://x) (2026-12-10)\n\n### Features\n\n" +
        "* **tts:** faster first audio\n" +
        "* **cli:** `--cache-disk` keeps slots between starts\n" +
        "* **loom:** run Loom on two GPUs\n" +
        "* qwen27-q8 loads 10% faster\n" +
        "* **llm:** `--context-shift` is on by default\n");

    private static List<string> ForYou(string[] options, string[] models, ServerKind[] kinds) =>
        ReleaseRelevance.ForYou(Notes, new UsedSetup(options, models, kinds)).Select(l => l.Text).ToList();

    [Fact]
    public void PicksLinesAboutTheUsersOptionsModelsAndKinds()
    {
        var lines = ForYou(new[] { "--cache-disk", "--port" }, new[] { "qwen27-q8" }, new[] { ServerKind.Tts });
        Assert.Equal(new[] { "• tts: faster first audio", "• cli: --cache-disk keeps slots between starts", "• qwen27-q8 loads 10% faster" }, lines);
    }

    [Fact]
    public void LeavesOutHeadingsAndUnrelatedLines()
    {
        Assert.Empty(ForYou(new[] { "--port" }, new[] { "flux-2" }, new[] { ServerKind.Image }));
    }

    [Fact]
    public void AKindMatchesOnlyAsAWholeWord()
    {
        // "llm" must not match inside "llms-txt", and a text server's lines are found by "llm".
        var lines = ForYou(Array.Empty<string>(), Array.Empty<string>(), new[] { ServerKind.Llm });
        Assert.Equal(new[] { "• llm: --context-shift is on by default" }, lines);
    }
}
