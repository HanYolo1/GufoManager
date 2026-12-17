using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace GufoManager.App.Services;

/// <summary>
/// 0.59.2: every button that puts something on the clipboard says so: for a moment its label reads "Copied" with a
/// check mark, then comes back. Copy buttons gave no sign before, so a working Copy looked like one that did nothing.
/// One class handler for all buttons; it only reacts when the click called <see cref="Shell.Copy"/>.
/// </summary>
public static class CopyFlash
{
    private static bool _registered;
    private static readonly TimeSpan Shown = TimeSpan.FromSeconds(1.5);

    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        // Click is raised before the button runs its command, so look once the command has run.
        EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is not ButtonBase b) return;
            Shell.Copies = 0;
            b.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (Shell.Copies > 0) Flash(b); });
        }), handledEventsToo: true);
    }

    private static void Flash(ButtonBase b)
    {
        if (b.Tag is FlashMark) return;   // already showing
        var old = b.Content;
        var oldMin = b.MinWidth;
        var mark = new FlashMark();
        var label = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        label.Children.Add(new TextBlock { Text = "\uE73E", Style = (Style)Application.Current.FindResource("Icon"), FontSize = 12, Margin = new Thickness(0, 0, 6, 0) });
        label.Children.Add(new TextBlock { Text = "Copied" });
        var oldTag = b.Tag;
        b.MinWidth = Math.Max(oldMin, b.ActualWidth);
        b.Tag = mark;
        b.Content = label;
        System.Windows.Automation.AutomationProperties.SetItemStatus(b, "Copied");
        var timer = new DispatcherTimer { Interval = Shown };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!ReferenceEquals(b.Tag, mark)) return;
            b.Content = old;
            b.MinWidth = oldMin;
            b.Tag = oldTag;
            System.Windows.Automation.AutomationProperties.SetItemStatus(b, "");
        };
        timer.Start();
    }

    private sealed class FlashMark { }
}
