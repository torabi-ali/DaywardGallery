namespace DaywardGallery.Services.Wallpapers;

[Flags]
internal enum BingDownloadResult
{
    Current = 0,
    Downloaded = 1,
    Failed = 2,
    MetadataUpdated = 4,
    Paused = 8
}
