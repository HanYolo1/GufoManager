using System.Diagnostics;
using System.Windows;

namespace GufoManager.App.Services;

/// <summary>Small helpers for dialogs, Explorer and the clipboard.</summary>
public static class Shell
{
    public static void OpenFolder(string path)
    {
        if (Directory.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        else Info($"The folder doesn't exist yet:\n{path}");
    }

    public static void OpenFile(string path)
    {
        if (File.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        else Info($"The file doesn't exist yet:\n{path}");
    }

    public static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    public static void Copy(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); } catch (System.Runtime.InteropServices.COMException) { }
    }

    public static void Info(string text) => Show(text, "Gufo Manager", MessageBoxButton.OK, MessageBoxImage.Information);

    public static void Error(string text) => Show(text, "Gufo Manager", MessageBoxButton.OK, MessageBoxImage.Warning);

    /// <summary>A Yes/No question. The title names the action ("Stop managing"), or is just "Gufo Manager".</summary>
    public static bool Confirm(string text, string title = "Gufo Manager") =>
        Show(text, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    /// <summary>The same, with a warning sign, for what can't be undone or reaches beyond this PC.</summary>
    public static bool ConfirmRisky(string text, string title = "Gufo Manager") =>
        Show(text, title, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private static MessageBoxResult Show(string text, string title, MessageBoxButton buttons, MessageBoxImage image) =>
        Application.Current?.MainWindow is { IsVisible: true } w
            ? MessageBox.Show(w, text, title, buttons, image)
            : MessageBox.Show(text, title, buttons, image);

    public static string? PickFolder(string title, string? start)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = title };
        if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) dlg.InitialDirectory = start;
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    }

    public static string? PickFile(string title, string filter, string? start)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter };
        if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) dlg.InitialDirectory = start;
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    public static string? PickSaveFile(string title, string filter, string fileName, string? start)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = title, Filter = filter, FileName = fileName };
        if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) dlg.InitialDirectory = start;
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }
}