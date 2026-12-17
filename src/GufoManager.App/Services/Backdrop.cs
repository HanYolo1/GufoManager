using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace GufoManager.App.Services;

/// <summary>
/// Backdrop preview (not released). WPF's Fluent theme already gives the window Windows 11's Mica. The test switch
/// GUFOMANAGER_BACKDROP picks another system material to compare: "mica-alt" (Mica Alt, a stronger tint of the
/// wallpaper, as in tabbed apps) or "acrylic" (a blurred see-through, as in menus). Windows 10, and Windows 11 with
/// transparency effects off, draw them solid. Unset: nothing changes.
/// </summary>
public static class Backdrop
{
    private static readonly string Choice = (Environment.GetEnvironmentVariable("GUFOMANAGER_BACKDROP") ?? "").Trim().ToLowerInvariant();

    /// <summary>Acrylic shows through the pages as well; the other materials keep the pages on their layer.</summary>
    public static Visibility PageLayerVisibility => Choice == "acrylic" ? Visibility.Collapsed : Visibility.Visible;

    public static void Register(Window w)
    {
        int type = Choice switch { "mica-alt" or "tabbed" => 4, "acrylic" => 3, _ => 0 };
        if (type == 0) return;
        // After WPF sets Mica (on load), and again when the theme changes, since WPF sets it once more then.
        void Apply() { var h = new WindowInteropHelper(w).Handle; if (h != IntPtr.Zero) _ = DwmSetWindowAttribute(h, 38, ref type, sizeof(int)); }
        w.Loaded += (_, _) => w.Dispatcher.BeginInvoke(Apply, System.Windows.Threading.DispatcherPriority.Background);
        w.ContentRendered += (_, _) => Apply();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => w.Dispatcher.BeginInvoke(Apply, System.Windows.Threading.DispatcherPriority.Background);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
