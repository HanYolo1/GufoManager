using GufoManager.Core.Util;

namespace GufoManager.Core.Servers;

/// <summary>One recommended setting, with its reason. <see cref="Differs"/>: it isn't what's set now.</summary>
public sealed record RecommendedLine(string Name, string Value, string Reason, bool Differs);

/// <summary>
/// "Recommended for this PC": context, sessions and speed-up for a model, from Gufo's defaults, the GPU memory here and
/// speeds measured here. Nothing is sent anywhere, and nothing changes until the user takes it.
/// </summary>
/// <param name="Context">Tokens; 0 for the model's own (Gufo's default).</param>
/// <param name="SpeedUp">Null for Gufo's choice.</param>
public sealed record RecommendedSettings(int Context, int Sessions, bool? SpeedUp, IReadOnlyList<RecommendedLine> Lines)
{
    public bool Differs => Lines.Any(l => l.Differs);

    /// <summary>Below this a coding agent or a long chat runs out quickly, so sessions give way first.</summary>
    private const long SmallestUseful = 32768;

    /// <param name="modelContext">The model's own context; 0 when not known.</param>
    /// <param name="need">GPU bytes for a context and sessions; null when it can't be worked out.</param>
    /// <param name="room">GPU bytes there are for it; null when not known.</param>
    /// <param name="speeds">Speeds measured here for this model.</param>
    public static RecommendedSettings For(ServerProfile p, long modelContext, Func<long, int, long?> need, long? room, IEnumerable<SpeedResult> speeds)
    {
        var lines = new List<RecommendedLine>();
        int context = p.Context, sessions = p.Sessions;
        if (modelContext > 0 && room is { } r && need(modelContext, 1) is not null)
        {
            var sizes = ContextMemory.TableContexts(modelContext, 0).OrderByDescending(c => c).ToList();
            bool Fits(long c, int n) => need(c, n) is { } b && b <= r;
            int set = new MemoryShape(0, p.Sessions).SessionsOrDefault, use = set;
            long useful = Math.Min(SmallestUseful, modelContext);
            while (use > 1 && !Fits(useful, use)) use--;
            var best = sizes.FirstOrDefault(c => Fits(c, use));
            if (best > 0)
            {
                context = best == modelContext ? 0 : (int)best;
                long now = ContextMemory.EffectiveContext(p.Context, modelContext);
                lines.Add(new("Context", ContextMemory.ContextLabel(best),
                    (p.Context > 0 && now < best && use == set ? $"You chose {ContextMemory.ContextLabel(now)}, which fits too. " : "")
                    + (best == modelContext ? "The model's full context fits" : "The most that fits") + $" the GPU memory left beside its groups' other models (about {MemoryPlan.Gb(need(best, use)!.Value)}).", now != best));
                if (use != set) sessions = use;
                lines.Add(new("Sessions", use.ToString(System.Globalization.CultureInfo.CurrentCulture),
                    use != set ? $"{set} at once don't leave room for a useful context." : use == 1 ? "One request at a time; others wait their turn." : $"What you set; {use} requests at once fit.", use != set));
            }
        }
        var speedUp = p.Mtp;
        var latest = speeds.Where(s => s.TokensPerSecond > 0).OrderByDescending(s => s.Time).ToList();
        // Runs that differ only in the speed-up: another Gufo, context or session count would explain a difference too.
        if (latest.FirstOrDefault(s => !Off(s) && latest.Any(o => Off(o) && Comparable(o, s))) is { } newest)
        {
            var same = latest.Where(s => Comparable(s, newest)).ToLookup(Off, s => s.TokensPerSecond);
            double on = Middle(same[false]), off = Middle(same[true]), gain = on / off - 1;
            var with = $"{on:0} tokens/s with it, {off:0} without, measured here";
            // Speeds vary a little from run to run, so one run each says too little.
            if (same[false].Count() < 2 || same[true].Count() < 2) lines.Add(new("Speed-up", p.Mtp == false ? "Off" : "On", with + ". Measure each once more to be sure.", false));
            else if (gain > 0.05) { if (p.Mtp == false) speedUp = null; lines.Add(new("Speed-up", "On", with + ".", p.Mtp == false)); }
            else if (gain < -0.05) { speedUp = false; lines.Add(new("Speed-up", "Off", with + ".", p.Mtp != false)); }
            else lines.Add(new("Speed-up", p.Mtp == false ? "Off" : "On", "No clear difference: " + with + ".", false));
        }
        return new(context, sessions, speedUp, lines);
    }

    private static double Middle(IEnumerable<double> values)
    {
        var v = values.Order().ToList();
        return v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
    }

    private static bool Off(SpeedResult s) => s.MtpSource.Equals("speed-up off", StringComparison.OrdinalIgnoreCase);
    private static bool Comparable(SpeedResult a, SpeedResult b) =>
        a.GufoVersion == b.GufoVersion && a.Context == b.Context && a.Sessions == b.Sessions && a.Quantization == b.Quantization && a.Power == b.Power;
}
