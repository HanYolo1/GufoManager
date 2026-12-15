using Microsoft.Win32;

namespace GufoManager.Core.Util;

/// <summary>What the memory split advisor says: the current split, and whether it suits the servers.</summary>
public sealed record SplitAdvice(string Current, string Verdict, long? SuggestBytes);

/// <summary>
/// 0.40.0: the memory split between the GPU and Windows on a PC with unified memory (Strix Halo), read from Windows,
/// and advice for the servers as they were measured. Gufo Manager never changes the split: that's a BIOS, AMD
/// Software or Armoury Crate setting, applied at restart.
/// </summary>
public static class MemorySplit
{
    /// <summary>The sizes such PCs usually offer for the GPU's share, in GB.</summary>
    public static readonly int[] OptionsGb = { 16, 24, 32, 48, 64, 96 };

    /// <summary>Windows keeps at least this much for itself in a suggestion.</summary>
    public const long MinWindows = 16L << 30;

    /// <summary>The GPU's own share (the carve-out), as Windows keeps it for an AMD adapter; null when unknown.</summary>
    public static long? ReadDedicated()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls is null) return null;
            long? best = null;
            foreach (var name in cls.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)))
            {
                using var k = cls.OpenSubKey(name);
                if (k is null) continue;
                var provider = k.GetValue("ProviderName") as string ?? "";
                if (!provider.Contains("Advanced Micro Devices", StringComparison.OrdinalIgnoreCase)) continue;
                long b = k.GetValue("HardwareInformation.qwMemorySize") switch
                {
                    long l => l,
                    byte[] { Length: 8 } raw => BitConverter.ToInt64(raw, 0),   // some drivers store it as REG_BINARY
                    _ => 0,
                };
                if (b > 0 && (best is null || b > best)) best = b;
            }
            return best;
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The memory Windows has for itself (what's left after the GPU's share).</summary>
    public static long WindowsMemory() => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

    /// <param name="dedicated">The GPU's own share in bytes (0 when unknown).</param>
    /// <param name="windows">The memory Windows has.</param>
    /// <param name="needs">Each server that runs, with the GPU memory it used when it last ran here.</param>
    /// <param name="unmeasured">How many such servers haven't run here yet.</param>
    public static SplitAdvice Advise(long dedicated, long windows, IReadOnlyList<(string Name, long Bytes)> needs, int unmeasured)
    {
        static string Gb(long b) => MemoryPlan.Gb(b);
        if (dedicated <= 0) return new("Windows doesn't say how much memory the GPU has to itself on this PC.", "", null);
        var total = dedicated + windows;
        var borrow = windows / 2;
        var current = $"The GPU has {Gb(dedicated)} to itself and can borrow up to {Gb(borrow)} more from Windows, which has {Gb(windows)}.";
        var need = needs.Sum(n => n.Bytes);
        var left = unmeasured == 1 ? " (1 server hasn't run here yet, so it's left out.)"
                 : unmeasured > 1 ? $" ({unmeasured} servers haven't run here yet, so they're left out.)" : "";
        if (need <= 0)
            return new(current, "Once your servers have run, Gufo Manager can say whether this split suits them." + left, null);

        long? Smallest(long atLeast) => OptionsGb.Select(g => (long)g << 30).Where(b => b >= atLeast && total - b >= MinWindows).Cast<long?>().FirstOrDefault();
        var uses = $"Your servers use about {Gb(need)}";

        if (need > dedicated * 9 / 10)
        {
            var s = Smallest(need + need * 15 / 100);
            var why = need > dedicated + borrow
                ? $"{uses}, more than the GPU can reach ({Gb(dedicated + borrow)})."
                : $"{uses}, close to or past the GPU's own {Gb(dedicated)}: the rest comes out of Windows' share, which Windows needs too.";
            return new(current, why + (s is { } x && x > dedicated
                ? $" A {Gb(x)} GPU share fits them with room and leaves Windows {Gb(total - x)}."
                : " No larger GPU share leaves Windows enough; a smaller model or fewer servers would fit better.") + left, s);
        }

        var smaller = Smallest(Math.Max(need + need / 4, MinWindows));
        if (smaller is { } sm && sm < dedicated && total - sm - windows >= 8L << 30)
            return new(current, $"{uses} of the GPU's {Gb(dedicated)}. A {Gb(sm)} GPU share would still fit them with room and give Windows " +
                                $"{Gb(total - sm)} instead of {Gb(windows)}: worth it if Windows or other programs run short of memory. " +
                                "Larger models later would need the room back." + left, sm);
        return new(current, $"This split suits your servers: they use about {Gb(need)} of the GPU's {Gb(dedicated)}." + left, null);
    }
}
