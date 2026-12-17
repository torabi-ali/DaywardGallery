namespace DaywardGallery.Presentation;

internal interface INotificationService
{
    void Show(string message, bool warning = false);
}

internal sealed class NotificationService(
    Func<bool> isGalleryActive,
    Action<string> showToast,
    Action<string, bool> showWindowsNotification) : INotificationService
{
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

    internal void ShowBackgroundRefresh(string message, bool warning)
    {
        // The active gallery already shows these results inline.
        if (!isGalleryActive())
        {
            showWindowsNotification(message, warning);
        }
    }
}
