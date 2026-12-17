namespace DaywardGallery.Services.Wallpapers;

internal interface IBingDownloaderService
{
    DateTimeOffset? LastSuccessfulCheck { get; }
    Task<BingDownloadResult> CheckAsync(string folder, bool checkNow, CancellationToken cancellationToken);
}
