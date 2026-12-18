using System.Windows.Controls;
using System.Windows.Media;
using DaywardGallery.Presentation.About;
using DaywardGallery.Presentation.Gallery;
using DaywardGallery.Presentation.Settings;
using DaywardGallery.Services.Wallpapers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace DaywardGallery.Tests.Presentation;

[TestClass]
public class WindowStyleTests
{
    /// <summary>
    /// Checks that Settings and About use the active Fluent window colors.
    /// </summary>
    [DoNotParallelize]
    [STATestMethod]
    public void SettingsAndAboutFollowFluentWindowColors()
    {
        using var workspace = new TestWorkspace();
        var settings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var service = new SettingService(workspace.GetPath("appsettings.json"), settings);
        var setup = new WallpaperSetupViewModel(service, settings, NullLogger<WallpaperSetupViewModel>.Instance,
            _ => { }, _ => { }, _ => { });
        var options = new WallpaperSetupWindow(setup);
        var about = new AboutWindow();
        try
        {
            // Replace the theme on the same windows without changing the desktop settings.
            var resources = new ResourceDictionary();
            options.Resources.MergedDictionaries.Insert(0, resources);
            about.Resources.MergedDictionaries.Insert(0, resources);
            foreach (var mode in new[] { "Dark", "Light", "HC" })
            {
                var uri = new Uri($"/PresentationFramework.Fluent;component/Themes/Fluent.{mode}.xaml", UriKind.Relative);
                var theme = (ResourceDictionary)Application.LoadComponent(uri);
                resources.MergedDictionaries.Clear();
                resources.MergedDictionaries.Add(theme);
                // Standalone test windows have no App.xaml. Supply the primary button's Fluent base style.
                var accent = (Style)theme["AccentButtonStyle"];
                resources["DaywardActionButton"] = accent;
                var reference = new Window { Resources = resources, Style = (Style)theme[typeof(Window)] };
                foreach (var window in new Window[] { options, about })
                {
                    Assert.AreEqual(reference.Background, window.Background);
                    Assert.AreEqual(reference.Foreground, window.Foreground);
                    Assert.AreEqual(300d, window.MinHeight);
                    Assert.IsTrue(window.UseLayoutRounding);
                }
                reference.Close();

                var secondary = (SolidColorBrush)theme[SystemParameters.HighContrast
                    ? "WindowForeground" : "TextFillColorSecondaryBrush"];
                Assert.AreEqual(secondary.Color, ((SolidColorBrush)about.VersionLabel.Foreground).Color);
                Assert.AreEqual(secondary.Color, ((SolidColorBrush)options.UpdateHelp.Foreground).Color);
                var primary = (SolidColorBrush)theme["TextFillColorPrimaryBrush"];
                Assert.AreEqual(primary.Color, ((SolidColorBrush)about.AppLicense.Foreground).Color);
                Assert.AreEqual(primary.Color, ((SolidColorBrush)about.ThirdPartyNotices.Foreground).Color);
                var close = ((Grid)about.Content).Children.OfType<Button>().Single();
                var footer = ((Grid)options.Content).Children.OfType<WrapPanel>().Single();
                var save = footer.Children.OfType<Button>().Single(button => button.IsDefault);
                Assert.AreSame(accent, save.Style);
                foreach (var button in footer.Children.OfType<Button>().Except([save]).Append(close))
                {
                    Assert.AreEqual(primary.Color, ((SolidColorBrush)button.Foreground).Color);
                }
            }
        }
        finally
        {
            options.Close();
            about.Close();
        }
    }

    /// <summary>
    /// Verifies text sizing and wrapping for long window headings and photo captions.
    /// </summary>
    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task WindowsKeepTextSizesAndWrapLongHeadingsAndCaptions()
    {
        using var workspace = new TestWorkspace();
        using var db = workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var settings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var gallery = new MainViewModel(settings, new WallpaperLibrary(db), NullLogger<MainViewModel>.Instance,
            action => action(), (_, _) => { });
        await gallery.Initialization;
        var service = new SettingService(workspace.GetPath("appsettings.json"), settings);
        var setup = new WallpaperSetupViewModel(service, settings, NullLogger<WallpaperSetupViewModel>.Instance,
            _ => { }, _ => { }, _ => { });

        var main = new MainWindow(gallery);
        var options = new WallpaperSetupWindow(setup);
        var about = new AboutWindow();
        Assert.AreEqual(20d, main.LibraryLabel.FontSize);
        Assert.AreEqual(20d, about.ProductLabel.FontSize);
        Assert.AreEqual(14d, about.VersionLabel.FontSize);
        Assert.AreEqual(TextWrapping.Wrap, about.VersionLabel.TextWrapping);

        var caption = ((StackPanel)main.Caption.Content).Children.OfType<TextBlock>().Last();
        Assert.AreEqual(14d, caption.FontSize);
        caption.Text = "Photo credit";
        var captionSize = new Size(240, double.PositiveInfinity);
        caption.Measure(captionSize);
        var shortHeight = caption.DesiredSize.Height;
        caption.Text = "Photo credit by a photographer with a longer name";
        caption.Measure(captionSize);
        Assert.AreEqual(shortHeight, caption.DesiredSize.Height);
        caption.Text = "Photo credit";
        caption.Measure(captionSize);
        Assert.AreEqual(shortHeight, caption.DesiredSize.Height);
        Assert.AreEqual(12d, main.PhotoFileDetails.FontSize);
        Assert.AreEqual(TextWrapping.NoWrap, main.PhotoFileDetails.TextWrapping);
        var section = new TextBlock { Style = (Style)options.FindResource("SectionHeading") };
        Assert.AreEqual(16d, section.FontSize);
        foreach (var text in new[] { caption, section, main.PhotoTitle })
        {
            text.Text = "A long line of text that needs more than one line in a narrow window";
            text.Measure(new Size(140, double.PositiveInfinity));
            Assert.IsGreaterThan(2 * text.FontSize, text.DesiredSize.Height);
        }
        Assert.IsGreaterThan(shortHeight, caption.DesiredSize.Height);

        foreach (var window in new Window[] { main, options, about })
        {
            Assert.AreEqual(14d, window.FontSize);
            window.Close();
        }
    }
}
