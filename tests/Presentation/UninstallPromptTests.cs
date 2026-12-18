using DaywardGallery.Presentation;

namespace DaywardGallery.Tests.Presentation;

[TestClass]
public class UninstallPromptTests
{
    /// <summary>
    /// Checks that confirmed removal cancels the update before a waiting restart continues.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void OnlyConfirmedUninstallCancelsTheUpdateBeforeReleasingTheRestart(bool confirm)
    {
        var prompt = new ExitPrompt();
        using var update = new CancellationTokenSource();
        var restartWait = Task.CompletedTask;

        var result = prompt.Show("Confirm uninstall", () =>
        {
            Assert.IsTrue(prompt.IsOpen);
            restartWait = prompt.Closed;
            Assert.IsFalse(restartWait.IsCompleted);
            Assert.IsFalse(update.IsCancellationRequested);
            return confirm;
        }, () =>
        {
            Assert.IsFalse(restartWait.IsCompleted);
            update.Cancel();
        });

        Assert.AreEqual(confirm, result);
        Assert.AreEqual(confirm, update.IsCancellationRequested);
        Assert.IsTrue(restartWait.IsCompletedSuccessfully);
        Assert.IsFalse(prompt.IsOpen);
    }

    /// <summary>
    /// Verifies that a failed dialog releases the waiting restart and leaves the update active.
    /// </summary>
    [TestMethod]
    public void DialogFailureReleasesTheRestartWithoutCancelingTheUpdate()
    {
        var prompt = new ExitPrompt();
        Task? restartWait = null;
        _ = Assert.ThrowsExactly<InvalidOperationException>(() => prompt.Show("Confirm uninstall", () =>
        {
            restartWait = prompt.Closed;
            throw new InvalidOperationException("Dialog failed.");
        }, () => Assert.Fail("Update canceled.")));

        Assert.IsNotNull(restartWait);
        Assert.IsTrue(restartWait.IsCompletedSuccessfully);
        Assert.IsFalse(prompt.IsOpen);
    }
}
