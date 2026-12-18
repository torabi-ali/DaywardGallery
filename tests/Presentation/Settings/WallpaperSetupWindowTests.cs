using System.Windows.Controls;
using DaywardGallery.Presentation;
using DaywardGallery.Presentation.Common;
using DaywardGallery.Presentation.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Forms = System.Windows.Forms;

namespace DaywardGallery.Tests.Presentation.Settings;

[TestClass]
public class WallpaperSetupWindowTests
{
    /// <summary>
    /// Checks that a delayed folder lookup cannot reopen a closed window.
    /// </summary>
    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task DelayedBrowseIgnoresClosedWindow()
    {
        using var workspace = new TestWorkspace();
        var settings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var service = new SettingService(workspace.GetPath("appsettings.json"), settings);
        var draft = new WallpaperSetupViewModel(service, settings, NullLogger<WallpaperSetupViewModel>.Instance,
            _ => { }, _ => { }, _ => { });
        var window = new WallpaperSetupWindow(draft, isInstalled: true);
        using var release = new ManualResetEventSlim();
        window.FolderExists = path =>
        {
            Assert.IsFalse(window.Dispatcher.CheckAccess());
            Assert.AreEqual(settings.BasePath, path);
            Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(5)));
            return false;
        };
        var browse = window.BrowseFolderAsync();
        Assert.IsTrue(window.NeedsAttention);
        await window.BrowseFolderAsync();
        window.Close();
        release.Set();
        await browse;
        Assert.IsFalse(window.NeedsAttention);
    }

    /// <summary>
    /// Verifies that exiting from the tray requires confirmation before discarding edits.
    /// </summary>
    [STATestMethod]
    [DoNotParallelize]
    [DataRow(null, true)]
    [DataRow("Return to Settings", false)]
    [DataRow("Escape", false)]
    [DataRow("Discard and exit", true)]
    public void TrayExitOnlyDiscardsEditsAfterExplicitConfirmation(string? choice, bool shouldExit)
    {
        using var workspace = new TestWorkspace();
        var settings = new ApplicationSettings { BasePath = workspace.DirectoryPath };
        var service = new SettingService(workspace.GetPath("appsettings.json"), settings);
        var draft = new WallpaperSetupViewModel(service, settings, NullLogger<WallpaperSetupViewModel>.Instance,
            _ => { }, _ => { }, _ => { });
        var window = new WallpaperSetupWindow(draft, isInstalled: true);
        try
        {
            if (choice is not null)
            {
                draft.SelectBrowsedFolder(workspace.GetPath("Draft"));
            }
            var prompt = new ExitPrompt();
            using var update = new CancellationTokenSource();
            var prompts = 0;
            Window? restored = null;
            var exit = prompt.ShowTrayExit(window, target => restored = target, (_, page) =>
            {
                prompts++;
                Assert.IsFalse(update.IsCancellationRequested);
                Assert.IsFalse(prompt.Closed.IsCompleted);
                Assert.IsFalse(prompt.Show("Confirm uninstall", () => true, update.Cancel));
                Assert.IsTrue(page.AllowCancel);
                Assert.AreEqual("&Return to Settings", page.DefaultButton?.Text);
                return choice == "Escape" ? Forms.TaskDialogButton.Cancel
                    : page.Buttons.Single(button => button.Text?.Replace("&", "") == choice);
            }, update.Cancel);

            Assert.AreEqual(shouldExit, exit);
            Assert.AreEqual(shouldExit, update.IsCancellationRequested);
            Assert.AreEqual(choice is null ? 0 : 1, prompts);
            Assert.AreSame(shouldExit ? null : window, restored);
            Assert.AreEqual(choice is null ? workspace.DirectoryPath : workspace.GetPath("Draft"), draft.FolderSetting);
            Assert.AreEqual(workspace.DirectoryPath, settings.BasePath);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Checks that a long path leaves all settings sections reachable and actions visible.
    /// </summary>
    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void LongFolderPathKeepsAllFourCardsScrollableAndActionsInView(bool isInstalled)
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
            Assert.IsTrue(window.AutoBing.IsEnabled);

            var path = workspace.GetPath(new string('a', 200));
            setup.WallpaperFolder = $"  \"{path}\"  ";
            var layout = (Grid)window.Content;
            var size = new Size(window.MinWidth - 16, window.MinHeight - 40);
            layout.Measure(size);
            layout.Arrange(new Rect(size));
            layout.UpdateLayout();

            var scroll = layout.Children.OfType<ScrollViewer>().Single(view => Grid.GetRow(view) == 0);
            var sections = (StackPanel)scroll.Content;
            Assert.AreEqual(4, sections.Children.OfType<Border>().Count());
            Assert.AreEqual(setup.WallpaperFolder, window.FolderPath.Text);
            Assert.AreEqual(true, window.AutoBing.IsChecked);
            window.AutoBing.SetCurrentValue(CheckBox.IsCheckedProperty, false);
            Assert.IsFalse(setup.AutomaticBingDownloads);
            Assert.IsGreaterThan(0d, scroll.ScrollableHeight);
            Assert.AreEqual(0d, scroll.ScrollableWidth);
            Assert.IsTrue(window.FolderPath.ActualWidth <= scroll.ViewportWidth);

            var slideshow = window.Slideshow;
            var actions = slideshow.Children.OfType<Button>().ToArray();
            Assert.AreEqual(2, actions.Length);
            Assert.AreSame(setup.CopyPathCommand, actions[0].Command);
            Assert.AreSame(setup.OpenBackgroundSettingsCommand, actions[1].Command);
            Assert.IsTrue(actions.All(button => button.IsTabStop && button.ActualWidth <= slideshow.ActualWidth));
            var preview = slideshow.Children.OfType<TextBlock>().Single(text => text.Text == path);
            Assert.AreEqual(TextWrapping.Wrap, preview.TextWrapping);
            Assert.IsTrue(preview.ActualWidth <= slideshow.ActualWidth);
            setup.SelectBrowsedFolder(workspace.DirectoryPath);
            Assert.AreEqual(workspace.DirectoryPath, preview.Text);

            Assert.IsFalse(window.IsUpdateButtonInView);
            scroll.ScrollToEnd();
            layout.UpdateLayout();
            Assert.IsTrue(window.IsUpdateButtonInView);
            Assert.AreEqual(isInstalled, window.UpdateButton.IsEnabled);
            Assert.IsTrue(window.UpdateButton.ActualWidth <= window.UpdateControls.ActualWidth);

            var footer = layout.Children.OfType<WrapPanel>().Single();
            Assert.AreSame(setup.SaveCommand, footer.Children.OfType<Button>().Single(item => item.IsDefault).Command);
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
