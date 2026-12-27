using DaywardGallery.Presentation.Gallery;

namespace DaywardGallery.Presentation;

internal interface INotificationService
{
    /// <summary>
    /// Shows a message with an optional warning indication.
    /// </summary>
    void Show(string message, bool warning = false);
}

/// <summary>
/// Connects gallery activity detection to the in-app and Windows notification targets.
/// </summary>
internal sealed class NotificationService(
    Func<bool> isGalleryActive,
    Action<string, bool> showToast,
    Action<string, bool> showWindowsNotification) : INotificationService
{
    private bool _showedTrayHint;

    internal void ConnectGallery(MainViewModel gallery, Func<bool> running)
    {
        gallery.NotificationRequested += message =>
        {
            if (running())
            {
                Show(message);
            }
        };
        gallery.BackgroundRefreshNotification += (message, warning) =>
        {
            if (running())
            {
                ShowBackgroundRefresh(message, warning);
            }
        };
    }

    internal void ShowTrayHint(ILogger logger)
    {
        if (_showedTrayHint)
        {
            return;
        }
        _showedTrayHint = true;
        var hintPath = Path.Combine(WindowsInstallation.DataDirectory, "tray-hint-shown");
        try
        {
            if (File.Exists(hintPath))
            {
                return;
            }
            using var marker = File.Create(hintPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not save the tray hint state.");
        }
        const string hint = "Dayward Gallery is still running. Double-click its system tray icon to reopen the gallery.";
        Show(WindowsInstallation.IsInstalled ? $"{hint} You can also open it from Start." : hint);
    }

    /// <summary>
    /// Routes each message to the active gallery or to Windows.
    /// </summary>
    public void Show(string message, bool warning = false)
    {
        if (isGalleryActive())
        {
            showToast(message, warning);
        }
        else
        {
            showWindowsNotification(message, warning);
        }
    }

    /// <summary>
    /// Sends background refresh feedback to Windows only when the gallery is inactive.
    /// </summary>
    internal void ShowBackgroundRefresh(string message, bool warning)
    {
        // The active gallery already shows these results inline.
        if (!isGalleryActive())
        {
            showWindowsNotification(message, warning);
        }
    }
}
