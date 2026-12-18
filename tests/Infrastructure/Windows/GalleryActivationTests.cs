using Microsoft.Extensions.Logging.Abstractions;

namespace DaywardGallery.Tests.Infrastructure.Windows;

[TestClass]
public class GalleryActivationTests
{
    /// <summary>
    /// Verifies that activation requests succeed only while the gallery listener is running.
    /// </summary>
    [TestMethod]
    public async Task RequestsReachTheRunningGalleryAndStopAfterExit()
    {
        var pipeName = $"DaywardGallery-Test-{Guid.NewGuid():N}";
        var runningGallery = new GalleryActivation(pipeName);
        var secondLaunch = new GalleryActivation(pipeName);
        using var stop = new CancellationTokenSource();
        using var requests = new SemaphoreSlim(0);
        using var uninstalls = new SemaphoreSlim(0);
        var listener = runningGallery.ListenAsync(() => requests.Release(), NullLogger.Instance, stop.Token,
            () => uninstalls.Release());

        try
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                Assert.IsTrue(secondLaunch.TryRequest(2000));
                Assert.IsTrue(await requests.WaitAsync(TimeSpan.FromSeconds(5)));
            }
            Assert.IsTrue(secondLaunch.TryRequest(2000, uninstall: true));
            Assert.IsTrue(await uninstalls.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.AreEqual(0, requests.CurrentCount);
        }
        finally
        {
            stop.Cancel();
            await listener.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.IsFalse(secondLaunch.TryRequest(100));
    }
}
