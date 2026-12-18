using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DaywardGallery.Data.Models;
using DaywardGallery.Presentation.Gallery;

namespace DaywardGallery.Tests.Presentation.Gallery;

[TestClass]
public class WallpaperImageTests
{
    /// <summary>
    /// Verifies that only a current, successful preview fades in when animation is enabled.
    /// </summary>
    [STATestMethod(UseSTASynchronizationContext = true)]
    [DataRow(0)]
    [DataRow(8)]
    public async Task OnlyCurrentSuccessfulPreviewsFadeWhenWindowsAllowsMotion(int width)
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("photo.png");
        WritePhoto(path);
        var image = new WallpaperImage { DecodePixelWidth = width };
        var window = new Window { Content = image, ShowActivated = false, ShowInTaskbar = false, Left = -10000 };

        // Processes dispatcher work until image loading succeeds, fails, or times out.
        async Task WaitForLoad()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (image.Source is null && !image.LoadFailed)
            {
                await Task.Delay(10, timeout.Token);
                image.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            }
        }

        try
        {
            window.Show();
            var photo = new ImageInfo { Path = path };
            var missing = new ImageInfo { Path = path + ".missing" };
            image.Photo = missing;
            image.Photo = photo;
            await WaitForLoad();
            Assert.IsNotNull(image.Source);
            Assert.AreEqual(width == 0 ? $"32 × 16 px · {new FileInfo(path).Length} B" : null, image.FileDetails);
            Assert.AreEqual(width == 0 && SystemParameters.ClientAreaAnimation, image.HasAnimatedProperties);

            image.Photo = missing;
            Assert.IsNull(image.FileDetails);
            Assert.IsFalse(image.HasAnimatedProperties);
            await WaitForLoad();
            Assert.IsTrue(image.LoadFailed);
            Assert.IsFalse(image.HasAnimatedProperties);

            image.Photo = photo;
            window.Hide();
            Assert.IsNull(image.Source);
            Assert.IsNull(image.FileDetails);
            window.Show();
            await WaitForLoad();
            Assert.IsNotNull(image.Source);
            window.Hide();
            Assert.IsFalse(image.HasAnimatedProperties);
            Assert.AreEqual(1d, image.Opacity);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Writes a PNG fixture with the requested pixel dimensions.
    /// </summary>
    private static void WritePhoto(string path, int width = 32, int height = 16)
    {
        var pixels = new byte[width * height * 3];
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using (var stream = File.Create(path))
        {
            encoder.Save(stream);
        }
    }

    /// <summary>
    /// Checks that background decoding produces a shareable bitmap and releases the source file.
    /// </summary>
    [TestMethod]
    public async Task WorkerDecodesFrozenImagesAndReleasesTheFile()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("photo.png");
        WritePhoto(path);
        var (preview, _) = await Task.Run(() => WallpaperImage.Decode(path, 0));
        var (thumbnail, _) = await Task.Run(() => WallpaperImage.Decode(path, 8));
        File.WriteAllText(path, "invalid image");
        Assert.IsNotNull(preview);
        Assert.IsTrue(preview.IsFrozen);
        Assert.AreEqual(32, preview.PixelWidth);
        Assert.IsNotNull(thumbnail);
        Assert.IsTrue(thumbnail.IsFrozen);
        Assert.AreEqual(8, thumbnail.PixelWidth);
        Assert.AreEqual(4, thumbnail.PixelHeight);
        Assert.IsNull(WallpaperImage.Decode(path, 0).Bitmap);
        File.Delete(path);
        Assert.IsNull(WallpaperImage.Decode(path, 8).Bitmap);
    }

    /// <summary>
    /// Verifies that portrait details show original dimensions and a localized file size.
    /// </summary>
    [TestMethod]
    public async Task LargePortraitUsesOriginalDimensionsAndLocalizedFileLength()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("portrait.png");
        WritePhoto(path, 2160, 3840);
        var bytes = new FileInfo(path).Length;
        var culture = CultureInfo.GetCultureInfo("de-DE");
        var details = await Task.Run(() =>
        {
            CultureInfo.CurrentCulture = culture;
            Assert.AreEqual("1,5 MB", WallpaperImage.FormatSize(1_500_000));
            Assert.AreEqual("1,0 GB", WallpaperImage.FormatSize(1_000_000_000));
            return WallpaperImage.Decode(path, 0).Details;
        });
        Assert.AreEqual($"2160 × 3840 px · {(bytes / 1000d).ToString("N1", culture)} kB", details);
    }
}
