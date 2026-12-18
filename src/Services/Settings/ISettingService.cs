namespace DaywardGallery.Services.Settings;

public interface ISettingService
{
    /// <summary>
    /// Returns an independent copy of the default preferences.
    /// </summary>
    ApplicationSettings GetDefaults();

    /// <summary>
    /// Saves the supplied application preferences to the user settings file.
    /// </summary>
    void SaveData(ApplicationSettings applicationSettings);
}
