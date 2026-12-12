using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using GufoManager.App.ViewModels;
using Application = System.Windows.Application;

namespace GufoManager.App.Services;

/// <summary>
/// One server in the tray menu: "Text · Qwen4 35B-A3B · Running" with Start or Stop (null when Gufo Manager
/// can't, e.g. a server started elsewhere), Copy base URL, and Show in Gufo Manager.
/// </summary>
public sealed record TrayServer(string Title, string State, StatusTone Tone, string? ToggleText, Action Toggle, string BaseUrl, Action Show);

/// <summary>A task profile in the tray menu's "Profiles" submenu (ticked when it's what runs now).</summary>
public sealed record TrayProfile(string Name, bool IsActive, Action Switch);

/// <summary>The notification-area icon: open the window, each server with Start/Stop, check for updates, quit.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly List<ToolStripItem> _serverItems = new();
    private readonly Icon _baseIcon;
    private readonly Dictionary<StatusTone, Icon> _icons = new();
    private readonly Dictionary<StatusTone, Bitmap> _dots = new();
    private StatusTone? _shown;

    public event Action? OpenRequested;
    /// <summary>A click on the last notification (opens the page it's about).</summary>
    public event Action? NotificationClicked;
    public event Action? CheckUpdatesRequested;
    /// <summary>"Stop all servers..." in the menu (shown while a server is listed).</summary>
    public event Action? StopAllRequested;
    public event Action? QuitRequested;

    /// <summary>The servers to list, asked for each time the menu opens.</summary>
    public Func<IReadOnlyList<TrayServer>>? Servers { get; set; }

    /// <summary>The task profiles, asked for each time the menu opens.</summary>
    public Func<IReadOnlyList<TrayProfile>>? Profiles { get; set; }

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
        _menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem("Open Gufo Manager", null, (_, _) => OpenRequested?.Invoke()) { Font = new System.Drawing.Font(_menu.Font, System.Drawing.FontStyle.Bold) };
        _menu.Items.Add(open);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ToolStripMenuItem("Check for Gufo updates", null, (_, _) => CheckUpdatesRequested?.Invoke()));
        _menu.Items.Add(new ToolStripMenuItem("Quit", null, (_, _) => QuitRequested?.Invoke()));
        _menu.Opening += (_, _) => FillServers();
        _icon.ContextMenuStrip = _menu;
        _icon.DoubleClick += (_, _) => OpenRequested?.Invoke();
        _icon.BalloonTipClicked += (_, _) => NotificationClicked?.Invoke();
    }

    /// <summary>Puts the current servers between "Open Gufo Manager" and the separator above "Check for Gufo updates".</summary>
    private void FillServers()
    {
        foreach (var i in _serverItems) { _menu.Items.Remove(i); i.Dispose(); }
        _serverItems.Clear();
        IReadOnlyList<TrayServer> servers;
        try { servers = Servers?.Invoke() ?? Array.Empty<TrayServer>(); }
        catch (Exception) { servers = Array.Empty<TrayServer>(); }
        int at = 1;
        foreach (var s in servers)
        {
            var item = new ToolStripMenuItem($"{s.Title}  ·  {s.State}") { Image = Dot(s.Tone) };
            if (s.ToggleText is { } t) item.DropDownItems.Add(new ToolStripMenuItem(t, null, (_, _) => s.Toggle()));
            item.DropDownItems.Add(new ToolStripMenuItem("Copy base URL", null, (_, _) => Shell.Copy(s.BaseUrl)));
            item.DropDownItems.Add(new ToolStripMenuItem("Show in Gufo Manager", null, (_, _) => s.Show()));
            _menu.Items.Insert(at++, item);
            _serverItems.Add(item);
        }
        IReadOnlyList<TrayProfile> profiles;
        try { profiles = Profiles?.Invoke() ?? Array.Empty<TrayProfile>(); }
        catch (Exception) { profiles = Array.Empty<TrayProfile>(); }
        if (profiles.Count > 0)
        {
            var menu = new ToolStripMenuItem("Profiles");
            foreach (var p in profiles)
                menu.DropDownItems.Add(new ToolStripMenuItem(p.Name, null, (_, _) => p.Switch()) { Checked = p.IsActive });
            _menu.Items.Insert(at++, menu);
            _serverItems.Add(menu);
        }
        if (servers.Count > 0)
        {
            var stopAll = new ToolStripMenuItem("Stop all servers...", null, (_, _) => StopAllRequested?.Invoke());
            _menu.Items.Insert(at++, stopAll);
            _serverItems.Add(stopAll);
        }
        if (servers.Count > 0)
        {
            var sep = new ToolStripSeparator();
            _menu.Items.Insert(1, sep);   // between "Open Gufo Manager" and the servers
            _serverItems.Add(sep);
        }
    }

    /// <summary>A small coloured dot for a server's menu item (grey when stopped).</summary>
    private Bitmap Dot(StatusTone tone)
    {
        if (_dots.TryGetValue(tone, out var b)) return b;
        var c = tone switch { StatusTone.Good => ToneToBrush.Good.Color, StatusTone.Busy => ToneToBrush.Busy.Color, StatusTone.Bad => ToneToBrush.Bad.Color, _ => System.Windows.Media.Color.FromRgb(140, 146, 156) };
        int size = Math.Max(12, SystemInformation.SmallIconSize.Width);
        b = new Bitmap(size, size);
        using (var g = Graphics.FromImage(b))
        using (var brush = new SolidBrush(System.Drawing.Color.FromArgb(c.R, c.G, c.B)))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float d = size * 0.5f;
            g.FillEllipse(brush, (size - d) / 2, (size - d) / 2, d, d);
        }
        _dots[tone] = b;
        return b;
    }

    /// <summary>Updates the tooltip and the dot on the owl (the header's colours).</summary>
    public void SetStatus(string tooltip, StatusTone tone)
    {
        _icon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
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
        foreach (var d in _dots.Values) d.Dispose();
        _baseIcon.Dispose();
    }
}
