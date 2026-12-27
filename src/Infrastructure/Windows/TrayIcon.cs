namespace DaywardGallery.Infrastructure.Windows;

internal static class TrayIcon
{
    /// <summary>
    /// Fits the application status into the Windows tray tooltip limit.
    /// </summary>
    internal static string Tooltip(string status)
    {
        var text = $"{WindowsInstallation.DisplayName} · {status}";
        // NotifyIcon accepts at most 127 characters.
        return text.Length <= 127 ? text : text[..126] + "…";
    }
}
