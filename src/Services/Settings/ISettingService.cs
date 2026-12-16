namespace DaywardGallery.Services.Settings;

public interface ISettingService
{
    ApplicationSettings GetDefaults();

    void SaveData(ApplicationSettings applicationSettings);
}
