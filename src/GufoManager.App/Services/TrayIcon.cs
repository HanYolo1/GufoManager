using System.Windows.Forms;
using Application = System.Windows.Application;

namespace GufoManager.App.Services;

/// <summary>The notification-area icon: open the window, start/stop the text server, quit.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _serverItem;

    public event Action? OpenRequested;
    public event Action? ToggleServerRequested;
    public event Action? CheckUpdatesRequested;
    public event Action? QuitRequested;

    public TrayIcon()
    {
        var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/gufo.ico"))!.Stream;
        _icon = new NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize),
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

    /// <summary>Updates the tooltip and the server menu item.</summary>
    public void SetStatus(string tooltip, bool serverRunning)
    {
        _icon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
        _serverItem.Text = serverRunning ? "Stop the text server" : "Start the text server";
    }

    public void ShowNotification(string title, string text) =>
        _icon.ShowBalloonTip(5000, title, text, ToolTipIcon.None);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
