using System.Windows.Forms;
using DaywardGallery.Infrastructure.Windows;

namespace DaywardGallery.Tests.Infrastructure.Windows;

[TestClass]
public class TrayIconTests
{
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
