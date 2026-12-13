namespace DaywardGallery.Settings;

public record ApplicationSettings
{
    internal const int DefaultInitialLoadingImageCount = 10;

    public bool RunOnStartup { get; set; }

    public bool AutomaticUpdates { get; set; } = true;

    public int InitialLoadingImageCount { get; set; }

    public string BasePath { get; set; } = string.Empty;
}
