using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using GufoManager.App.ViewModels;

namespace GufoManager.App.Services;

/// <summary>Status colours: green, amber, red, grey. Used for status only, always beside a label.</summary>
public sealed class ToneToBrush : IValueConverter
{
    private static SolidColorBrush Make(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
    public static readonly SolidColorBrush Good = Make(0x3F, 0xB9, 0x50);
    public static readonly SolidColorBrush Busy = Make(0xD2, 0x99, 0x22);
    public static readonly SolidColorBrush Bad = Make(0xF0, 0x55, 0x4C);
    public static readonly SolidColorBrush Off = Make(0x8B, 0x94, 0x9E);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        StatusTone.Good => Accessible.Status(Good),
        StatusTone.Busy => Accessible.Status(Busy),
        StatusTone.Bad => Accessible.Status(Bad),
        _ => Accessible.Status(Off),
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Binds a radio button to one value of an enum (ConverterParameter = the value's name).</summary>
public sealed class EnumEquals : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value?.ToString() == parameter?.ToString();

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true && parameter is string s ? Enum.Parse(targetType, s) : Binding.DoNothing;
}

/// <summary>Collapsed when the bound value is true (the opposite of BooleanToVisibilityConverter).</summary>
public sealed class FalseToVisible : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Visible when the bound string isn't empty.</summary>
public sealed class TextToVisible : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        (value is string { Length: > 0 }) != (parameter as string == "invert") ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>
/// A list that follows new items at its end, unless you've scrolled up to read
/// (attached property: ui:FollowEnd.Enabled="True").
/// </summary>
public static class FollowEnd
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(FollowEnd), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ItemsControl list || e.NewValue is not true) return;
        bool atEnd = true;
        ScrollViewer? sv = null;
        void ToEnd() => list.Dispatcher.BeginInvoke(() => sv?.ScrollToEnd(), System.Windows.Threading.DispatcherPriority.Background);
        list.Loaded += (_, _) =>
        {
            sv ??= FindScrollViewer(list);
            if (sv is null) return;
            sv.ScrollChanged += (_, a) => { if (a.ExtentHeightChange == 0) atEnd = sv.VerticalOffset >= sv.ScrollableHeight - 4; };
            ToEnd();
        };
        ((INotifyCollectionChanged)list.Items).CollectionChanged += (_, a) =>
        {
            if (a.Action == NotifyCollectionChangedAction.Reset) atEnd = true;
            if (atEnd) ToEnd();
        };
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject d)
    {
        if (d is ScrollViewer s) return s;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            if (FindScrollViewer(VisualTreeHelper.GetChild(d, i)) is { } found) return found;
        return null;
    }
}

/// <summary>Visible when the value's name equals the parameter (for sub-pages chosen by an enum).</summary>
public sealed class EnumToVisible : IValueConverter
{
    /// <summary>A parameter "NotX" is visible for every value but X.</summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var p = parameter?.ToString() ?? "";
        bool not = p.StartsWith("Not", StringComparison.Ordinal) && p.Length > 3 && char.IsUpper(p[3]);
        bool match = value?.ToString() == (not ? p[3..] : p);
        return match != not ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>
/// A button that opens its ContextMenu below itself on click (the "..." menus on server cards).
/// The menu gets the button's DataContext; its items reach page-level commands through the
/// button's Tag (PlacementTarget.Tag).
/// </summary>
public static class MenuButton
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(MenuButton), new PropertyMetadata(false, OnChanged));

    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject d, bool value) => d.SetValue(IsEnabledProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Button b) return;
        b.Click -= Open;
        if (e.NewValue is true) b.Click += Open;
    }

    private static void Open(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } b) return;
        menu.PlacementTarget = b;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.DataContext = b.DataContext;
        menu.IsOpen = true;
    }
}

/// <summary>
/// Set on the window when it is narrow (small screens, big text): inherited, so templates such as the left
/// navigation can show icons only.
/// </summary>
/// <summary>
/// A count on a navigation item (0.29.0), e.g. models with newer files on Models: an accent pill after the name, on the
/// icon when the navigation is narrow. Empty hides it.
/// </summary>
public static class NavBadge
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(NavBadge), new FrameworkPropertyMetadata(""));
    public static string GetText(DependencyObject d) => (string)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string value) => d.SetValue(TextProperty, value);

    public static readonly DependencyProperty TipProperty = DependencyProperty.RegisterAttached(
        "Tip", typeof(string), typeof(NavBadge), new FrameworkPropertyMetadata(""));
    public static string GetTip(DependencyObject d) => (string)d.GetValue(TipProperty);
    public static void SetTip(DependencyObject d, string value) => d.SetValue(TipProperty, value);
}

/// <summary>
/// 0.59.0: the sidebar's groups. Text is a quiet label above the first page of a group ("Run", "Connect"); Pinned puts a
/// page at the bottom of the sidebar (Updates, Settings, Help), where NavPanel places it.
/// </summary>
public static class NavSection
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(NavSection), new FrameworkPropertyMetadata(""));
    public static string GetText(DependencyObject d) => (string)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string value) => d.SetValue(TextProperty, value);

    public static readonly DependencyProperty PinnedProperty = DependencyProperty.RegisterAttached(
        "Pinned", typeof(bool), typeof(NavSection), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentArrange));
    public static bool GetPinned(DependencyObject d) => (bool)d.GetValue(PinnedProperty);
    public static void SetPinned(DependencyObject d, bool value) => d.SetValue(PinnedProperty, value);
}

/// <summary>
/// The sidebar's panel: pages stack from the top, pinned pages stack at the bottom. When the window is too short for
/// both, the pinned pages simply follow the others (nothing overlaps; the sidebar scrolls).
/// </summary>
public sealed class NavPanel : System.Windows.Controls.Panel
{
    protected override Size MeasureOverride(Size available)
    {
        double w = 0, h = 0;
        foreach (UIElement c in InternalChildren)
        {
            c.Measure(new Size(available.Width, double.PositiveInfinity));
            w = Math.Max(w, c.DesiredSize.Width);
            h += c.DesiredSize.Height;
        }
        return new Size(double.IsInfinity(available.Width) ? w : Math.Min(w, available.Width), h);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double top = 0, pinnedHeight = 0;
        foreach (UIElement c in InternalChildren) if (NavSection.GetPinned(c)) pinnedHeight += c.DesiredSize.Height;
        foreach (UIElement c in InternalChildren)
        {
            if (NavSection.GetPinned(c)) continue;
            c.Arrange(new Rect(0, top, final.Width, c.DesiredSize.Height));
            top += c.DesiredSize.Height;
        }
        var bottom = Math.Max(top, final.Height - pinnedHeight);
        foreach (UIElement c in InternalChildren)
        {
            if (!NavSection.GetPinned(c)) continue;
            c.Arrange(new Rect(0, bottom, final.Width, c.DesiredSize.Height));
            bottom += c.DesiredSize.Height;
        }
        return final;
    }
}

public static class Narrow
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached(
        "IsOn", typeof(bool), typeof(Narrow), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    public static bool GetIsOn(DependencyObject d) => (bool)d.GetValue(IsOnProperty);
    public static void SetIsOn(DependencyObject d, bool value) => d.SetValue(IsOnProperty, value);
}

/// <summary>A share (0 to 1) times a width, for the GPU memory bar: values are the fraction and the track's ActualWidth.</summary>
public sealed class FractionWidth : System.Windows.Data.IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        values.Length >= 2 && values[0] is double f && values[1] is double w && !double.IsNaN(w) ? Math.Max(0, Math.Round(f * w)) : 0.0;
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Speed chart bars: blue with MTP, purple with a draft model, grey with the speed-up off (the legend names them).</summary>
public sealed class SpeedKindBrush : IValueConverter
{
    private static SolidColorBrush Make(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
    public static readonly SolidColorBrush Mtp = Make(0x4A, 0x78, 0xD8);
    public static readonly SolidColorBrush Draft = Make(0x9B, 0x6B, 0xD6);
    public static readonly SolidColorBrush Off = Make(0x8B, 0x94, 0x9E);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        GufoManager.Core.Servers.SpeedUpKind.Mtp => Accessible.Series(Mtp, 0),
        GufoManager.Core.Servers.SpeedUpKind.Draft => Accessible.Series(Draft, 1),
        _ => Accessible.IsOn ? System.Windows.SystemColors.GrayTextBrush : Off,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
