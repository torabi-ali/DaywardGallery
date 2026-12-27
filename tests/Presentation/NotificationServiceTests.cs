using DaywardGallery.Presentation;

namespace DaywardGallery.Tests.Presentation;

[TestClass]
public class NotificationServiceTests
{
    /// <summary>
    /// Checks that each message uses the current gallery state and retains its warning flag.
    /// </summary>
    [TestMethod]
    public void ShowChecksGalleryStateForEachMessageAndPreservesWarnings()
    {
        var active = true;
        List<(string Message, bool Warning)> toasts = [];
        List<(string Message, bool Warning)> windows = [];
        var service = new NotificationService(() => active, (message, warning) => toasts.Add((message, warning)),
            (message, warning) => windows.Add((message, warning)));

        service.Show("Wallpaper set.");
        service.Show("Update failed.", warning: true);
        active = false;
        service.Show("Update failed.", warning: true);
        service.Show("Update ready.");

        CollectionAssert.AreEqual(new[] { ("Wallpaper set.", false), ("Update failed.", true) }, toasts);
        CollectionAssert.AreEqual(new[] { ("Update failed.", true), ("Update ready.", false) }, windows);
    }

    /// <summary>
    /// Verifies that an active gallery receives no duplicate background notification.
    /// </summary>
    [TestMethod]
    public void BackgroundRefreshDoesNotDuplicateGalleryFeedback()
    {
        var active = true;
        List<(string Message, bool Warning)> windows = [];
        var service = new NotificationService(() => active, (_, _) => Assert.Fail("Unexpected toast."),
            (message, warning) => windows.Add((message, warning)));

        service.ShowBackgroundRefresh("Wallpapers checked.", false);
        active = false;
        service.ShowBackgroundRefresh("Folder unavailable.", true);

        Assert.AreEqual(("Folder unavailable.", true), windows.Single());
    }
}
