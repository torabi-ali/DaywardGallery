using System.Windows.Controls;
using DaywardGallery.Presentation.Common;
using DaywardGallery.Presentation.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace DaywardGallery.Tests.Presentation.Settings;

[TestClass]
public class WallpaperSetupWindowTests
{
    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void LongFolderPathKeepsAllThreeCardsScrollableAndActionsInView(bool isInstalled)
    {
        using var workspace = new TestWorkspace();
        var settings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var service = new SettingService(workspace.GetPath("appsettings.json"), settings);
        var setup = new WallpaperSetupViewModel(service, settings, NullLogger<WallpaperSetupViewModel>.Instance,
            _ => { }, _ => { }, _ => { });
        var window = new WallpaperSetupWindow(setup, isInstalled);
        try
        {
            window.UpdateControls.DataContext = new
            {
                UpdateMenuText = "Chec_k for and install updates",
                InstalledVersion = new Version(1, 4, 0),
                Update = new RelayCommand(() => { }, () => isInstalled),
                UpdateStatus = string.Empty
            };
            Assert.AreEqual(isInstalled, window.StartAtSignIn.IsEnabled);
            Assert.AreEqual(isInstalled, window.AutoUpdate.IsEnabled);

            setup.SelectBrowsedFolder(workspace.GetPath(new string('a', 200)));
            var layout = (Grid)window.Content;
            var size = new Size(window.MinWidth - 16, window.MinHeight - 40);
            layout.Measure(size);
            layout.Arrange(new Rect(size));
            layout.UpdateLayout();

            var scroll = layout.Children.OfType<ScrollViewer>().Single(view => Grid.GetRow(view) == 0);
            var sections = (StackPanel)scroll.Content;
            Assert.AreEqual(3, sections.Children.OfType<Border>().Count());
            Assert.AreEqual(setup.WallpaperFolder, window.FolderPath.Text);
            Assert.IsGreaterThan(0d, scroll.ScrollableHeight);
            Assert.AreEqual(0d, scroll.ScrollableWidth);
            Assert.IsTrue(window.FolderPath.ActualWidth <= scroll.ViewportWidth);

            Assert.IsFalse(window.IsUpdateButtonInView);
            scroll.ScrollToEnd();
            layout.UpdateLayout();
            Assert.IsTrue(window.IsUpdateButtonInView);
            Assert.AreEqual(isInstalled, window.UpdateButton.IsEnabled);
            Assert.IsTrue(window.UpdateButton.ActualWidth <= window.UpdateControls.ActualWidth);

            var footer = layout.Children.OfType<WrapPanel>().Single();
            foreach (var command in new[] { setup.SaveCommand, setup.CancelCommand })
            {
                var button = footer.Children.OfType<Button>().Single(item => item.Command == command);
                var bounds = button.TransformToAncestor(layout).TransformBounds(new Rect(button.RenderSize));
                Assert.IsGreaterThan(0d, bounds.Height);
                Assert.IsTrue(new Rect(layout.RenderSize).Contains(bounds));
            }
        }
        finally
        {
            window.Close();
        }
    }
}
