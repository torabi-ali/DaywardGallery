using System.Drawing;
using System.Windows.Forms;

namespace DaywardGallery.Tests.Infrastructure.Windows;

[TestClass]
public class TrayIconTests
{
    [TestMethod]
    public void UpdateTakesPriorityAndKeepsTheRestrictionDot()
    {
        using var busy = TrayIcon.DrawBadges(SystemIcons.Application, (true, false, false));
        using var update = TrayIcon.DrawBadges(SystemIcons.Application, (true, true, true));
        using var working = busy.ToBitmap();
        using var combined = update.ToBitmap();

        Assert.AreEqual(Color.RoyalBlue.ToArgb(), working.GetPixel(18, 18).ToArgb());
        Assert.AreEqual(Color.SeaGreen.ToArgb(), combined.GetPixel(18, 18).ToArgb());
        Assert.AreEqual(Color.Gold.ToArgb(), combined.GetPixel(5, 5).ToArgb());
    }

    [TestMethod]
    public void LongTooltipPreservesRestrictionsWithinWindowsLimit()
    {
        const string restrictions = "Energy Saver · Metered connection";
        var text = TrayIcon.Tooltip("Dayward Gallery", new string('x', 150), restrictions);

        Assert.AreEqual(127, text.Length);
        StringAssert.EndsWith(text, restrictions);
    }

    [TestMethod]
    [DataRow(MouseButtons.Left, false, 0, 0)]
    [DataRow(MouseButtons.Left, true, 1, 0)]
    [DataRow(MouseButtons.Right, false, 0, 1)]
    [DataRow(MouseButtons.Right, true, 0, 0)]
    [DataRow(MouseButtons.Middle, false, 0, 0)]
    public void HandlesTrayClicks(MouseButtons button, bool doubleClick, int expectedToggles, int expectedMenus)
    {
        var toggles = 0;
        var menus = 0;
        TrayIcon.HandleClick(button, doubleClick, () => toggles++, () => menus++);

        Assert.AreEqual(expectedToggles, toggles);
        Assert.AreEqual(expectedMenus, menus);
    }
}
