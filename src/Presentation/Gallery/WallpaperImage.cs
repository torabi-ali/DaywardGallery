using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using DaywardGallery.Data.Models;

namespace DaywardGallery.Presentation.Gallery;

internal sealed class WallpaperImage : Image
{
    // Keep the preview independent of the thumbnail queue when scrolling.
    private static readonly SemaphoreSlim PreviewSlot = new(1);
    private static readonly SemaphoreSlim ThumbnailSlots = new(2);
    private int _request;

    public static readonly DependencyProperty PhotoProperty = DependencyProperty.Register(
        nameof(Photo), typeof(ImageInfo), typeof(WallpaperImage),
        new PropertyMetadata(null, (sender, _) => ((WallpaperImage)sender).Reload()));

    public static readonly DependencyProperty LoadFailedProperty = DependencyProperty.Register(
        nameof(LoadFailed), typeof(bool), typeof(WallpaperImage));

    public ImageInfo? Photo
    {
        get => (ImageInfo?)GetValue(PhotoProperty);
        set => SetValue(PhotoProperty, value);
    }

    public bool LoadFailed
    {
        get => (bool)GetValue(LoadFailedProperty);
        private set => SetValue(LoadFailedProperty, value);
    }

    public int DecodePixelWidth { get; set; }

    public WallpaperImage() => IsVisibleChanged += (_, _) => Reload();

    private async void Reload()
    {
        var request = ++_request;
        Source = null;
        LoadFailed = false;
        if (!IsVisible || Photo is not { } photo)
        {
            return;
        }

        var width = DecodePixelWidth;
        var slots = width == 0 ? PreviewSlot : ThumbnailSlots;
        await slots.WaitAsync();
        try
        {
            // WPF can reuse this row or hide the window while we wait or decode.
            if (request != _request)
            {
                return;
            }

            var bitmap = await Task.Run(() => Decode(photo.Path, width));
            if (request == _request)
            {
                Source = bitmap;
                LoadFailed = bitmap is null;
            }
        }
        finally
        {
            slots.Release();
        }
    }

    internal static BitmapImage? Decode(string path, int width)
    {
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = width;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or FileFormatException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or SecurityException or COMException)
        {
            return null;
        }
    }
}
