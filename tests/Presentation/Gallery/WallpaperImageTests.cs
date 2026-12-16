using System.Windows.Media;
using System.Windows.Media.Imaging;
using DaywardGallery.Presentation.Gallery;

namespace DaywardGallery.Tests.Presentation.Gallery;

[TestClass]
public class WallpaperImageTests
{
    [TestMethod]
    public async Task WorkerDecodesFrozenImagesAndReleasesTheFile()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("photo.png");
        var pixels = new byte[32 * 16 * 3];
        var source = BitmapSource.Create(32, 16, 96, 96, PixelFormats.Bgr24, null, pixels, 32 * 3);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using (var stream = File.Create(path))
        {
            encoder.Save(stream);
        }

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
