using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.Core.Util;

namespace GufoManager.App;

/// <summary>One line of the clean-up list; <see cref="Heading"/> is set on the first line of each group.</summary>
public sealed partial class CleanupRow(CleanupItem item, string heading) : ObservableObject
{
    public CleanupItem Item { get; } = item;
    public string Heading { get; } = heading;
    public string SizeText => Format.Size(Item.Bytes) is { Length: > 0 } s ? s : "under 1 MB";
    [ObservableProperty] private bool _isChecked;
}

/// <summary>"Free up disk space" (Models page): lists what can go, nothing ticked; the caller confirms and deletes.</summary>
public partial class CleanupWindow : Window
{
    private readonly List<CleanupRow> _rows;

    /// <summary>The ticked items when the user chose "Delete ticked..."; empty when closed.</summary>
    public IReadOnlyList<CleanupItem> Chosen { get; private set; } = Array.Empty<CleanupItem>();

    public CleanupWindow(IReadOnlyList<CleanupItem> items)
    {
        InitializeComponent();
        MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 40);
        _rows = items.Select((x, i) => new CleanupRow(x, i == 0 || items[i - 1].Group != x.Group ? $"{x.Group} ({Format.Size(items.Where(y => y.Group == x.Group).Sum(y => y.Bytes))})" : "")).ToList();
        foreach (var r in _rows) r.PropertyChanged += (_, _) => Update();
        Rows.ItemsSource = _rows;
        Update();
    }

    private void Update()
    {
        var ticked = _rows.Where(r => r.IsChecked).ToList();
        DeleteButton.IsEnabled = ticked.Count > 0;
        Total.Text = _rows.Count == 0 ? "Nothing to clean up."
            : ticked.Count == 0 ? $"{_rows.Count} items, {Format.Size(_rows.Sum(r => r.Item.Bytes))} in all."
            : $"Ticked: {ticked.Count}, {Format.Size(ticked.Sum(r => r.Item.Bytes))}.";
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        Chosen = _rows.Where(r => r.IsChecked).Select(r => r.Item).ToList();
        DialogResult = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
