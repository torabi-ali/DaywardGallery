using System.Xml.Linq;
using DaywardGallery.Infrastructure.Windows;

namespace DaywardGallery.Tests.Infrastructure.Windows;

[TestClass]
public class WindowsNotificationsTests
{
    [TestMethod]
    public void DevelopmentProfilesHaveDistinctStableNotificationProtocols()
    {
        var debug = WindowsNotifications.DevelopmentAppId(@"C:\Repo\bin\Debug\DaywardGallery.Dev");
        var release = WindowsNotifications.DevelopmentAppId(@"C:\Local\DaywardGallery.Dev");

        Assert.AreNotEqual(debug.ToLowerInvariant(), release.ToLowerInvariant());
        Assert.AreEqual(debug, WindowsNotifications.DevelopmentAppId(@"c:\repo\bin\debug\DaywardGallery.Dev"));
    }

    [TestMethod]
    public void NotificationKeepsMessageAsTextAndUsesFixedActivation()
    {
        const string message = "A & B <action/> \"test\"";
        var toast = XElement.Parse(WindowsNotifications.BuildXml(message));
        Assert.AreEqual("protocol", (string?)toast.Attribute("activationType"));
        var protocol = WindowsInstallation.IsDevelopment
            ? WindowsNotifications.DevelopmentAppId(WindowsInstallation.DataDirectory).ToLowerInvariant()
            : "daywardgallery.source";
        Assert.AreEqual($"{protocol}:open", (string?)toast.Attribute("launch"));
        Assert.AreEqual(message, toast.Descendants("text").Single().Value);
        Assert.IsEmpty(toast.Descendants("action"));
    }
}
