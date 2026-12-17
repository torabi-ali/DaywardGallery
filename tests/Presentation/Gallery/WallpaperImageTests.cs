using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DaywardGallery.Data.Models;
using DaywardGallery.Presentation.Gallery;

namespace DaywardGallery.Tests.Presentation.Gallery;

[TestClass]
public class WallpaperImageTests
{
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
            Assert.AreEqual(width == 0 && SystemParameters.ClientAreaAnimation, image.HasAnimatedProperties);

            image.Photo = missing;
            Assert.IsFalse(image.HasAnimatedProperties);
            await WaitForLoad();
            Assert.IsTrue(image.LoadFailed);
            Assert.IsFalse(image.HasAnimatedProperties);

            image.Photo = photo;
            window.Hide();
            Assert.IsNull(image.Source);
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

    private static void WritePhoto(string path)
    {
        var pixels = new byte[32 * 16 * 3];
        var source = BitmapSource.Create(32, 16, 96, 96, PixelFormats.Bgr24, null, pixels, 32 * 3);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using (var stream = File.Create(path))
        {
            encoder.Save(stream);
        }
    }

    [TestMethod]
    public async Task WorkerDecodesFrozenImagesAndReleasesTheFile()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("photo.png");
        WritePhoto(path);
        var preview = await Task.Run(() => WallpaperImage.Decode(path, 0));
        var thumbnail = await Task.Run(() => WallpaperImage.Decode(path, 8));
        File.WriteAllText(path, "invalid image");
        Assert.IsNotNull(preview);
        Assert.IsTrue(preview.IsFrozen);
        Assert.AreEqual(32, preview.PixelWidth);
        Assert.IsNotNull(thumbnail);
        Assert.IsTrue(thumbnail.IsFrozen);
        Assert.AreEqual(8, thumbnail.PixelWidth);
        Assert.AreEqual(4, thumbnail.PixelHeight);
        Assert.IsNull(WallpaperImage.Decode(path, 0));
        File.Delete(path);
        Assert.IsNull(WallpaperImage.Decode(path, 8));
    }
}
