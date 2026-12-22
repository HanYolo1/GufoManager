using GufoManager.Core.Models;
using GufoManager.Core.Servers;

namespace GufoManager.Tests;

public class RecommendedSettingsTests
{
    private const long Gb = 1L << 30;
    /// <summary>20 GB for the model and 1 GB for each 32k of context in a session.</summary>
    private static long? Need(long context, int sessions) => 20 * Gb + context / 32768 * sessions * Gb;

    private static SpeedResult Speed(string how, double tps, string gufo = "0.44.0", int context = 131072) => new(new DateTime(2026, 12, 20), "m", how, gufo, context, 1, tps, 400, null, null);

    [Fact]
    public void The_models_full_context_when_it_fits_else_the_most_that_does()
    {
        var p = new ServerProfile { Context = 65536 };
        var all = RecommendedSettings.For(p, 262144, Need, 60 * Gb, Array.Empty<SpeedResult>());
        Assert.Equal((0, 0, (bool?)null), (all.Context, all.Sessions, all.SpeedUp));   // 0: the model's own
        Assert.True(all.Differs);
        Assert.Equal("256k", all.Lines[0].Value);
        var some = RecommendedSettings.For(new ServerProfile(), 262144, Need, 25 * Gb, Array.Empty<SpeedResult>());
        Assert.Equal(131072, some.Context);
        Assert.False(RecommendedSettings.For(new ServerProfile { Context = 131072 }, 262144, Need, 25 * Gb, Array.Empty<SpeedResult>()).Differs);
    }

    [Fact]
    public void Your_sessions_stay_unless_they_leave_no_room_for_a_useful_context()
    {
        var two = RecommendedSettings.For(new ServerProfile { Sessions = 2 }, 262144, Need, 30 * Gb, Array.Empty<SpeedResult>());
        Assert.Equal((131072, 2), (two.Context, two.Sessions));
        var tight = RecommendedSettings.For(new ServerProfile { Sessions = 4 }, 262144, Need, 22 * Gb, Array.Empty<SpeedResult>());
        Assert.Equal((32768, 2), (tight.Context, tight.Sessions));
        Assert.True(tight.Lines.Single(l => l.Name == "Sessions").Differs);
        Assert.Empty(RecommendedSettings.For(new ServerProfile(), 262144, Need, 5 * Gb, Array.Empty<SpeedResult>()).Lines);   // nothing fits: nothing to say
        Assert.Empty(RecommendedSettings.For(new ServerProfile(), 262144, Need, null, Array.Empty<SpeedResult>()).Lines);
    }

    [Fact]
    public void The_speed_up_goes_by_what_was_measured_here_with_everything_else_the_same()
    {
        RecommendedSettings For(bool? mtp, params SpeedResult[] s) => RecommendedSettings.For(new ServerProfile { Mtp = mtp }, 0, Need, null, s.Concat(s));
        Assert.False(RecommendedSettings.For(new ServerProfile(), 0, Need, null, new[] { Speed("MTP", 30), Speed("speed-up off", 41) }).Differs);   // one run each
        Assert.Null(For(false, Speed("MTP", 52), Speed("speed-up off", 41)).SpeedUp);
        Assert.True(For(false, Speed("MTP", 52), Speed("speed-up off", 41)).Differs);
        Assert.False(For(true, Speed("MTP", 52), Speed("speed-up off", 41)).Differs);
        var slower = For(null, Speed("MTP", 38), Speed("speed-up off", 41));
        Assert.Equal((false, true), (slower.SpeedUp, slower.Differs));
        Assert.False(For(null, Speed("MTP", 41), Speed("speed-up off", 41.5)).Differs);
        Assert.Empty(For(null, Speed("MTP", 38), Speed("speed-up off", 41, "0.43.0")).Lines);   // another Gufo
        Assert.Empty(For(null, Speed("MTP", 38), Speed("speed-up off", 41, context: 32768)).Lines);
    }

    [Fact]
    public void A_model_moves_to_Gufo_only_when_Gufo_refused_it_before()
    {
        var chosen = new OwnModel { Engine = "llama" };
        Assert.False(OwnModels.NoteGufoVerdict(chosen, null));   // on llama.cpp by choice
        var refused = new OwnModel { Engine = "llama", ToldGufoRuns = true };
        Assert.False(OwnModels.NoteGufoVerdict(refused, "its template"));
        Assert.False(refused.ToldGufoRuns);
        Assert.True(OwnModels.NoteGufoVerdict(refused, null));
        refused.Engine = null;
        Assert.False(OwnModels.NoteGufoVerdict(refused, null));
    }
}
