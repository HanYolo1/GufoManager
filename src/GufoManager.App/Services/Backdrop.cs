using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace GufoManager.App.Services;

/// <summary>
/// 0.59.2: the window's material and theme. WPF's Fluent theme gives windows Mica; Gufo Manager's main window takes Mica
/// Alt instead (a stronger tint of the wallpaper), with the pages on Windows 11's layer fill as in Windows' own Settings.
/// Windows 10, and Windows 11 with transparency effects off, draw it solid. For comparing looks, the test switch
/// GUFOMANAGER_BACKDROP picks "mica", "mica-alt" or "acrylic".
/// </summary>
public static class Backdrop
{
    private static readonly string Choice = (Environment.GetEnvironmentVariable("GUFOMANAGER_BACKDROP") ?? "mica-alt").Trim().ToLowerInvariant();
    private static readonly List<Window> Windows = new();

    /// <summary>Acrylic shows through the pages as well; the other materials keep the pages on their layer.</summary>
    public static Visibility PageLayerVisibility => Choice == "acrylic" ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>DWMWA_SYSTEMBACKDROP_TYPE needs Windows 11 22H2 (build 22621); WPF keeps its own Mica before it.</summary>
    private static bool Supported => Environment.OSVersion.Version.Build >= 22621;

    public static void Register(Window w)
    {
        if (!Supported || Type == 0) return;
        Windows.Add(w);
        // After WPF sets Mica (on load), and again when Windows' theme changes, since WPF sets it once more then.
        w.Loaded += (_, _) => Refresh();
        w.ContentRendered += (_, _) => Apply(w);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => Refresh();
    }

    private static int Type => Choice switch { "mica-alt" or "tabbed" => 4, "acrylic" => 3, _ => 0 };

    /// <summary>Sets the material again, after WPF has set its own (it does on load and when the theme changes).</summary>
    public static void Refresh()
    {
        foreach (var w in Windows) w.Dispatcher.BeginInvoke(() => Apply(w), System.Windows.Threading.DispatcherPriority.Background);
    }

    private static void Apply(Window w)
    {
        int type = Type;
        var h = new WindowInteropHelper(w).Handle;
        if (h != IntPtr.Zero) _ = DwmSetWindowAttribute(h, 38, ref type, sizeof(int));
    }

    /// <summary>0.59.2: Light, Dark or "System" (follow Windows). GUFOMANAGER_THEME, for checking the look, wins.</summary>
    public static void SetTheme(string? theme)
    {
        if (Environment.GetEnvironmentVariable("GUFOMANAGER_THEME") is "Light" or "Dark") return;
        var mode = theme is "Light" or "Dark" ? theme : "System";
#pragma warning disable WPF0001 // ThemeMode is marked experimental
        if (Application.Current is not { } app || app.ThemeMode.Value == mode) return;
        app.ThemeMode = new ThemeMode(mode);
#pragma warning restore WPF0001
        ThemeColors.Apply(app.Resources);
        Refresh();
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
