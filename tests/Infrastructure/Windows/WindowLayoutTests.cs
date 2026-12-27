using Microsoft.Extensions.Logging.Abstractions;
using Windows.Foundation;

namespace DaywardGallery.Tests.Infrastructure.Windows;

[TestClass]
public class WindowLayoutTests
{
    private static readonly Size Minimum = new(320, 300);
    private static readonly SavedWindow Gallery = new("Laptop", 120, 80, 1060, 590, false);

    [TestMethod]
    [DataRow(1.0)]
    [DataRow(1.25)]
    [DataRow(1.5)]
    [DataRow(2.0)]
    [DataRow(2.5)]
    public void MonitorOffsetsRoundTripBetweenPixelsAndWpfUnits(double scale)
    {
        var area = new System.Drawing.Rectangle(-3840, 60, 3840, 2100);
        var pixels = Gallery.FitPixels("Laptop", area, Minimum, scale);
        Assert.AreEqual(-3840 + (int)(120 * scale), pixels.Left);
        Assert.AreEqual(60 + (int)(80 * scale), pixels.Top);
        // At 125%, 590 logical units occupy 737.5 pixels. Windows needs whole pixels.
        var restored = SavedWindow.FromPixels("Laptop", area, pixels, scale, false);
        Assert.AreEqual(Gallery with { Height = scale == 1.25 ? 590.4 : 590 }, restored);
        Assert.AreEqual(pixels, restored.FitPixels("Laptop", area, Minimum, scale));
    }

    /// <summary>
    /// Checks that each window restores its own saved placement.
    /// </summary>
    [TestMethod]
    public void ReopeningRestoresEachWindowIndependently()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("window-layout.json");
        var layout = new WindowLayout(path, NullLogger.Instance);
        var about = new SavedWindow("External", 56, 20, 650, 400, true);
        layout.Store("Gallery", Gallery);
        layout.Store("About", about);

        var reopened = new WindowLayout(path, NullLogger.Instance);
        Assert.AreEqual(Gallery, reopened.Get("Gallery"));
        Assert.AreEqual(about, reopened.Get("About"));
        Assert.IsNull(reopened.Get("Settings"));
    }

    /// <summary>
    /// Verifies that unreadable layout data can be replaced on the next save.
    /// </summary>
    [TestMethod]
    public void InvalidLayoutDoesNotBlockStartupOrTheNextSave()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("window-layout.json");
        File.WriteAllText(path, "{");
        var layout = new WindowLayout(path, NullLogger.Instance);
        Assert.IsNull(layout.Get("Gallery"));

        layout.Store("Gallery", Gallery);
        layout.Store("Gallery", Gallery with { Width = double.NaN });
        Assert.AreEqual(Gallery, new WindowLayout(path, NullLogger.Instance).Get("Gallery"));
    }

    /// <summary>
    /// Checks that invalid coordinates in one entry do not block other windows from saving.
    /// </summary>
    [TestMethod]
    public void InvalidCoordinatesDoNotPreventSavingAnotherWindow()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("window-layout.json");
        File.WriteAllText(path, """
            {"Settings":{"Monitor":"Laptop","Width":1e400,"Height":400},"About":null}
            """);
        var layout = new WindowLayout(path, NullLogger.Instance);
        Assert.IsNull(layout.Get("Settings"));
        Assert.IsNull(layout.Get("About"));
        layout.Store("Gallery", Gallery);
        Assert.AreEqual(Gallery, new WindowLayout(path, NullLogger.Instance).Get("Gallery"));
    }

    /// <summary>
    /// Verifies that placement survives in memory when the layout file cannot be written.
    /// </summary>
    [TestMethod]
    public void UnwritableLayoutStillRemembersTheWindowInMemory()
    {
        using var workspace = new TestWorkspace();
        var layout = new WindowLayout(workspace.GetPath("missing/window-layout.json"), NullLogger.Instance);
        layout.Store("Gallery", Gallery);
        Assert.AreEqual(Gallery, layout.Get("Gallery"));
    }

    /// <summary>
    /// Checks that a window is centered on an available monitor after disconnection.
    /// </summary>
    [TestMethod]
    public void MissingMonitorCentersTheWindowOnTheAvailableScreen()
    {
        var bounds = Gallery.Fit("External", new Size(1440, 900), Minimum);
        Assert.AreEqual(new Rect(190, 155, 1060, 590), bounds);
    }

    /// <summary>
    /// Verifies that restored bounds respect the work area and minimum size.
    /// </summary>
    [TestMethod]
    public void NegativeOffsetsAndUndersizedWindowsAreCorrected()
    {
        var saved = Gallery with { Left = -60, Width = 200, Top = 850, Height = 50 };
        var bounds = saved.Fit("Laptop", new Size(1280, 900), Minimum);
        Assert.AreEqual(new Rect(0, 600, 320, 300), bounds);
    }

    /// <summary>
    /// Checks window placement across display scaling factors.
    /// </summary>
    [TestMethod]
    [DataRow(1.0, 120, 80, 1060, 590)]
    [DataRow(1.25, 120, 80, 1060, 590)]
    [DataRow(1.5, 120, 50, 1060, 590)]
    [DataRow(2.0, 0, 0, 960, 480)]
    public void FitsTheWorkAreaAtDifferentScales(double scale, int left, int top, int width, int height)
    {
        var bounds = Gallery.Fit("Laptop", new Size(1920 / scale, 960 / scale), Minimum);
        Assert.AreEqual(new Rect(left, top, width, height), bounds);
    }
}
