using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GufoManager.App.Services;
using GufoManager.Core.Util;

namespace GufoManager.App;

/// <summary>A connection's address and key, the only time the key is shown (Gufo Manager keeps just its hash).</summary>
public partial class ConnectionKeyWindow : Window
{
    private readonly string _key;
    private readonly bool _onThisPc;
    private readonly Func<string, Task<string>> _setUp;

    public ConnectionKeyWindow(string name, IReadOnlyList<string> addresses, string key, bool onThisPc, IReadOnlyList<ViewModels.SetUpChoice> apps, Func<string, Task<string>> setUp)
    {
        InitializeComponent();
        _key = key; _onThisPc = onThisPc; _setUp = setUp;
        AppBox.ItemsSource = apps; AppBox.SelectedIndex = 0;
        if (apps.Count == 0) SetUpPanel.Visibility = Visibility.Collapsed;
        Title = Heading.Text = $"Connect {name}";
        Note.Text = onThisPc ? "Let Gufo Manager set the app up, or put these in its settings yourself. The key is shown only now."
            : "Scan this with the phone's camera, or type both into the app. The key is shown only now and works for an hour until its first use, which you approve here.";
        KeyBox.Text = key;
        AddressBox.ItemsSource = addresses;
        if (addresses.Count > 0) AddressBox.SelectedIndex = 0;
        else
        {
            AddressRow.Visibility = AddressLabel.Visibility = Visibility.Collapsed;
            NoAddress.Visibility = Visibility.Visible;
        }
    }

    private void Address_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_onThisPc || AddressBox.SelectedItem is not string url) return;
        Qr.Source = Draw(QrCode.Encode(url + "\n" + _key));
        Qr.Visibility = Visibility.Visible;
    }

    /// <summary>Black on white whatever the theme, with the quiet edge scanners need.</summary>
    private static DrawingImage Draw(QrCode qr)
    {
        var dots = new GeometryGroup();
        for (int y = 0; y < qr.Size; y++)
            for (int x = 0; x < qr.Size; x++)
                if (qr[x, y]) dots.Children.Add(new RectangleGeometry(new Rect(x + 4, y + 4, 1, 1)));
        var d = new DrawingGroup();
        d.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, qr.Size + 8, qr.Size + 8))));
        d.Children.Add(new GeometryDrawing(Brushes.Black, null, dots));
        d.Freeze();
        return new DrawingImage(d);
    }

    private void CopyAddress_Click(object sender, RoutedEventArgs e) { Shell.Copy(AddressBox.SelectedItem as string); Copied.Text = "Address copied."; }
    private void CopyKey_Click(object sender, RoutedEventArgs e) { Shell.CopySecret(_key); Copied.Text = "Key copied."; }
    private async void SetUp_Click(object sender, RoutedEventArgs e)
    {
        if (AppBox.SelectedItem is not ViewModels.SetUpChoice app) return;
        SetUpButton.IsEnabled = false;
        try { Copied.Text = await _setUp(app.Id); }
        catch (Exception ex) { App.LogError("Setting up " + app.Name, ex); Copied.Text = "That didn't work: " + ex.Message; }
        finally { SetUpButton.IsEnabled = true; }
    }

    private void Done_Click(object sender, RoutedEventArgs e) => Close();
}
