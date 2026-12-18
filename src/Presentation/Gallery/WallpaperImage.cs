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
        new PropertyMetadata(null, (sender, args) =>
            ((WallpaperImage)sender).OnPhotoChanged((ImageInfo?)args.OldValue)));

    public static readonly DependencyProperty LoadFailedProperty = DependencyProperty.Register(
        nameof(LoadFailed), typeof(bool), typeof(WallpaperImage));

    public static readonly DependencyProperty FileDetailsProperty = DependencyProperty.Register(
        nameof(FileDetails), typeof(string), typeof(WallpaperImage));

    public string? FileDetails
    {
        get => (string?)GetValue(FileDetailsProperty);
        private set => SetValue(FileDetailsProperty, value);
    }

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
    public event EventHandler? LoadStateChanged;

    /// <summary>
    /// Decodes the visible photo in the background and discards stale results.
    /// </summary>
    public WallpaperImage() => IsVisibleChanged += (_, _) => Reload();

    /// <summary>
    /// Loads a frozen bitmap and file details without keeping the source file open.
    /// </summary>
    private void OnPhotoChanged(ImageInfo? previous)
    {
        // A rescan can replace the row or its credits without changing the image file.
        if (Source is not null && previous is not null && Photo is { } photo
            && previous.Path == photo.Path && previous.ModifiedUtc == photo.ModifiedUtc)
        {
            return;
        }

        Reload();
    }

    /// <summary>
    /// Formats a byte count in decimal units using the current culture.
    /// </summary>
    internal async void Reload()
    {
        var request = ++_request;
        var width = DecodePixelWidth;
        if (width == 0)
        {
            GalleryFade.Stop(this);
        }
        FileDetails = null;
        Source = null;
        LoadFailed = false;
        LoadStateChanged?.Invoke(this, EventArgs.Empty);
        if (!IsVisible || Photo is not { } photo)
        {
            return;
        }

        var slots = width == 0 ? PreviewSlot : ThumbnailSlots;
        await slots.WaitAsync();
        try
        {
            // WPF can reuse this row or hide the window while we wait or decode.
            if (request != _request)
            {
                return;
            }

            var (bitmap, details) = await Task.Run(() => Decode(photo.Path, width));
            if (request == _request)
            {
                Source = bitmap;
                FileDetails = details;
                LoadFailed = bitmap is null;
                LoadStateChanged?.Invoke(this, EventArgs.Empty);
                if (width == 0 && bitmap is not null)
                {
                    GalleryFade.Start(this);
                }
            }
        }
        finally
        {
            slots.Release();
        }
    }

    /// <summary>
    /// Labels recent photos as Today or Yesterday and formats older dates for the user's locale.
    /// </summary>
    internal static (BitmapImage? Bitmap, string? Details) Decode(string path, int width)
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
            var details = width == 0
                ? $"{image.PixelWidth} × {image.PixelHeight} px · {FormatSize(stream.Length)}"
                : null;
            return (image, details);
        }
        catch (Exception ex) when (ex is IOException or FileFormatException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or SecurityException or COMException)
        {
            return default;
        }
    }

    /// <summary>
    /// Rejects reverse conversion because the date label is display-only.
    /// </summary>
    internal static string FormatSize(long bytes) => bytes switch
    {
        < 1_000 => $"{bytes} B",
        < 1_000_000 => $"{bytes / 1_000d:N1} kB",
        < 1_000_000_000 => $"{bytes / 1_000_000d:N1} MB",
        _ => $"{bytes / 1_000_000_000d:N1} GB"
    };
}
