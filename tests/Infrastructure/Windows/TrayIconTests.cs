namespace DaywardGallery.Tests.Infrastructure.Windows;

[TestClass]
public class TrayIconTests
{
    /// <summary>
    /// Checks that the tray tooltip includes the current application status.
    /// </summary>
    [TestMethod]
    [DataRow("Scanning the wallpaper folder…")]
    [DataRow("Checking for app updates…")]
    [DataRow("Downloading the update. Dayward Gallery will restart automatically.")]
    public void TooltipReportsApplicationStatus(string status)
    {
        Assert.AreEqual($"{WindowsInstallation.DisplayName} · {status}", TrayIcon.Tooltip(status));
    }

    /// <summary>
    /// Verifies tooltip truncation at the Windows character limit.
    /// </summary>
    [TestMethod]
    [DataRow(127)]
    [DataRow(128)]
    [DataRow(300)]
    public void TooltipTruncatesOnlyWhenOverWindowsLimit(int length)
    {
        var prefix = $"{WindowsInstallation.DisplayName} · ";
        var status = new string('x', length - prefix.Length);

        var text = TrayIcon.Tooltip(status);

        Assert.AreEqual(127, text.Length);
        Assert.AreEqual(length == 127 ? 'x' : '…', text[^1]);
    }

    /// <summary>
    /// Checks that a shortened tooltip still explains why downloads paused.
    /// </summary>
    [TestMethod]
    public void LongTooltipKeepsTheReasonForPausedDownloads()
    {
        const string reason = "Windows network or power settings paused Bing downloads.";
        var text = TrayIcon.Tooltip(reason + " Downloads resume on the next scan after restrictions clear.");

        Assert.AreEqual(127, text.Length);
        StringAssert.StartsWith(text, $"{WindowsInstallation.DisplayName} · {reason}");
        StringAssert.EndsWith(text, "…");
    }
}
