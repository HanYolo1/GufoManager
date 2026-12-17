using System.ComponentModel;
using System.Windows;
using System.Windows.Data;

namespace GufoManager.App.Services;

/// <summary>
/// 0.47.0: Simple or Advanced view (Settings, View). Advanced shows every option; Simple hides the expert ones
/// (speed-up modes, sessions, the server's Advanced options, log filters, samplers), each still one switch away.
/// Nothing is removed: the same controls, with the same settings, show again in Advanced.
/// </summary>
public sealed class ViewMode : INotifyPropertyChanged
{
    public static ViewMode Instance { get; } = new();

    private bool _advanced = true;
    public bool Advanced
    {
        get => _advanced;
        set
        {
            if (_advanced == value) return;
            _advanced = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Advanced)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExpertVisibility)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SimpleVisibility)));
        }
    }

    public Visibility ExpertVisibility => Advanced ? Visibility.Visible : Visibility.Collapsed;
    public Visibility SimpleVisibility => Advanced ? Visibility.Collapsed : Visibility.Visible;

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Marks an element for one view: ui:View.Expert="True" shows it only in Advanced, ui:View.SimpleOnly="True" only
/// in Simple. It takes over the element's Visibility, so put it on a wrapper when the element has its own.
/// </summary>
public static class View
{
    public static readonly DependencyProperty ExpertProperty = DependencyProperty.RegisterAttached(
        "Expert", typeof(bool), typeof(View), new PropertyMetadata(false, (d, e) => Bind(d, e, nameof(ViewMode.ExpertVisibility))));
    public static bool GetExpert(DependencyObject d) => (bool)d.GetValue(ExpertProperty);
    public static void SetExpert(DependencyObject d, bool value) => d.SetValue(ExpertProperty, value);

    public static readonly DependencyProperty SimpleOnlyProperty = DependencyProperty.RegisterAttached(
        "SimpleOnly", typeof(bool), typeof(View), new PropertyMetadata(false, (d, e) => Bind(d, e, nameof(ViewMode.SimpleVisibility))));
    public static bool GetSimpleOnly(DependencyObject d) => (bool)d.GetValue(SimpleOnlyProperty);
    public static void SetSimpleOnly(DependencyObject d, bool value) => d.SetValue(SimpleOnlyProperty, value);

    private static void Bind(DependencyObject d, DependencyPropertyChangedEventArgs e, string path)
    {
        if (d is not UIElement el) return;
        if (e.NewValue is true) BindingOperations.SetBinding(el, UIElement.VisibilityProperty, new Binding(path) { Source = ViewMode.Instance });
        else BindingOperations.ClearBinding(el, UIElement.VisibilityProperty);
    }
}
