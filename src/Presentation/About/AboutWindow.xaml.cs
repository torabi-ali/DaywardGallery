using System.Reflection;

namespace DaywardGallery.Presentation.About;

internal partial class AboutWindow : Window
{
    /// <summary>
    /// Initializes the About dialog and its notice text.
    /// </summary>
    public AboutWindow()
    {
        InitializeComponent();
        Title = $"About {WindowsInstallation.ProductName}";
        ProductLabel.Text = WindowsInstallation.ProductName;
        var assembly = typeof(AboutWindow).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var company = assembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company;
        VersionLabel.Text = $"Version {version} · {company}";
        AppLicense.Text = ReadNotice("LICENSE.txt");
        ThirdPartyNotices.Text = ReadNotice("THIRD-PARTY-NOTICES.txt");
    }

    /// <summary>
    /// Reads a bundled notice for display in the About dialog.
    /// </summary>
    private static string ReadNotice(string name)
    {
        using var stream = typeof(AboutWindow).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing embedded notice '{name}'.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Closes the About dialog.
    /// </summary>
    private void CloseWindow(object sender, ExecutedRoutedEventArgs e) => Close();
}
