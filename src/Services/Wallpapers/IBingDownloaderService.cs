namespace DaywardGallery.Services.Wallpapers;

internal interface IBingDownloaderService
{
    DateTimeOffset? LastSuccessfulCheck { get; }
    /// <summary>
    /// Checks Bing for the folder and reports changes, pauses, and failures independently.
    /// </summary>
    Task<BingDownloadResult> CheckAsync(string folder, bool checkNow, CancellationToken cancellationToken);
}
