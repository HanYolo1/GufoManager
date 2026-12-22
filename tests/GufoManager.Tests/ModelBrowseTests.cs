using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>0.9.2: the Models page's search, task states and labels.</summary>
public class ModelBrowseTests
{
    [Theory]
    [InlineData("", "All types", true)]
    [InlineData("qwen", "All types", true)]
    [InlineData("QWEN coder", "All types", true)]          // every word, any case, id or description
    [InlineData("qwen llama", "All types", false)]
    [InlineData("text", "All types", true)]                // the type counts as text too
    [InlineData("", "Text", true)]
    [InlineData("", "Speech to text", false)]
    [InlineData("coder", "", true)]                        // no filter chosen
    public void Search_matches_every_word_and_the_type(string search, string kind, bool expected) =>
        Assert.Equal(expected, ModelBrowse.Matches("qwen3-coder-30b", "Qwen3 Coder 30B, for code", "Text", search, kind));

    [Theory]
    [InlineData("queued", true)]
    [InlineData("working on it...", true)]
    [InlineData("downloading 42% (3 min left)", true)]
    [InlineData("checking files...", true)]
    [InlineData("not installed", false)]
    [InlineData("installed", false)]
    public void Task_states_are_recognised(string status, bool expected) => Assert.Equal(expected, ModelBrowse.IsTask(status));

    [Fact]
    public void Too_big_only_when_bigger_than_the_gpu_and_the_gpu_is_known()
    {
        const long Gb = 1L << 30;
        Assert.Equal("Bigger than this GPU's 16.0 GB", ModelBrowse.TooBig(20 * Gb, 16 * Gb));
        Assert.Null(ModelBrowse.TooBig(10 * Gb, 16 * Gb));
        Assert.Null(ModelBrowse.TooBig(20 * Gb, 0));
    }

    [Fact]
    public void A_model_gufo_streams_from_the_ssd_says_it_runs_and_isnt_counted_as_unable_to()
    {
        const long Gb = 1L << 30;
        Assert.Null(ModelBrowse.TooBig(306 * Gb, 96 * Gb, streams: true));   // not a warning: a quiet note instead
        Assert.StartsWith("Bigger than this GPU's 96.0 GB. Gufo keeps", ModelBrowse.StreamsNote(306 * Gb, 96 * Gb, streams: true));
        Assert.Null(ModelBrowse.StreamsNote(60 * Gb, 96 * Gb, streams: true));
        Assert.Null(ModelBrowse.StreamsNote(306 * Gb, 96 * Gb, streams: false));
        Assert.False(ModelBrowse.CantRun(306 * Gb, 96 * Gb, streams: true));
        Assert.True(ModelBrowse.CantRun(306 * Gb, 96 * Gb, streams: false));

        // No estimate for it, so no start warning from its 306 GB of files or from what it took last time.
        var measured = new Dictionary<string, long> { ["deepseek41"] = 80 * Gb };
        Assert.Null(MemoryPlan.Estimate("deepseek41", measured, 306 * Gb, streams: true));
        Assert.Equal(80 * Gb, MemoryPlan.Estimate("deepseek41", measured, 306 * Gb)!.Bytes);
    }

    [Fact]
    public void In_profiles_names_the_profiles_that_run_any_setup_of_the_model()
    {
        var s = new GufoManager.Core.Settings.AppSettings();
        s.Servers.Add(new GufoManager.Core.Servers.ServerProfile { Id = "a", Model = "qwen27-q8" });
        s.Servers.Add(new GufoManager.Core.Servers.ServerProfile { Id = "b", Model = "qwen27-q8" });
        s.Profiles.Add(new GufoManager.Core.Servers.TaskProfile { Id = "c", Name = "Coding", Servers = { "b" } });
        s.Profiles.Add(new GufoManager.Core.Servers.TaskProfile { Id = "v", Name = "Voice chat", Servers = { "a", "b" } });
        Assert.Equal("In profiles: Coding, Voice chat", ModelBrowse.InProfiles(s, p => p.Model == "qwen27-q8"));
        Assert.Equal("", ModelBrowse.InProfiles(s, p => p.Model == "whisper"));
    }
}
