using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using GufoManager.App.ViewModels;
using Application = System.Windows.Application;

namespace GufoManager.App.Services;

/// <summary>The notification-area icon: open the window, start/stop the text server, quit.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _serverItem;
    private readonly Icon _baseIcon;
    private readonly Dictionary<StatusTone, Icon> _icons = new();
    private StatusTone? _shown;

    public event Action? OpenRequested;
    public event Action? ToggleServerRequested;
    public event Action? CheckUpdatesRequested;
    public event Action? QuitRequested;

    public TrayIcon()
    {
        var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/gufo.ico"))!.Stream;
        _baseIcon = new Icon(stream, SystemInformation.SmallIconSize);
        _icon = new NotifyIcon
        {
            Icon = _baseIcon,
            Text = "Gufo Manager",
            Visible = true,
        };
        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem("Open Gufo Manager", null, (_, _) => OpenRequested?.Invoke()) { Font = new System.Drawing.Font(menu.Font, System.Drawing.FontStyle.Bold) };
        _serverItem = new ToolStripMenuItem("Start the text server", null, (_, _) => ToggleServerRequested?.Invoke());
        menu.Items.Add(open);
        menu.Items.Add(_serverItem);
        menu.Items.Add(new ToolStripMenuItem("Check for Gufo updates", null, (_, _) => CheckUpdatesRequested?.Invoke()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Quit", null, (_, _) => QuitRequested?.Invoke()));
        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => OpenRequested?.Invoke();
        _icon.BalloonTipClicked += (_, _) => OpenRequested?.Invoke();
    }

    /// <summary>Updates the tooltip, the server menu item and the dot on the owl (the header's colours).</summary>
    public void SetStatus(string tooltip, bool serverRunning, StatusTone tone)
    {
        _icon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
        _serverItem.Text = serverRunning ? "Stop the text server" : "Start the text server";
        if (_shown == tone) return;
        _shown = tone;
        _icon.Icon = IconFor(tone);
    }

    /// <summary>Raised when the status icon couldn't be drawn (the plain owl is shown instead).</summary>
    public event Action<Exception>? IconFailed;

    /// <summary>
    /// The owl with a status dot in the lower right; stopped shows the plain owl. Drawn with WPF,
    /// whose icon decoder reads every size in gufo.ico (System.Drawing can't read the PNG-compressed ones).
    /// </summary>
    private Icon IconFor(StatusTone tone)
    {
        if (tone == StatusTone.Off) return _baseIcon;
        if (_icons.TryGetValue(tone, out var cached)) return cached;
        try
        {
            var c = tone switch { StatusTone.Good => ToneToBrush.Good.Color, StatusTone.Busy => ToneToBrush.Busy.Color, _ => ToneToBrush.Bad.Color };
            int size = _baseIcon.Width;
            var png = DrawWithDot(size, c);
            using var ms = new MemoryStream(png);
            using var bmp = new Bitmap(ms);
            var h = bmp.GetHicon();
            var icon = (Icon)Icon.FromHandle(h).Clone();
            DestroyIcon(h);
            _icons[tone] = icon;
            return icon;
        }
        catch (Exception e)
        {
            IconFailed?.Invoke(e);
            _icons[tone] = _baseIcon;
            return _baseIcon;
        }
    }

    /// <summary>The owl at <paramref name="size"/> pixels with a dot of the given colour, as PNG bytes.</summary>
    public static byte[] DrawWithDot(int size, System.Windows.Media.Color color)
    {
        using var s = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/gufo.ico"))!.Stream;
        var frames = new System.Windows.Media.Imaging.IconBitmapDecoder(s, System.Windows.Media.Imaging.BitmapCreateOptions.None,
            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames;
        var frame = frames.OrderBy(f => f.PixelWidth >= size ? f.PixelWidth - size : 10000 + size - f.PixelWidth).First();
        var visual = new System.Windows.Media.DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(frame, new System.Windows.Rect(0, 0, size, size));
            double d = size * 0.5, r = Math.Max(1, size / 16.0);
            var center = new System.Windows.Point(size - d / 2 - r / 2, size - d / 2 - r / 2);
            dc.DrawEllipse(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(20, 23, 28)), null, center, (d + r) / 2, (d + r) / 2);
            dc.DrawEllipse(new System.Windows.Media.SolidColorBrush(color), null, center, (d - r) / 2, (d - r) / 2);
        }
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(size, size, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        rtb.Render(visual);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using var outStream = new MemoryStream();
        enc.Save(outStream);
        return outStream.ToArray();
    }
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr handle);

    public void ShowNotification(string title, string text) =>
        _icon.ShowBalloonTip(5000, title, text, ToolTipIcon.None);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        foreach (var i in _icons.Values.Distinct()) if (i != _baseIcon) i.Dispose();
        _baseIcon.Dispose();
    }
}
