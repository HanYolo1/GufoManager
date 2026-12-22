using GufoManager.Core.Servers;

namespace GufoManager.Core.Util;

/// <summary>What "Why is it slow?" looks at, read once when the button is pressed.</summary>
/// <param name="Server">The server's name.</param>
/// <param name="Running">Whether it runs now.</param>
/// <param name="Gpu">The GPU now (temperature, power, use), or null when it can't be read.</param>
/// <param name="Power">Windows' power state ("on battery, best power efficiency"), "" when unknown.</param>
/// <param name="Others">Other programs using the GPU now.</param>
/// <param name="ServerBytes">GPU memory the server's process holds now, or null.</param>
/// <param name="Dedicated">The GPU's own memory (on unified memory, its share), or null.</param>
/// <param name="OverWarning">GPU memory past the user's warning.</param>
/// <param name="ContextShare">How much of the context the last request filled (0-1), or null.</param>
/// <param name="SpeedUpOff">The model has a speed-up (MTP) that's turned off.</param>
/// <param name="LastMeasured">HeatNote's explanation of the last speed measurement, or null.</param>
/// <param name="Driver">The AMD driver version, for the "checked" list.</param>
/// <param name="MeasuredDriver">The AMD driver at this model's last speed measurement (0.38.0 driver watch), or null.</param>
/// <param name="MeasuredWhen">When that was ("3 Dec").</param>
/// <param name="Elsewhere">It answers on its port but was started outside Gufo Manager.</param>
/// <param name="Busy">Requests the server is answering now.</param>
/// <param name="Sessions">Sessions the server runs (requests answered at once).</param>
public sealed record SlowFacts(string Server, bool Running, GpuReading? Gpu, string Power, IReadOnlyList<GpuUser> Others,
    long? ServerBytes, long? Dedicated, bool OverWarning, double? ContextShare, bool SpeedUpOff, string? LastMeasured,
    string? Driver, int Busy, int Sessions, string? MeasuredDriver = null, string? MeasuredWhen = null, bool Elsewhere = false);

/// <summary>One likely reason, with what to do and where (a page name, or null).</summary>
public sealed record SlowReason(string Title, string Detail, string? Fix, string? Page)
{
    public override string ToString() => Title;
}

/// <summary>The reasons, most likely first, and what was checked (shown too, so "nothing found" is believable).</summary>
public sealed record SlowReport(IReadOnlyList<SlowReason> Reasons, IReadOnlyList<string> Checked)
{
    public string Summary => Reasons.Count switch
    {
        0 => "Nothing stands out right now.",
        1 => "1 likely reason.",
        var n => $"{n} likely reasons, most likely first.",
    };
}

/// <summary>
/// 0.50.0: "Why is it slow?" on a text server. Puts together what Gufo Manager already reads (GPU heat and power,
/// Windows' power mode, other programs on the GPU, the server's GPU memory against the GPU's own, the context the last
/// request filled, the speed-up, the last speed measurement) into a short list of likely reasons. It only reads and
/// explains: it changes nothing.
/// </summary>
public static class SlowCheck
{
    public static SlowReport Explain(SlowFacts f)
    {
        var reasons = new List<SlowReason>();
        var check = new List<string>();

        if (!f.Running)
        {
            reasons.Add(new($"{f.Server} isn't running", "Apps can't get answers until it starts; the first answer after a start also waits for the model to load.", "Start it", "Server"));
            return new(reasons, new[] { "Whether the server runs" });
        }
        if (f.Elsewhere)
            check.Add("Runs outside Gufo Manager (started elsewhere): its settings here may not be the ones it runs with");

        // The GPU's heat and power.
        if (f.Gpu is { } g)
        {
            var now = string.Join(", ", new[] { g.Hottest is { } h ? $"{h:N0} °C" : null, g.Watts is { } w ? $"{w:N0} W" : null }.OfType<string>());
            check.Add("GPU temperature and power: " + (now.Length > 0 ? "GPU " + now : "not reported"));
            if (g.Hottest is { } t && t >= HeatNote.Hot)
                reasons.Add(new($"The GPU is hot ({t:N0} °C)", "At this heat it slows itself down to cool off.",
                    "Give the PC more air, or measure a quieter power mode under Monitor > Hardware", "Hardware"));
        }
        else check.Add("GPU temperature and power: can't be read on this PC");

        // Windows' power state.
        check.Add("Windows power: " + (f.Power.Length > 0 ? f.Power : "not reported"));
        if (f.Power.Contains("on battery", StringComparison.OrdinalIgnoreCase))
            reasons.Add(new("The PC is on battery", "On battery, Windows and the GPU hold power back, so answers come more slowly.", "Plug it in", null));
        else if (f.Power.Contains("best power efficiency", StringComparison.OrdinalIgnoreCase))
            reasons.Add(new("Windows is set to best power efficiency", "That mode holds the CPU and GPU back.",
                "Pick Balanced or Best performance in Windows' power settings (Armoury Crate's mode matters too)", null));

        // Other programs on the GPU.
        var busy = f.Others.Where(o => o.Percent >= 20).ToList();
        check.Add(f.Others.Count == 0 ? "Other programs on the GPU: none worth naming" : "Other programs on the GPU: " + string.Join(", ", f.Others.Take(4).Select(o => o.Name)));
        if (busy.Count > 0)
            reasons.Add(new($"{string.Join(" and ", busy.Take(2).Select(o => $"{o.Name} ({o.Percent:N0}%)"))} {(busy.Count == 1 ? "is" : "are")} using the GPU",
                "Every program on the GPU shares it; while they're busy, the server answers more slowly.", "Close or pause them while you need speed", null));

        // GPU memory: past the GPU's own share, the rest lives in slower shared memory.
        if (f.ServerBytes is { } sb && f.Dedicated is { } d && d > 0)
        {
            check.Add($"The server's GPU memory: {MemoryPlan.Gb(sb)} of the GPU's own {MemoryPlan.Gb(d)}");
            if (sb > d * 1.02)
                reasons.Add(new("The server doesn't fit in the GPU's own memory",
                    $"It holds {MemoryPlan.Gb(sb)}, more than the GPU's own {MemoryPlan.Gb(d)}; the rest sits in Windows' memory, which is slower to reach.",
                    "Use a smaller context or fewer sessions (Server settings), or a larger GPU share (Settings, GPU memory split)", "Server"));
        }
        else check.Add("The server's GPU memory: not known yet");
        if (f.OverWarning)
            reasons.Add(new("GPU memory is past your warning", "With memory nearly full, the servers and other programs push each other out.",
                "Stop a server you don't need, or lower a context", "Server"));

        // Requests at once.
        check.Add($"Requests being answered now: {f.Busy}");
        if (f.Busy > 1)
            reasons.Add(new($"It's answering {f.Busy} requests at once", $"With {Math.Max(f.Sessions, 1)} session{(f.Sessions == 1 ? "" : "s")}, requests share the speed or wait their turn.",
                "That's expected; give it time, or fewer apps at once", null));

        // Context.
        if (f.ContextShare is { } c)
        {
            check.Add($"Context the last request filled: {Math.Min(c, 1):P0}");
            if (c >= ContextMeter.WarnAt)
                reasons.Add(new($"The last request filled {Math.Min(c, 1):P0} of the context",
                    "A long conversation takes longer to read before each answer, and near the limit it gets cut.",
                    "Start a new conversation in the app, or raise the context (it needs more GPU memory)", "Server"));
        }

        // The speed-up.
        check.Add("Speed-up (MTP): " + (f.SpeedUpOff ? "available but off" : "on, or not available for this model"));
        if (f.SpeedUpOff)
            reasons.Add(new("The speed-up is off", "This model has a speed-up (a draft model guesses ahead) that's turned off.", "Turn it on in the server's settings", "Server"));

        if (f.LastMeasured is { Length: > 0 } m)
            reasons.Add(new("The last speed measurement was slower", m, null, null));
        check.Add("AMD driver: " + (f.Driver ?? "not known") + (f.MeasuredDriver is { } md ? $"; at the last speed measurement: {md}" : ""));
        if (f.Driver is { } driverNow && f.MeasuredDriver is { } then && driverNow != then)
            reasons.Add(new("The AMD driver changed since the last speed measurement",
                $"It was {then}" + (f.MeasuredWhen is { } w ? $" ({w})" : "") + $", and is {driverNow} now. A new driver can be slower (or faster) for the same model.",
                "Measure speed again to compare; if it's slower, going back to the earlier driver shows whether it is the cause", null));

        return new(reasons, check);
    }
}
