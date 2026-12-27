using System.Reflection;

namespace DaywardGallery.Presentation.About;

internal static class AboutInfo
{
    internal static string VersionText
    {
        get
        {
            var assembly = typeof(AboutInfo).Assembly;
            var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            var company = assembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company;
            return $"Version {version} · {company}";
        }
    }

    /// <summary>
    /// Reads a bundled notice for display in the About dialog.
    /// </summary>
    internal static string ReadNotice(string name)
    {
        using var stream = typeof(AboutInfo).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing embedded notice '{name}'.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
