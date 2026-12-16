namespace DaywardGallery.Services.Wallpapers;

internal interface IBingDownloaderService
{
    Task<BingDownloadResult> CheckAsync(string folder, bool checkNow, CancellationToken cancellationToken);
}
