using System.Runtime.InteropServices;

namespace DaywardGallery.Tests.Infrastructure.Windows;

[TestClass]
public class NativeMethodsTests
{
    private const string InstalledPath = @"C:\Program Files\DaywardGallery\DaywardGallery.exe";

    /// <summary>
    /// Checks quoting and the sign-in flag for executable paths with spaces.
    /// </summary>
    [TestMethod]
    public void SignInCommandQuotesTheExecutableAndAddsTheSignInArgument()
    {
        Assert.AreEqual($"\"{InstalledPath}\" --sign-in", NativeMethods.SignInCommand(InstalledPath));
    }

    /// <summary>
    /// Verifies that a different installation cannot claim the sign-in entry.
    /// </summary>
    [TestMethod]
    [DataRow("\"" + InstalledPath + "\" --sign-in", true)]
    [DataRow("\"" + InstalledPath + "\"", false)]
    [DataRow(InstalledPath, false)]
    [DataRow("\"C:\\Other\\DaywardGallery.exe\" --sign-in", false)]
    [DataRow("\"" + InstalledPath + "\" --uninstall", false)]
    [DataRow(null, false)]
    public void StartupCommandMatchesOnlyTheExpectedInstallation(string? command, bool expected)
    {
        Assert.AreEqual(expected, NativeMethods.IsStartupCommandFor(command, InstalledPath));
    }

    /// <summary>
    /// Checks that a missing image is rejected before Windows changes the wallpaper.
    /// </summary>
    [TestMethod]
    public void SetWallpaperRejectsAMissingFile()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("missing.jpg");

        var failure = Assert.ThrowsExactly<FileNotFoundException>(() => NativeMethods.SetWallpaper(path));

        Assert.AreEqual(path, failure.FileName);
    }

    /// <summary>
    /// Checks each style's registry values and rollback after a failed wallpaper change.
    /// </summary>
    [TestMethod]
    [DataRow(NativeMethods.WallpaperStyle.Center, "0", "0")]
    [DataRow(NativeMethods.WallpaperStyle.Stretch, "2", "0")]
    [DataRow(NativeMethods.WallpaperStyle.Tile, "0", "1")]
    [DataRow(NativeMethods.WallpaperStyle.Fit, "6", "0")]
    [DataRow(NativeMethods.WallpaperStyle.Fill, "10", "0")]
    [DataRow(NativeMethods.WallpaperStyle.Span, "22", "0")]
    public void WallpaperStylesUseTheWindowsRegistryValues(NativeMethods.WallpaperStyle style,
        string wallpaperStyle, string tileWallpaper)
    {
        var desktop = new Dictionary<string, object?> { ["WallpaperStyle"] = "6" };
        // Records a registry write in the simulated desktop settings.
        void Write(string name, object? value) => desktop[name] = value;
        // Compares the simulated style and tiling values with the requested position.
        void CheckPosition()
        {
            Assert.AreEqual(wallpaperStyle, desktop["WallpaperStyle"]);
            Assert.AreEqual(tileWallpaper, desktop["TileWallpaper"]);
        }

        Assert.ThrowsExactly<Win32Exception>(() => NativeMethods.ApplyWithPosition(style,
            name => desktop.GetValueOrDefault(name), Write, () =>
            {
                CheckPosition();
                NativeMethods.ApplyDesktopWallpaper("photo.jpg", (_, _, _, _) => false);
            }));
        Assert.AreEqual("6", desktop["WallpaperStyle"]);
        Assert.IsNull(desktop["TileWallpaper"]);

        NativeMethods.ApplyWithPosition(style, name => desktop.GetValueOrDefault(name), Write, CheckPosition);
        CheckPosition();
    }

    /// <summary>
    /// Verifies that a failed tiling change rolls back the style already written.
    /// </summary>
    [TestMethod]
    public void FailedTileWriteRestoresThePreviousStyle()
    {
        var desktop = new Dictionary<string, object?> { ["WallpaperStyle"] = "0", ["TileWallpaper"] = "1" };
        Assert.ThrowsExactly<UnauthorizedAccessException>(() => NativeMethods.ApplyWithPosition(
            NativeMethods.WallpaperStyle.Fill, name => desktop[name], (name, value) =>
            {
                if (name == "TileWallpaper" && Equals(value, "0"))
                {
                    throw new UnauthorizedAccessException();
                }
                desktop[name] = value;
            }, () => Assert.Fail("Do not apply a partial position.")));
        Assert.AreEqual("0", desktop["WallpaperStyle"]);
        Assert.AreEqual("1", desktop["TileWallpaper"]);
    }

    /// <summary>
    /// Checks that Windows wallpaper errors reach the caller.
    /// </summary>
    [TestMethod]
    [DataRow(5, DisplayName = "Windows provides an error code")]
    [DataRow(0, DisplayName = "Windows provides no error code")]
    public void ApplyDesktopWallpaperReportsNativeFailure(int error)
    {
        var failure = Assert.ThrowsExactly<Win32Exception>(() =>
            NativeMethods.ApplyDesktopWallpaper("wallpaper.jpg", (_, _, _, _) =>
            {
                Marshal.SetLastPInvokeError(error);
                return false;
            }));

        Assert.AreEqual(error, failure.NativeErrorCode);
        var expectedMessage = error == 0 ? "Windows did not provide a reason." : new Win32Exception(error).Message;
        Assert.AreEqual(expectedMessage, failure.Message);
    }

    /// <summary>
    /// Verifies that a successful Windows wallpaper call completes without error.
    /// </summary>
    [TestMethod]
    public void ApplyDesktopWallpaperAcceptsNativeSuccess()
    {
        const string wallpaper = "wallpaper.jpg";
        string? appliedWallpaper = null;

        NativeMethods.ApplyDesktopWallpaper(wallpaper, (_, _, path, _) =>
        {
            appliedWallpaper = path;
            Marshal.SetLastPInvokeError(5);
            return true;
        });

        Assert.AreEqual(wallpaper, appliedWallpaper);
    }
}
