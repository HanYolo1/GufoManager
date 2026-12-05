namespace GufoManager.Core.Util;

/// <summary>A window's position and size in device-independent pixels.</summary>
public sealed record WindowBounds(double Left, double Top, double Width, double Height, bool Maximized = false)
{
    [System.Text.Json.Serialization.JsonIgnore] public double Right => Left + Width;
    [System.Text.Json.Serialization.JsonIgnore] public double Bottom => Top + Height;
}

/// <summary>Where to put the main window so it is fully on a screen, title bar included.</summary>
public static class WindowFit
{
    /// <summary>
    /// The saved bounds, if they still overlap one of the screens' work areas, moved and shrunk
    /// to fit inside it; otherwise the preferred size (shrunk to fit) centred on the primary
    /// work area. Work areas exclude the taskbar.
    /// </summary>
    public static WindowBounds Place(WindowBounds? saved, IReadOnlyList<WindowBounds> workAreas,
                                     double preferredWidth, double preferredHeight, double minWidth, double minHeight)
    {
        var primary = workAreas[0];
        if (saved is { Width: > 0, Height: > 0 })
        {
            // The screen the saved window overlaps most (screens can be unplugged or rearranged).
            var best = workAreas.Select(a => (a, overlap: Overlap(saved, a))).OrderByDescending(x => x.overlap).First();
            if (best.overlap > 0) return Fit(saved, best.a, minWidth, minHeight);
        }
        var w = Math.Max(Math.Min(preferredWidth, primary.Width - 24), Math.Min(minWidth, primary.Width));
        var h = Math.Max(Math.Min(preferredHeight, primary.Height - 24), Math.Min(minHeight, primary.Height));
        return new WindowBounds(primary.Left + (primary.Width - w) / 2, primary.Top + (primary.Height - h) / 2, w, h);
    }

    /// <summary>
    /// For a window already shown: null when it lies inside the work area (give or take <paramref name="slack"/>,
    /// since Windows counts its invisible resize borders as part of the window); otherwise the window moved, and
    /// shrunk if it is larger, to fit inside. Any units, as long as both use the same.
    /// </summary>
    public static WindowBounds? Inside(WindowBounds window, WindowBounds area, double slack = 24)
    {
        if (window.Left >= area.Left - slack && window.Top >= area.Top - slack &&
            window.Right <= area.Right + slack && window.Bottom <= area.Bottom + slack) return null;
        var w = Math.Min(window.Width, area.Width);
        var h = Math.Min(window.Height, area.Height);
        return new WindowBounds(Math.Clamp(window.Left, area.Left, area.Right - w), Math.Clamp(window.Top, area.Top, area.Bottom - h), w, h);
    }

    private static WindowBounds Fit(WindowBounds b, WindowBounds area, double minWidth, double minHeight)
    {
        var w = Math.Min(Math.Max(b.Width, Math.Min(minWidth, area.Width)), area.Width);
        var h = Math.Min(Math.Max(b.Height, Math.Min(minHeight, area.Height)), area.Height);
        var left = Math.Clamp(b.Left, area.Left, area.Right - w);
        var top = Math.Clamp(b.Top, area.Top, area.Bottom - h);
        return new WindowBounds(left, top, w, h, b.Maximized);
    }

    private static double Overlap(WindowBounds a, WindowBounds b) =>
        Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left)) *
        Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top));
}