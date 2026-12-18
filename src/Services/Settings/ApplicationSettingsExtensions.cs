namespace DaywardGallery.Services.Settings;

public static class ApplicationSettingsExtensions
{
    /// <summary>
    /// Applies the sign-in preference only for an installed copy.
    /// </summary>
    public static void ApplyStartup(this ApplicationSettings applicationSettings)
    {
        if (!WindowsInstallation.IsInstalled)
        {
            return;
        }

        if (applicationSettings.RunOnStartup)
        {
            NativeMethods.EnableRunOnStartup();
        }
        else
        {
            NativeMethods.DisableRunOnStartup();
        }
    }
}
