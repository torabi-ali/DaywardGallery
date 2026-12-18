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
    Action<string> showToast,
    Action<string, bool> showWindowsNotification) : INotificationService
{
    /// <summary>
    /// Routes each message to the active gallery or to Windows.
    /// </summary>
    public void Show(string message, bool warning = false)
    {
        if (isGalleryActive())
        {
            showToast(message);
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
