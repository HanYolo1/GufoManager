namespace GufoManager.Core.Util;

/// <summary>How many columns of settings fit across a page (the app's ResponsiveColumns panel uses it).</summary>
public static class ColumnLayout
{
    /// <summary>
    /// As many columns of at least <paramref name="minColumn"/> as fit in <paramref name="width"/> with
    /// <paramref name="gap"/> between them, at most <paramref name="max"/> and no more than there are items; always at least one.
    /// </summary>
    public static int Columns(double width, double minColumn, double gap, int max, int items)
    {
        int cap = Math.Max(1, Math.Min(max, items));
        if (double.IsInfinity(width) || double.IsNaN(width)) return cap;
        int fit = (int)Math.Floor((width + gap) / (minColumn + gap));
        return Math.Clamp(fit, 1, cap);
    }
}
