using System.Globalization;
using DaywardGallery.Presentation.Common;

namespace DaywardGallery.Tests.Presentation.Common;

[TestClass]
public class DisplayFormatterTests
{
    /// <summary>
    /// Checks relative date labels across the December to January boundary.
    /// </summary>
    [TestMethod]
    public void ListDateUsesCalendarDaysAcrossNewYear()
    {
        var date = new DateTime(2026, 12, 31, 23, 59, 0);
        var culture = CultureInfo.GetCultureInfo("en-GB");
        string Label(int days) =>
            DisplayFormatter.FormatRelativeDate(date, date.Date.AddDays(days), culture);

        Assert.AreEqual("Today", Label(0));
        Assert.AreEqual("Yesterday", Label(1));
        Assert.AreEqual(date.ToString("d", culture), Label(2));
        Assert.AreEqual(date.ToString("d", culture), Label(-1));
    }

    [TestMethod]
    [DataRow(999L, "999 B")]
    [DataRow(1000L, "1,0 kB")]
    [DataRow(1500000L, "1,5 MB")]
    [DataRow(1000000000L, "1,0 GB")]
    public void FileSizeUsesLocalDecimalSeparator(long bytes, string expected)
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.AreEqual(expected, DisplayFormatter.FormatFileSize(bytes));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
