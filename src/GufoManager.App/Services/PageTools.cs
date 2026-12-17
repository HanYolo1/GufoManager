using System.Windows;

namespace GufoManager.App.Services;

/// <summary>
/// 0.59.2: a small control shown at the right of a page's title (Settings: the Simple/Advanced switch), set on the
/// page's TabItem. It sits in the window's template, so its DataContext is the main view model.
/// </summary>
public static class PageTools
{
    public static readonly DependencyProperty ToolsProperty =
        DependencyProperty.RegisterAttached("Tools", typeof(object), typeof(PageTools), new PropertyMetadata(null));

    public static object? GetTools(DependencyObject d) => d.GetValue(ToolsProperty);
    public static void SetTools(DependencyObject d, object? value) => d.SetValue(ToolsProperty, value);

    /// <summary>0.59.2: the page's large title when it isn't the page's name (a server's own page: "Text  ·  Qwen 27 Main").</summary>
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.RegisterAttached("Title", typeof(string), typeof(PageTools), new PropertyMetadata(null));

    public static string? GetTitle(DependencyObject d) => (string?)d.GetValue(TitleProperty);
    public static void SetTitle(DependencyObject d, string? value) => d.SetValue(TitleProperty, value);
}

/// <summary>The first value that is a non-empty string (the page's own title, else its name).</summary>
public sealed class FirstText : System.Windows.Data.IMultiValueConverter
{
    public object Convert(object[] values, Type t, object? p, System.Globalization.CultureInfo c) =>
        values.OfType<string>().FirstOrDefault(v => v.Length > 0) ?? "";
    public object[] ConvertBack(object value, Type[] t, object? p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
}
