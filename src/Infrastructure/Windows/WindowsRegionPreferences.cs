using System.Globalization;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace DaywardGallery.Infrastructure.Windows;

internal static class WindowsRegionPreferences
{
    /// <summary>
    /// Reads the Windows region and language preferences used to select a Bing market.
    /// </summary>
    internal static (string? Country, IReadOnlyList<string> Languages) Read()
    {
        var name = new StringBuilder(16);
        var country = GetUserDefaultGeoName(name, name.Capacity) > 0 ? name.ToString() : null;
        return (country, ReadPreferredLanguages());
    }

    /// <summary>
    /// Reads preferred languages in order and falls back to the current display language.
    /// </summary>
    private static string[] ReadPreferredLanguages()
    {
        try
        {
            using var profile = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\User Profile");
            if (profile?.GetValue("Languages") is string[] { Length: > 0 } languages)
            {
                return languages;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            // Use the display language if the preferred language list is unavailable.
        }

        return [CultureInfo.CurrentUICulture.Name];
    }

    /// <summary>
    /// Retrieves the geographic name of the user's Windows region.
    /// </summary>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetUserDefaultGeoName(StringBuilder geoName, int geoNameCount);
}
