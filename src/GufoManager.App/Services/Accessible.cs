using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GufoManager.App.Services;

/// <summary>
/// 0.16.0: while a Windows contrast theme is on, the app's own colours (the accent, the dark header, status dots,
/// chart bars) give way to the theme's colours, and switch back when it's turned off. Fluent's controls follow the
/// theme by themselves once the app's accent overrides are out of the way.
/// </summary>
public static class Accessible
{
    /// <summary>A contrast theme is on (or, for checking the look, GUFOMANAGER_CONTRAST=1 says to act as if).</summary>
    public static bool IsOn => SystemParameters.HighContrast || Forced;

    private static readonly bool Forced = Environment.GetEnvironmentVariable("GUFOMANAGER_CONTRAST") == "1";

    /// <summary>Raised after the colours were swapped (the theme was turned on or off while the app runs).</summary>
    public static event Action? Changed;

    // Accent fills the app sets over Fluent's: in a contrast theme, the theme's highlight.
    private static readonly string[] Fills =
    {
        "AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush", "AccentFillColorTertiaryBrush",
        "AccentButtonBackground", "AccentButtonBackgroundPointerOver", "AccentButtonBackgroundPressed",
        "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundFillCheckedPressed",
        "CheckBoxCheckBackgroundStrokeChecked", "CheckBoxCheckBackgroundStrokeCheckedPointerOver", "CheckBoxCheckBackgroundStrokeCheckedPressed",
        "ToggleButtonBackgroundChecked", "ToggleButtonBackgroundCheckedPointerOver", "ToggleButtonBackgroundCheckedPressed",
        "ProgressBarForeground",
    };

    // Text on those fills: the theme's highlighted text.
    private static readonly string[] OnFills =
    {
        "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed", "TextOnAccentFillColorPrimaryBrush",
        "CheckBoxCheckGlyphForeground", "CheckBoxCheckGlyphForegroundPressed", "ToggleButtonForegroundChecked", "ToggleButtonForegroundCheckedPressed",
    };

    // The app's own brushes (App.xaml): the theme's window, text and line colours.
    private static readonly (string Key, Func<Brush> Brush)[] Own =
    {
        ("HeaderBackground", () => SystemColors.WindowBrush),
        ("HeaderText", () => SystemColors.WindowTextBrush),
        ("HeaderSubtext", () => SystemColors.WindowTextBrush),
        ("HeaderLine", () => SystemColors.WindowTextBrush),
        ("HeaderButtonBackground", () => SystemColors.WindowBrush),
        ("HeaderButtonBorder", () => SystemColors.WindowTextBrush),
        ("HeaderButtonHover", () => SystemColors.WindowBrush),
        ("HeaderButtonPressed", () => SystemColors.WindowBrush),
        ("WarnLine", () => SystemColors.HighlightBrush),
        ("UsedByBackground", () => SystemColors.WindowBrush),
        ("UsedByText", () => SystemColors.WindowTextBrush),
    };

    private static Dictionary<string, object>? _original;

    /// <summary>Applies the colours for the current theme to the app's resources and follows later changes.</summary>
    public static void Watch(ResourceDictionary resources)
    {
        Apply(resources);
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(SystemParameters.HighContrast)) return;
            Application.Current?.Dispatcher.BeginInvoke(() => { Apply(resources); Changed?.Invoke(); });
        };
    }

    public static void Apply(ResourceDictionary r)
    {
        var keys = Fills.Concat(OnFills).Concat(Own.Select(o => o.Key)).ToList();
        _original ??= keys.Where(r.Contains).ToDictionary(k => k, k => r[k]);
        foreach (var k in keys)
        {
            if (!IsOn) { if (_original.TryGetValue(k, out var v)) r[k] = v; continue; }
            r[k] = Fills.Contains(k) ? SystemColors.HighlightBrush
                 : OnFills.Contains(k) ? SystemColors.HighlightTextBrush
                 : Own.First(o => o.Key == k).Brush();
        }
    }

    /// <summary>A status dot in a contrast theme: the theme's text colour (the words beside it carry the status).</summary>
    public static Brush Status(Brush normal) => IsOn ? SystemColors.WindowTextBrush : normal;

    /// <summary>
    /// A series colour (chart bars, memory segments) in a contrast theme: the highlight for the first, the text colour
    /// for the second, and so on, so neighbours differ; their labels say which is which.
    /// </summary>
    public static Brush Series(Brush normal, int index) =>
        !IsOn ? normal : index % 2 == 0 ? SystemColors.HighlightBrush : SystemColors.WindowTextBrush;

    /// <summary>Esc closes the app's own dialogs (not the main window): the same as their Cancel, Later or close button.</summary>
    public static void EscClosesDialogs() =>
        EventManager.RegisterClassHandler(typeof(Window), UIElement.KeyDownEvent, new KeyEventHandler((s, e) =>
        {
            if (e.Key != Key.Escape || e.Handled || s is not Window w || w == Application.Current?.MainWindow) return;
            if (HasCancel(w)) return; // its Cancel button answers Esc already
            if (Keyboard.FocusedElement is DependencyObject f && (f is ComboBox { IsDropDownOpen: true } || FindParent<ComboBox>(f) is { IsDropDownOpen: true })) return;
            w.Close();
            e.Handled = true;
        }));

    /// <summary>
    /// An expander's toggle (the part Tab and Narrator reach) takes the expander's AutomationProperties.Name: its header
    /// is a panel (title and summary), which Windows doesn't read, so the toggle would otherwise be a nameless button.
    /// </summary>
    public static void NameExpanderToggles() =>
        EventManager.RegisterClassHandler(typeof(Expander), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is not Expander x || System.Windows.Automation.AutomationProperties.GetName(x) is not { Length: > 0 } name) return;
            x.ApplyTemplate();
            var toggle = FindChild<System.Windows.Controls.Primitives.ToggleButton>(x);
            if (toggle is not null && string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(toggle)))
                System.Windows.Automation.AutomationProperties.SetName(toggle, name);
        }));

    private static T? FindChild<T>(DependencyObject d) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) return t;
            if (FindChild<T>(c) is { } found) return found;
        }
        return null;
    }

    private static bool HasCancel(DependencyObject d)
    {
        if (d is Button { IsCancel: true }) return true;
        foreach (var c in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
            if (HasCancel(c)) return true;
        return false;
    }

    private static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        for (var p = VisualTreeHelper.GetParent(d); p is not null; p = VisualTreeHelper.GetParent(p))
            if (p is T t) return t;
        return null;
    }
}
