using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace GufoManager.App.Services;

/// <summary>
/// Columns that fill the width: as many as fit at <see cref="MinColumnWidth"/> (at most <see cref="MaxColumns"/>),
/// each stretched to share the width; a row is as tall as its tallest item. Two or three on a laptop, three or
/// four on a large screen, one when the window is narrow or the text is large, so nothing is cut off.
/// </summary>
public sealed class ResponsiveColumns : Panel
{
    public static readonly DependencyProperty MinColumnWidthProperty = DependencyProperty.Register(nameof(MinColumnWidth), typeof(double), typeof(ResponsiveColumns),
        new FrameworkPropertyMetadata(260.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(nameof(MaxColumns), typeof(int), typeof(ResponsiveColumns),
        new FrameworkPropertyMetadata(4, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty ColumnGapProperty = DependencyProperty.Register(nameof(ColumnGap), typeof(double), typeof(ResponsiveColumns),
        new FrameworkPropertyMetadata(20.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty RowGapProperty = DependencyProperty.Register(nameof(RowGap), typeof(double), typeof(ResponsiveColumns),
        new FrameworkPropertyMetadata(8.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double MinColumnWidth { get => (double)GetValue(MinColumnWidthProperty); set => SetValue(MinColumnWidthProperty, value); }
    public int MaxColumns { get => (int)GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }
    public double ColumnGap { get => (double)GetValue(ColumnGapProperty); set => SetValue(ColumnGapProperty, value); }
    public double RowGap { get => (double)GetValue(RowGapProperty); set => SetValue(RowGapProperty, value); }

    private List<UIElement> Shown() => InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToList();

    private (int Cols, double ColWidth) Layout(double width, int items)
    {
        int cols = GufoManager.Core.Util.ColumnLayout.Columns(width, MinColumnWidth, ColumnGap, MaxColumns, items);
        double w = double.IsInfinity(width) ? MinColumnWidth : Math.Max(0, (width - ColumnGap * (cols - 1)) / cols);
        return (cols, w);
    }

    protected override Size MeasureOverride(Size available)
    {
        var shown = Shown();
        foreach (UIElement c in InternalChildren) if (c.Visibility == Visibility.Collapsed) c.Measure(new Size(0, 0));
        var (cols, w) = Layout(available.Width, shown.Count);
        double height = 0, widest = 0;
        for (int i = 0; i < shown.Count; i += cols)
        {
            double row = 0;
            for (int j = i; j < Math.Min(i + cols, shown.Count); j++)
            {
                shown[j].Measure(new Size(w, double.PositiveInfinity));
                row = Math.Max(row, shown[j].DesiredSize.Height);
                widest = Math.Max(widest, shown[j].DesiredSize.Width);
            }
            height += row + (i > 0 ? RowGap : 0);
        }
        double width = double.IsInfinity(available.Width) ? widest * cols + ColumnGap * (cols - 1) : available.Width;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var shown = Shown();
        var (cols, w) = Layout(final.Width, shown.Count);
        double y = 0;
        for (int i = 0; i < shown.Count; i += cols)
        {
            double row = 0;
            for (int j = i; j < Math.Min(i + cols, shown.Count); j++) row = Math.Max(row, shown[j].DesiredSize.Height);
            for (int j = i; j < Math.Min(i + cols, shown.Count); j++)
                shown[j].Arrange(new Rect((j - i) * (w + ColumnGap), y, w, row));
            y += row + RowGap;
        }
        return final;
    }
}

/// <summary>
/// The "ⓘ" beside a label: its ToolTip is the explanation that used to sit under the setting. It shows on hover,
/// on keyboard focus, and on a click or tap (a second one hides it); Narrator reads it as the button's help text.
/// Set by the Info style (ui:InfoTip.Enabled="True").
/// </summary>
public static class InfoTip
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(InfoTip), new PropertyMetadata(false, OnChanged));
    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ButtonBase b || e.NewValue is not true) return;
        b.Loaded += (_, _) => Wrap(b);
        b.Click += (_, _) =>
        {
            Wrap(b);
            if (b.ToolTip is ToolTip t) { t.PlacementTarget = b; t.Placement = PlacementMode.Bottom; t.IsOpen = !t.IsOpen; }
        };
        b.LostKeyboardFocus += (_, _) => { if (b.ToolTip is ToolTip t && !b.IsMouseOver) t.IsOpen = false; };
        // Esc closes an explanation that was opened (and only that: Esc still reaches the page when none is open)
        b.PreviewKeyDown += (_, k) => { if (k.Key == System.Windows.Input.Key.Escape && b.ToolTip is ToolTip { IsOpen: true } t) { t.IsOpen = false; k.Handled = true; } };
    }

    /// <summary>A text tooltip becomes a wrapped one, no wider than a short paragraph.</summary>
    private static void Wrap(ButtonBase b)
    {
        if (b.ToolTip is not string text) return;
        AutomationProperties.SetHelpText(b, text);
        b.ToolTip = new ToolTip { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 380 } };
        ToolTipService.SetShowDuration(b, 60000);
        ToolTipService.SetInitialShowDelay(b, 200);
    }
}

/// <summary>
/// Remembers whether an expander was left open (ui:Remember.Section="name"), across pages, servers and restarts.
/// Its IsExpanded in XAML is the default until the user opens or closes it.
/// </summary>
public static class Remember
{
    /// <summary>Reads and writes the remembered state; set by the main window (null in the designer).</summary>
    public static Func<string, bool?>? Get;
    public static Action<string, bool>? Set;

    public static readonly DependencyProperty SectionProperty = DependencyProperty.RegisterAttached(
        "Section", typeof(string), typeof(Remember), new PropertyMetadata(null, OnChanged));
    public static string? GetSection(DependencyObject d) => (string?)d.GetValue(SectionProperty);
    public static void SetSection(DependencyObject d, string? value) => d.SetValue(SectionProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not string key) return;
        // 0.59.1: also an app tile (a radio button): picked or not
        if (d is System.Windows.Controls.Primitives.ToggleButton t)
        {
            if (Get?.Invoke(key) is { } on) t.IsChecked = on;
            t.Checked += (_, _) => Set?.Invoke(key, true);
            t.Unchecked += (_, _) => Set?.Invoke(key, false);
            return;
        }
        if (d is not Expander x) return;
        if (Get?.Invoke(key) is { } open) x.IsExpanded = open;
        x.Expanded += (_, a) => { if (a.OriginalSource == x) Set?.Invoke(key, true); };
        x.Collapsed += (_, a) => { if (a.OriginalSource == x) Set?.Invoke(key, false); };
    }
}
