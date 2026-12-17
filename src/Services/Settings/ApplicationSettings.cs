namespace DaywardGallery.Services.Settings;

public record ApplicationSettings
{
    internal const int DefaultInitialLoadingImageCount = 10;

    public bool RunOnStartup { get; set; } = true;

    public bool AutomaticUpdates { get; set; } = true;

    public bool AutomaticBingDownloads { get; set; } = true;

    public int InitialLoadingImageCount { get; set; } = DefaultInitialLoadingImageCount;

    public required string BasePath { get; set; }
}
