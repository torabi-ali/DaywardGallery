using System.Runtime.InteropServices;
using DaywardGallery.Data.Models;
using DaywardGallery.Presentation.Common;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Image = Microsoft.UI.Xaml.Controls.Image;

namespace DaywardGallery.Presentation.Gallery;

/// <summary>
/// Loads one WinUI image. Separate decode limits keep thumbnails from blocking the selected preview.
/// </summary>
internal sealed class WallpaperImage(Image image, int width = 0)
{
    private static readonly SemaphoreSlim ThumbnailSlots = new(2);
    private static readonly SemaphoreSlim PreviewSlot = new(1);
    private int _request;
    private ImageInfo? _loadedPhoto;

    internal Image Image => image;
    internal string? Details { get; private set; }

    internal ImageSource? ThumbnailFor(ImageInfo photo) => _loadedPhoto == photo ? image.Source : null;

    /// <summary>
    /// Shows the optional thumbnail until decoding finishes. Returns false if another request
    /// took ownership of the control. A current request can finish with no image on read failure.
    /// </summary>
    internal async Task<bool> LoadAsync(ImageInfo? photo, ImageSource? thumbnail = null)
    {
        var request = ++_request;
        _loadedPhoto = null;
        image.Source = photo is null ? null : thumbnail;
        Details = null;
        if (photo is null)
        {
            return true;
        }

        var slots = width == 0 ? PreviewSlot : ThumbnailSlots;
        await slots.WaitAsync();
        try
        {
            if (request != _request)
            {
                return false;
            }
            var file = await StorageFile.GetFileFromPathAsync(photo.Path);
            using var stream = await file.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            if (request != _request)
            {
                return false;
            }
            var transform = new BitmapTransform();
            if (width > 0 && decoder.PixelWidth > width)
            {
                transform.ScaledWidth = (uint)width;
                transform.ScaledHeight = Math.Max(1, (uint)(decoder.PixelHeight * (double)width / decoder.PixelWidth));
            }
            using var pixels = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied, transform, ExifOrientationMode.RespectExifOrientation,
                ColorManagementMode.ColorManageToSRgb);
            if (request != _request)
            {
                return false;
            }
            var bitmap = new SoftwareBitmapSource();
            await bitmap.SetBitmapAsync(pixels);
            if (request != _request)
            {
                return false;
            }

            image.Source = bitmap;
            _loadedPhoto = photo;
            if (width == 0)
            {
                var size = DisplayFormatter.FormatFileSize((long)stream.Size);
                Details = $"{pixels.PixelWidth} × {pixels.PixelHeight} px · {size}";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException
            or ArgumentException or NotSupportedException)
        {
            // The preview offers a retry. Unreadable thumbnails remain blank.
            if (request == _request)
            {
                image.Source = null;
            }
        }
        finally
        {
            slots.Release();
        }
        return request == _request;
    }
}
