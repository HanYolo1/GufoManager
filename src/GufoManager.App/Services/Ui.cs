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
        StatusTone.Good => Good,
        StatusTone.Busy => Busy,
        StatusTone.Bad => Bad,
        _ => Off,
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
        value is string { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;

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
