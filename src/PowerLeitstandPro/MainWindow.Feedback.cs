using System.Diagnostics;
using System.Windows;
using Microsoft.Win32;
using ComboBoxItem = System.Windows.Controls.ComboBoxItem;

namespace PowerControlProWpf;

public partial class MainWindow
{
    private readonly FeedbackSession _feedbackSession = new();

    private void OpenFeedback(object sender, RoutedEventArgs args)
    {
        if (_feedbackSession.Bug.Display.Length == 0)
            _feedbackSession.Bug.Display = $"{SelectedTheme()} · {(SizeBox.SelectedItem as ComboBoxItem)?.Content} · {(_english ? "English" : "Deutsch")}";
        var build = Environment.OSVersion.Version.Build;
        string? release = null;
        try
        {
            release = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion", null) as string;
        }
        catch (UnauthorizedAccessException) { }
        catch (System.Security.SecurityException) { }
        var windows = $"{(build >= 22000 ? "Windows 11" : "Windows 10")} {release}".TrimEnd() + $" (Build {build})";
        FeedbackWindow.Open(this, ThemePalette.For(SelectedTheme()), _english, uri =>
        {
            using var browser = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }, _feedbackSession, AppVersion.Build.ToString(), windows, _logDirectory);
    }
}
