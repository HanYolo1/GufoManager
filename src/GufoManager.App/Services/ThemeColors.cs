using System.Windows;
using System.Windows.Media;

namespace GufoManager.App.Services;

/// <summary>
/// 0.41.1: colours that differ between the light and dark themes. In light mode the top and bottom bars take light
/// colours instead of staying near-black, and secondary text and the "Used by" badge get darker, to reach 4.5:1 on the
/// tinted window. A contrast theme wins (Accessible); the dark theme keeps App.xaml's own colours.
/// </summary>
public static class ThemeColors
{
    private static readonly (string Key, Color Light)[] LightColors =
    {
        ("HeaderBackground", Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)),
        ("HeaderText", Color.FromRgb(0x1A, 0x1A, 0x1A)),
        ("HeaderSubtext", Color.FromRgb(0x55, 0x58, 0x5E)),
        ("HeaderLine", Color.FromArgb(0x24, 0, 0, 0)),
        ("HeaderButtonBackground", Color.FromArgb(0x0A, 0, 0, 0)),
        ("HeaderButtonBorder", Color.FromArgb(0x33, 0, 0, 0)),
        ("HeaderButtonHover", Color.FromArgb(0x16, 0, 0, 0)),
        ("HeaderButtonPressed", Color.FromArgb(0x06, 0, 0, 0)),
        ("UsedByText", Color.FromRgb(0x0B, 0x5A, 0x0B)),
        ("TextFillColorSecondaryBrush", Color.FromRgb(0x58, 0x5A, 0x52)),
    };

    private static Dictionary<string, object?>? _dark;

    /// <summary>The window draws light: Fluent's primary text is dark.</summary>
    public static bool IsLight =>
        Application.Current?.TryFindResource("TextFillColorPrimaryBrush") is SolidColorBrush { Color: var c } && Luminance(c) < 0.5;

    public static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    /// <summary>Applies the colours now and again when Windows' theme or a contrast theme changes.</summary>
    public static void Watch(ResourceDictionary r)
    {
        Apply(r);
        Accessible.Changed += () => Apply(r);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) =>
            Application.Current?.Dispatcher.BeginInvoke(() => Apply(r), System.Windows.Threading.DispatcherPriority.Background);
    }

    public static void Apply(ResourceDictionary r)
    {
        // What the dark theme uses: App.xaml's value, or nothing (TextFillColorSecondaryBrush then comes from Fluent).
        _dark ??= LightColors.ToDictionary(l => l.Key, l => r.Contains(l.Key) ? r[l.Key] : null);
        if (Accessible.IsOn) { r.Remove("TextFillColorSecondaryBrush"); return; }   // Accessible has set the rest
        // Read Fluent's own brush, not this override, to tell the theme.
        r.Remove("TextFillColorSecondaryBrush");
        bool light = IsLight;
        foreach (var (key, color) in LightColors)
        {
            if (light) { var b = new SolidColorBrush(color); b.Freeze(); r[key] = b; }
            else if (_dark[key] is { } v) r[key] = v;
            else r.Remove(key);
        }
    }
}
