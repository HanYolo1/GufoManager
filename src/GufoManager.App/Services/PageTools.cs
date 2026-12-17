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
}
