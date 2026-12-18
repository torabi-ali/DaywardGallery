using System.Globalization;
using DaywardGallery.Presentation.Gallery;

namespace DaywardGallery.Tests.Presentation.Gallery;

[TestClass]
public class PhotoDateConverterTests
{
    /// <summary>
    /// Checks relative date labels across the December to January boundary.
    /// </summary>
    [TestMethod]
    public void ListDateUsesCalendarDaysAcrossNewYear()
    {
        var converter = new PhotoDateConverter();
        var date = new DateTime(2026, 12, 31, 23, 59, 0);
        var culture = CultureInfo.GetCultureInfo("en-GB");
        // Formats a photo date against the test's reference day.
        object Label(int days) =>
            converter.Convert([date, date.Date.AddDays(days)], typeof(string), null!, culture);

        Assert.AreEqual("Today", Label(0));
        Assert.AreEqual("Yesterday", Label(1));
        Assert.AreEqual(date.ToString("d", culture), Label(2));
        Assert.AreEqual(date.ToString("d", culture), Label(-1));
    }
}
