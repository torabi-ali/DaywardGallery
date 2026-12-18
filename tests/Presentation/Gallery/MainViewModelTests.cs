using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DaywardGallery.Presentation;
using DaywardGallery.Presentation.Gallery;
using DaywardGallery.Services.Wallpapers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Forms = System.Windows.Forms;

namespace DaywardGallery.Tests.Presentation.Gallery;

[TestClass]
public class MainViewModelTests
{
    private readonly TestWorkspace _workspace = new();

    /// <summary>
    /// Checks that late file checks cannot override selection or visibility changes and that reconnect works.
    /// </summary>
    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task SlowFilePollIgnoresChangedSelectionHideAndExitAndRecoversOnReconnect()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        WritePhoto(folder, "first.png", DateTime.UtcNow);
        WritePhoto(folder, "second.png", DateTime.UtcNow);
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder });
        await gallery.Initialization;
        var window = new MainWindow(gallery) { ShowActivated = false, ShowInTaskbar = false, Left = -10000 };
        using var release = new ManualResetEventSlim();
        var calls = 0;
        var online = false;
        gallery.FileExists = _ =>
        {
            Assert.IsFalse(window.Dispatcher.CheckAccess());
            Interlocked.Increment(ref calls);
            Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(5)));
            return online;
        };

        try
        {
            window.PhotoList.ItemContainerStyle = null;
            window.PreviewImage.Visibility = Visibility.Collapsed;
            window.Show();
            var poll = gallery.CheckSelectedFileAsync();
            Assert.AreSame(poll, gallery.CheckSelectedFileAsync());
            window.PhotoList.SelectedIndex = 1;
            var second = gallery.Images[1];
            Assert.AreSame(second, gallery.SelectedImage);
            release.Set();
            await poll;
            Assert.AreEqual(1, calls);
            Assert.AreSame(second, gallery.PreviewPhoto);

            release.Reset();
            poll = gallery.CheckSelectedFileAsync();
            window.Hide();
            release.Set();
            await poll;
            Assert.AreSame(second, gallery.PreviewPhoto);

            window.Show();
            await gallery.CheckSelectedFileAsync();
            Assert.IsNull(gallery.PreviewPhoto);
            online = true;
            await gallery.CheckSelectedFileAsync();
            Assert.AreSame(second, gallery.PreviewPhoto);

            release.Reset();
            online = false;
            poll = gallery.CheckSelectedFileAsync();
            await gallery.StopRefreshAsync();
            release.Set();
            await poll;
            Assert.AreSame(second, gallery.PreviewPhoto);
        }
        finally
        {
            release.Set();
            window.Close();
        }
    }

    /// <summary>
    /// Verifies that confirmation animation honors Windows settings and clears when hidden.
    /// </summary>
    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task ConfirmationFollowsWindowsMotionSettingAndClearsWhenHidden()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = _workspace.DirectoryPath });
        await gallery.Initialization;
        var window = new MainWindow(gallery)
        {
            ShowActivated = false,
            ShowInTaskbar = false,
            Left = -10000,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        try
        {
            window.Show();
            window.ShowToast("First");
            window.ShowToast("Second");
            Assert.AreEqual("Second", window.ToastText.Text);
            Assert.AreEqual(SystemParameters.ClientAreaAnimation, window.ToastPanel.HasAnimatedProperties);
            window.Hide();
            Assert.IsFalse(window.ToastPanel.HasAnimatedProperties);
            window.Show();
            Assert.AreEqual(Visibility.Collapsed, window.ToastPanel.Visibility);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Checks that scheduled scans preserve the preview until its file changes or disappears.
    /// </summary>
    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task ScheduledRefreshKeepsPreviewUntilFileChangesOrIsRemoved()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var path = WritePhoto(folder, "selected.jpg", DateTime.UtcNow);
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder });
        await gallery.Initialization;
        var window = new MainWindow(gallery);
        try
        {
            window.PhotoList.Visibility = Visibility.Collapsed;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            var bitmap = BitmapSource.Create(80, 40, 96, 96, PixelFormats.Gray8, null,
                new byte[80 * 40], 80);
            window.PreviewImage.Source = bitmap;
            var other = WritePhoto(folder, "new.jpg", DateTime.UtcNow.AddMinutes(1));
            await gallery.ScheduledRefreshAsync(false);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(path, gallery.SelectedImage?.Path);
            Assert.AreSame(gallery.SelectedImage, window.PhotoList.SelectedItem);
            Assert.AreSame(bitmap, window.PreviewImage.Source);

            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(2));
            await gallery.ScheduledRefreshAsync(false);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.IsNull(window.PreviewImage.Source);

            File.Delete(path);
            await gallery.ScheduledRefreshAsync(false);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(other, gallery.SelectedImage?.Path);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Verifies preview scaling across layouts and cleanup when the file disappears.
    /// </summary>
    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task PreviewFillsViewportWithoutDistortionAcrossLayoutsAndClearsWhenFileDisappears()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var path = WritePhoto(folder, "local.jpg", DateTime.UtcNow);
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder });
        await gallery.Initialization;
        var selected = gallery.SelectedImage;
        var window = new MainWindow(gallery);
        try
        {
            window.PhotoList.Visibility = Visibility.Collapsed;
            var content = (FrameworkElement)window.Content;
            // Measures and arranges the gallery at a specific viewport size.
            void Resize(double width, double height)
            {
                var size = new Size(width, height);
                content.Measure(size);
                content.Arrange(new Rect(size));
                content.UpdateLayout();
            }

            Resize(960, 500);
            foreach (var (width, height) in new[] { (80, 40), (40, 80) })
            {
                var photo = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null,
                    new byte[width * height], width);
                window.PreviewImage.Source = photo;
                foreach (var size in new[] { new Size(960, 500), new Size(340, 620) })
                {
                    Resize(size.Width, size.Height);
                    Assert.AreEqual(Visibility.Visible, window.Library.Visibility);
                    Assert.AreSame(photo, window.PreviewImage.Source);
                    var image = window.PreviewImage;
                    Assert.AreEqual((double)width / height, image.ActualWidth / image.ActualHeight, 0.01);
                    var viewport = window.PhotoViewport;
                    var bounds = image.TransformToVisual(viewport).TransformBounds(new Rect(image.RenderSize));
                    Assert.IsTrue(bounds.Width >= viewport.ActualWidth - 0.01);
                    Assert.IsTrue(bounds.Height >= viewport.ActualHeight - 0.01);
                    Assert.AreEqual(viewport.ActualWidth / 2, bounds.Left + bounds.Width / 2, 0.01);
                    Assert.AreEqual(viewport.ActualHeight / 2, bounds.Top + bounds.Height / 2, 0.01);
                    Assert.AreEqual(new Rect(viewport.RenderSize), viewport.Clip.Bounds);
                }

                Assert.AreEqual(Visibility.Visible, window.Library.Visibility);
                Assert.AreEqual(1, Grid.GetRow(window.Preview));
                Assert.AreSame(selected, gallery.SelectedImage);
                Resize(960, 500);
                Assert.AreEqual(1, Grid.GetColumn(window.Preview));
            }

            File.Delete(path);
            await gallery.CheckSelectedFileAsync();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(Visibility.Visible, window.Library.Visibility);
            Assert.IsNull(window.PreviewImage.Photo);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Checks access to photo actions and Bing recovery at the smallest gallery size.
    /// </summary>
    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    [DataRow(1.0, "Light")]
    [DataRow(1.5, "Dark")]
    [DataRow(2.0, "HC")]
    public async Task MinimumGalleryKeepsPhotoAndBingRecoveryUsable(double scale, string theme)
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        for (var i = 0; i < 12; i++)
        {
            WritePhoto(folder, $"{i}.jpg", DateTime.UtcNow.AddMinutes(-i));
        }
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder },
            bingDownloader: new TestDownloader { Result = BingDownloadResult.Failed });
        await gallery.Initialization;
        var selected = gallery.Images.First();
        selected.BingDetails = new(new string('T', 120), new string('C', 200), null, null, null,
            new Uri("https://www.bing.com/th?id=test"), "en-US", "{}");
        var window = new MainWindow(gallery);
        try
        {
            // Use standard rows because the custom template needs resources from App.xaml.
            window.PhotoList.ItemContainerStyle = null;
            var uri = new Uri($"/PresentationFramework.Fluent;component/Themes/Fluent.{theme}.xaml", UriKind.Relative);
            window.Resources.MergedDictionaries.Insert(0, (ResourceDictionary)Application.LoadComponent(uri));
            var content = (FrameworkElement)window.Content;
            VisualTreeHelper.SetRootDpi(content, new DpiScale(scale, scale));
            // Applies the requested dimensions before checking the compact layout.
            void Layout(double width, double height)
            {
                var size = new Size(width, height);
                content.Measure(size);
                content.Arrange(new Rect(size));
                content.UpdateLayout();
            }

            Layout(304, 261);
            Assert.AreEqual(scale, VisualTreeHelper.GetDpi(content).DpiScaleX);
            Assert.AreEqual(Visibility.Hidden, window.Library.Visibility);
            Assert.AreEqual("Show list", new ButtonAutomationPeer(window.SwitchViewButton).GetName());
            foreach (var (width, height) in new[] { (160, 90), (90, 160) })
            {
                window.PreviewImage.Source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8,
                    null, new byte[width * height], width);
                Layout(304, 261);
                Assert.IsGreaterThan(70d, window.PhotoViewport.ActualHeight);
                Assert.IsGreaterThan(70d, window.PreviewImage.ActualHeight);
                Assert.IsTrue(window.Caption.ScrollableHeight > 0);
                Assert.AreEqual(Visibility.Visible, window.RetryButton.Visibility);
                Assert.IsTrue(window.Actions.TranslatePoint(new Point(0, window.Actions.ActualHeight),
                    window.RefreshFooter).Y <= 0);
                double right = 0;
                foreach (Button button in window.Actions.Children)
                {
                    Assert.AreEqual(Visibility.Visible, button.Visibility);
                    var left = button.TranslatePoint(new Point(), window.Actions).X;
                    Assert.IsTrue(left >= right);
                    Assert.IsGreaterThanOrEqualTo(40d, button.ActualHeight);
                    Assert.IsGreaterThanOrEqualTo(40d, button.ActualWidth);
                    right = left + button.ActualWidth;
                    Assert.IsTrue(right <= window.Actions.ActualWidth);
                }
            }

            // Activates the control that switches between the photo and list.
            void SwitchView()
            {
                window.SwitchViewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout(304, 261);
            }

            SwitchView();
            Assert.AreEqual("Show photo", new ButtonAutomationPeer(window.SwitchViewButton).GetName());
            Assert.AreEqual(Visibility.Visible, window.Library.Visibility);
            Assert.AreEqual(Visibility.Collapsed, window.Preview.Visibility);
            Assert.IsGreaterThan(60d, window.PhotoList.ActualHeight);
            foreach (Button button in window.Toolbar.Children)
            {
                Assert.IsTrue(button.IsTabStop);
                Assert.IsTrue(button.Focusable);
                Assert.IsGreaterThanOrEqualTo(40d, button.ActualWidth);
                Assert.IsGreaterThanOrEqualTo(40d, button.ActualHeight);
            }
            Assert.HasCount(2, window.Toolbar.Children);
            Assert.AreSame(window.RefreshButton, window.Toolbar.Children[0]);
            Assert.AreSame(window.WallpaperSetupButton, window.Toolbar.Children[1]);
            var help = AutomationProperties.GetHelpText(window.RefreshButton);
            StringAssert.Contains(help, gallery.RefreshStatus);
            StringAssert.Contains(help, gallery.RefreshHistory);
            Assert.AreEqual(Visibility.Visible, window.LibraryLabel.Visibility);
            Assert.IsTrue(window.SourcePicker.IsTabStop);
            Assert.IsGreaterThan(0d, window.SourcePicker.ActualWidth);
            Assert.AreEqual(window.Library.ActualWidth, window.PhotoSearch.ActualWidth, 1d);
            Assert.AreEqual(Visibility.Collapsed, window.ClearSearchButton.Visibility);
            var iconRight = window.SourcePicker.ActualWidth + window.SourcePicker.Margin.Left;
            Assert.IsTrue(iconRight <= window.PhotoSearch.Padding.Left);
            Assert.AreEqual("Search wallpapers", window.SearchHint.Text);
            var row = window.PhotoList.ItemContainerGenerator.ContainerFromIndex(0);
            var panel = (VirtualizingStackPanel)VisualTreeHelper.GetParent(row);
            panel.SetVerticalOffset(4);
            Layout(304, 261);
            Assert.AreEqual(4d, panel.VerticalOffset);
            SwitchView();
            SwitchView();
            Assert.AreEqual(4d, panel.VerticalOffset);
            Assert.HasCount(2, window.Actions.Children);
            foreach (var width in new[] { 336, 456 })
            {
                Layout(width, 700);
                Assert.IsTrue(window.LibraryHeading.ActualWidth + window.Toolbar.ActualWidth <= window.Library.ActualWidth + 1);
            }
            Assert.AreEqual(Visibility.Visible, window.LibraryLabel.Visibility);
            Assert.IsInstanceOfType<TextBlock>(window.RefreshButton.Content);
            Assert.IsInstanceOfType<TextBlock>(window.WallpaperSetupButton.Content);
            Layout(960, 500);
            Assert.AreEqual(Visibility.Collapsed, window.SwitchViewButton.Visibility);
            Assert.AreEqual(Visibility.Visible, window.Preview.Visibility);
            Assert.AreEqual(1, Grid.GetColumn(window.Preview));
            Assert.AreSame(selected, window.PhotoList.SelectedItem);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Checks that photo actions fit the preview and reflect the current selection.
    /// </summary>
    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task PhotoActionsAdaptToPreviewWidthAndSelection()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        WritePhoto(folder, "local.jpg", DateTime.UtcNow);
        WritePhoto(folder, "bing.jpg", DateTime.UtcNow.AddMinutes(-1));
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder });
        await gallery.Initialization;
        var bing = gallery.Images.Single(photo => photo.Name == "bing.jpg");
        bing.BingDetails = new("Title", "Credit", null, null, null, new Uri("https://www.bing.com/th?id=test"),
            "en-US", "{}");
        var window = new MainWindow(gallery);
        try
        {
            // The list row template requires brand resources from App.xaml.
            window.PhotoList.Visibility = Visibility.Collapsed;
            var content = (FrameworkElement)window.Content;
            // Exercise exact width thresholds even after another window initializes fractional display scaling.
            content.UseLayoutRounding = false;
            var source = window.PhotoSourceButton;
            foreach (var photo in gallery.Images)
            {
                gallery.SelectedImage = photo;
                foreach (var width in new[] { 444, 443, 380, 379, 288, 444 })
                {
                    var size = new Size(width + 16, 500);
                    content.Measure(size);
                    content.Arrange(new Rect(size));
                    content.UpdateLayout();
                    Assert.AreEqual((double)width, window.Preview.ActualWidth);
                    Assert.AreEqual(40d, window.FolderButton.ActualWidth, 1d);
                    Assert.AreSame(gallery.ShowInFolderCommand, window.FolderButton.Command);
                    Assert.AreEqual(photo == bing, source.Visibility == Visibility.Visible);
                    if (photo == bing)
                    {
                        Assert.AreEqual("Photo source", AutomationProperties.GetName(source));
                        Assert.AreEqual("Photo source (Alt+P)", source.ToolTip);
                        Assert.AreSame(window.PhotoDetails, source.Parent);
                    }
                }
            }

            gallery.SelectedImage = bing;
            var menu = source.ContextMenu!;
            menu.PlacementTarget = source;
            menu.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(Visibility.Collapsed, ((MenuItem)menu.Items[0]).Visibility);
            Assert.AreEqual(Visibility.Visible, ((MenuItem)menu.Items[1]).Visibility);
            Assert.HasCount(3, menu.Items);
            Assert.AreEqual("_Copy copyright text", ((MenuItem)menu.Items[2]).Header);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Removes the gallery fixtures and temporary database.
    /// </summary>
    [TestCleanup]
    public void DeleteTemporaryDirectory() => _workspace.Dispose();

    /// <summary>
    /// Checks that background failures are announced once per outage and downloads are reported.
    /// </summary>
    [TestMethod]
    public async Task BackgroundRefreshReportsDownloadsAndNewFailuresOnceUntilRecovery()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var downloader = new TestDownloader();
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = _workspace.GetPath("Photos") },
            bingDownloader: downloader);
        await gallery.Initialization;
        List<(string Message, bool Warning)> notifications = [];
        gallery.BackgroundRefreshNotification += (message, warning) => notifications.Add((message, warning));

        await gallery.ScheduledRefreshAsync(false);
        downloader.Result = BingDownloadResult.MetadataUpdated;
        await gallery.ScheduledRefreshAsync(false);
        downloader.Result = BingDownloadResult.Paused;
        await gallery.ScheduledRefreshAsync(false);
        Assert.AreEqual(PauseMessage, gallery.RefreshStatus);
        Assert.IsFalse(gallery.RetryRefreshCommand.CanExecute(null));
        Assert.IsEmpty(notifications);

        downloader.Result = BingDownloadResult.Downloaded | BingDownloadResult.Failed;
        await gallery.ScheduledRefreshAsync(false);
        downloader.Result = BingDownloadResult.Failed;
        await gallery.ScheduledRefreshAsync(false);
        Assert.AreEqual(("Downloaded new Bing wallpapers. Some updates failed.", true),
            notifications.Single());

        await gallery.RefreshAsync(manual: true);
        Assert.HasCount(2, notifications);
        downloader.Result = BingDownloadResult.Downloaded;
        await gallery.ScheduledRefreshAsync(false);
        Assert.AreEqual(("Downloaded new Bing wallpapers.", false), notifications.Last());
        downloader.Result = BingDownloadResult.Failed;
        await gallery.ScheduledRefreshAsync(false);
        Assert.HasCount(4, notifications);
        Assert.AreEqual(("Could not update Bing wallpapers.", true), notifications.Last());
    }

    /// <summary>
    /// Verifies that unrelated folder scans and pauses leave an unresolved Bing warning visible.
    /// </summary>
    [TestMethod]
    public async Task BackgroundBingWarningSurvivesLocalScansPausesAndFolderFailures()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var settings = new ApplicationSettings { BasePath = folder };
        var downloader = new TestDownloader();
        var gallery = CreateViewModel(db, settings, bingDownloader: downloader);
        await gallery.Initialization;
        List<string> warnings = [];
        var service = new NotificationService(() => false, _ => Assert.Fail("Unexpected toast."),
            (message, warning) =>
            {
                if (warning)
                {
                    warnings.Add(message);
                }
            });
        gallery.BackgroundRefreshNotification += service.ShowBackgroundRefresh;
        gallery.NotificationRequested += message => service.Show(message);

        const string bing = "Could not update Bing wallpapers.";
        const string unavailable = "Wallpaper folder unavailable. Choose a folder in Settings.";
        downloader.Result = BingDownloadResult.Failed;
        await gallery.ScheduledRefreshAsync(false);
        gallery.AllowManualBingCheck = () => false;
        await gallery.RefreshAsync(manual: true);
        gallery.AllowManualBingCheck = () => true;
        downloader.Result = BingDownloadResult.Paused;
        await gallery.ScheduledRefreshAsync(false);
        downloader.Result = BingDownloadResult.Failed;
        await gallery.ScheduledRefreshAsync(false);
        Assert.AreEqual(bing, warnings.Single());
        Assert.AreEqual(bing, gallery.GalleryRefreshStatus);
        Assert.IsTrue(gallery.RetryRefreshCommand.CanExecute(null));

        Directory.Move(folder, _workspace.GetPath("Original"));
        File.WriteAllText(folder, "Block folder creation");
        await gallery.ScheduledRefreshAsync(false);
        await gallery.ScheduledRefreshAsync(false);
        File.Delete(folder);
        await gallery.ScheduledRefreshAsync(false);
        CollectionAssert.AreEqual(new[] { bing, unavailable }, warnings);

        await gallery.RefreshAsync(manual: true);
        Assert.HasCount(3, warnings);
        downloader.Result = BingDownloadResult.Current;
        await gallery.ScheduledRefreshAsync(false);
        downloader.Result = BingDownloadResult.Failed;
        await gallery.ScheduledRefreshAsync(false);
        settings.BasePath = _workspace.GetPath("Other");
        await gallery.ScheduledRefreshAsync(false);
        CollectionAssert.AreEqual(new[] { bing, unavailable, bing, bing, bing }, warnings);
    }

    private const string PauseMessage = "Windows network or power settings paused Bing downloads. " +
        "Downloads resume on the next scan after restrictions clear.";

    /// <summary>
    /// Checks that pausing Bing preserves the selection and resuming clears the warning.
    /// </summary>
    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task BingPauseKeepsSelectionAndClearsAfterRecovery()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var selected = WritePhoto(folder, "first.jpg", DateTime.UtcNow.AddDays(-2));
        WritePhoto(folder, "second.jpg", DateTime.UtcNow.AddDays(-1));
        var downloader = new TestDownloader { Result = BingDownloadResult.Paused };
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder }, bingDownloader: downloader);
        await gallery.Initialization;
        gallery.SelectedImage = gallery.Images.Single(image => image.Path == selected);
        var window = new MainWindow(gallery);
        try
        {
            List<(string Message, bool Warning)> notifications = [];
            gallery.BackgroundRefreshNotification += (message, warning) => notifications.Add((message, warning));
            await gallery.ScheduledRefreshAsync(false);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(Visibility.Visible, window.RefreshFooter.Visibility);
            Assert.AreEqual(PauseMessage, window.RefreshFeedback.Text);
            Assert.AreEqual(Visibility.Collapsed, window.RefreshWarningIcon.Visibility);
            Assert.AreEqual(Visibility.Collapsed, window.RetryButton.Visibility);
            Assert.IsEmpty(notifications);

            downloader.Result |= BingDownloadResult.Downloaded;
            downloader.OnCheck = () =>
            {
                WritePhoto(folder, "new.jpg", DateTime.UtcNow);
                return Task.CompletedTask;
            };
            await gallery.ScheduledRefreshAsync(false);
            Assert.AreEqual(3, gallery.TotalImageCount);
            Assert.AreEqual(selected, gallery.SelectedImage?.Path);
            Assert.AreEqual(PauseMessage, window.RefreshFeedback.Text);
            Assert.AreEqual(("Downloaded new Bing wallpapers.", false), notifications.Single());

            downloader.OnCheck = null;
            downloader.Result = BingDownloadResult.Current;
            await gallery.ScheduledRefreshAsync(false);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(Visibility.Collapsed, window.RefreshFooter.Visibility);
            Assert.IsNull(gallery.GalleryRefreshStatus);
            Assert.AreEqual(selected, gallery.SelectedImage?.Path);
            Assert.HasCount(1, notifications);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Verifies that a partial download displays the new photo and keeps retry available.
    /// </summary>
    [TestMethod]
    public async Task PartialDownloadShowsNewPhotoAndOffersRetry()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var downloader = new TestDownloader { Result = BingDownloadResult.Failed };
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder }, bingDownloader: downloader);
        await gallery.Initialization;
        List<(string Message, bool Warning)> notifications = [];
        gallery.BackgroundRefreshNotification += (message, warning) => notifications.Add((message, warning));

        downloader.Result = BingDownloadResult.Downloaded | BingDownloadResult.Failed;
        downloader.OnCheck = () =>
        {
            WritePhoto(folder, "new.jpg", DateTime.UtcNow);
            return Task.CompletedTask;
        };
        await gallery.ScheduledRefreshAsync(false);

        Assert.AreEqual(Path.Combine(folder, "new.jpg"), gallery.Images.Single().Path);
        Assert.IsTrue(gallery.RetryRefreshCommand.CanExecute(null));
        Assert.AreEqual("Downloaded new Bing wallpapers. Some updates failed.", gallery.GalleryRefreshStatus);
        Assert.AreEqual((gallery.GalleryRefreshStatus, true), notifications.Single());
    }

    /// <summary>
    /// Checks that new credits appear immediately and a partial failure prompts only one warning.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task PartialMetadataUpdateShowsCreditAndWarnsOnceUntilSuccessfulRetry(bool paused)
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var file = new FileInfo(WritePhoto(folder, "existing.jpg", DateTime.UtcNow));
        var downloader = new TestDownloader();
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder }, bingDownloader: downloader);
        await gallery.Initialization;
        Assert.IsNull(gallery.SelectedImage?.BingDetails);
        List<(string Message, bool Warning)> notifications = [];
        gallery.BackgroundRefreshNotification += (message, warning) => notifications.Add((message, warning));

        downloader.OnCheck = () => new WallpaperLibrary(db).SaveBingMetadataAsync(new()
        {
            Path = file.FullName,
            ModifiedUtc = file.LastWriteTimeUtc,
            FileLength = file.Length,
            Market = "en-US",
            ImageUrl = "https://www.bing.com/th?id=existing",
            ArchiveEntry = """{"copyright":"Photo credit"}"""
        }, CancellationToken.None);
        downloader.Result = BingDownloadResult.MetadataUpdated | BingDownloadResult.Failed;
        if (paused)
        {
            downloader.Result |= BingDownloadResult.Paused;
        }
        await gallery.ScheduledRefreshAsync(false);

        const string message = "Updated Bing photo details. Some updates failed.";
        Assert.AreEqual("Photo credit", gallery.SelectedImage?.BingDetails?.Copyright);
        Assert.IsTrue(gallery.RetryRefreshCommand.CanExecute(null));
        Assert.AreEqual(message, gallery.GalleryRefreshStatus);
        downloader.OnCheck = null;
        downloader.Result = BingDownloadResult.Failed;
        await gallery.ScheduledRefreshAsync(false);
        Assert.AreEqual("Could not update Bing wallpapers.", gallery.GalleryRefreshStatus);
        Assert.AreEqual((message, true), notifications.Single());

        downloader.Result = BingDownloadResult.Current;
        await gallery.RefreshAsync(manual: true);
        Assert.IsNull(gallery.GalleryRefreshStatus);
        Assert.IsFalse(gallery.RetryRefreshCommand.CanExecute(null));
        downloader.Result = BingDownloadResult.Failed;
        await gallery.ScheduledRefreshAsync(false);
        Assert.AreEqual(("Could not update Bing wallpapers.", true), notifications.Last());
    }

    /// <summary>
    /// Verifies consistent manual check feedback in the gallery and in Windows.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ManualBingCheckUsesSameMessageForToastAndWindows(bool downloaded)
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        WritePhoto(folder, "existing.jpg", DateTime.UtcNow);
        var downloader = new TestDownloader();
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder }, bingDownloader: downloader);
        await gallery.Initialization;
        downloader.Result = downloaded ? BingDownloadResult.Downloaded : BingDownloadResult.Current;

        var active = true;
        List<string> toasts = [];
        List<(string Message, bool Warning)> windows = [];
        var service = new NotificationService(() => active, toasts.Add,
            (message, warning) => windows.Add((message, warning)));
        gallery.NotificationRequested += message => service.Show(message);
        gallery.BackgroundRefreshNotification += service.ShowBackgroundRefresh;

        await gallery.RefreshAsync(manual: true);
        var expected = downloaded ? "Downloaded new Bing wallpapers." : "Bing checked. No new wallpapers.";
        Assert.AreEqual(expected, gallery.RefreshStatus);
        Assert.AreEqual(expected, toasts.Single());
        Assert.IsEmpty(windows);

        active = false;
        await gallery.RefreshAsync(manual: true);
        Assert.AreEqual((expected, false), windows.Single());
        Assert.HasCount(1, toasts);
    }

    /// <summary>
    /// Checks manual success feedback and suppression of repeated scheduled folder warnings.
    /// </summary>
    [TestMethod]
    public async Task ManualRefreshReportsSuccessAndRepeatedFolderErrorsStayQuietOnSchedule()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var settings = new ApplicationSettings { BasePath = _workspace.GetPath("Photos") };
        var gallery = CreateViewModel(db, settings);
        await gallery.Initialization;
        List<string> messages = [];
        gallery.BackgroundRefreshNotification += (message, _) => messages.Add(message);
        await gallery.RefreshAsync(manual: true);
        Assert.AreEqual("No photos in this folder.", messages.Single());

        settings.BasePath = WritePhoto(settings.BasePath, "file.jpg", DateTime.UtcNow);
        await gallery.ScheduledRefreshAsync(false);
        await gallery.ScheduledRefreshAsync(false);
        Assert.HasCount(2, messages);
        Assert.AreEqual("Wallpaper folder unavailable. Choose a folder in Settings.", messages.Last());
    }

    /// <summary>
    /// Verifies that scans clear the busy indicator on both success and failure.
    /// </summary>
    [TestMethod]
    public async Task BusyStateClearsAfterSuccessfulAndFailedScans()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var settings = new ApplicationSettings { BasePath = _workspace.GetPath("Photos") };
        var gallery = CreateViewModel(db, settings);
        await gallery.Initialization;
        Assert.IsFalse(gallery.IsRefreshing);
        List<bool> states = [];
        gallery.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.IsRefreshing))
            {
                states.Add(gallery.IsRefreshing);
            }
        };

        await gallery.RefreshAsync();
        settings.BasePath = WritePhoto(settings.BasePath, "file.jpg", DateTime.UtcNow);
        await gallery.RefreshAsync();

        Assert.IsTrue(gallery.CanRetryRefresh);
        CollectionAssert.AreEqual(new[] { true, false, true, false }, states);
    }

    /// <summary>
    /// Checks that a manual refresh scans local photos and contacts Bing.
    /// </summary>
    [TestMethod]
    public async Task ManualRefreshScansFolderAndChecksBing()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var downloader = new TestDownloader();
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder }, bingDownloader: downloader);
        await gallery.Initialization;
        var photo = WritePhoto(folder, "local.jpg", DateTime.UtcNow);
        StringAssert.Contains(gallery.RefreshHistory, "No successful Bing check recorded");
        var prompted = false;
        gallery.AllowManualBingCheck = () => prompted = true;

        await gallery.RefreshAsync(manual: true);

        Assert.AreEqual(photo, gallery.Images.Single().Path);
        Assert.IsTrue(prompted);
        Assert.AreEqual("Bing checked. No new wallpapers.", gallery.RefreshStatus);
        StringAssert.StartsWith(gallery.RefreshHistory, "Folder scanned ");
        CollectionAssert.AreEqual(new[] { false, true }, downloader.Checks);
    }

    /// <summary>
    /// Verifies that local-only mode survives restarts and folder changes until downloads resume.
    /// </summary>
    [TestMethod]
    public async Task LocalOnlyRestartAndFolderChangesSkipBingUntilReenabled()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var defaults = new ApplicationSettings { BasePath = _workspace.GetPath("Photos") };
        var service = new SettingService(_workspace.GetPath("appsettings.json"), defaults);
        service.SaveData(defaults with { AutomaticBingDownloads = false });
        var settings = service.Load();
        var success = DateTimeOffset.UtcNow.AddDays(-1);
        var downloader = new TestDownloader { LastSuccessfulCheck = success };
        var gallery = CreateViewModel(db, settings, bingDownloader: downloader);
        await gallery.Initialization;
        StringAssert.Contains(gallery.RefreshHistory, $"Last successful Bing check {success.LocalDateTime:g}");
        settings.BasePath = _workspace.GetPath("Other");
        await gallery.RefreshAsync();
        var photo = WritePhoto(settings.BasePath, "local.jpg", DateTime.UtcNow);
        var prompts = 0;
        gallery.AllowManualBingCheck = () => ++prompts > 1;
        await gallery.RefreshAsync();
        Assert.AreEqual(photo, gallery.Images.Single().Path);
        await gallery.ScheduledRefreshAsync(false);
        Assert.AreEqual(0, prompts);
        Assert.AreEqual(0, downloader.Checks.Count);

        await gallery.RefreshAsync(manual: true);
        Assert.AreEqual(0, downloader.Checks.Count);
        await gallery.RefreshAsync(manual: true);
        Assert.AreEqual(2, prompts);
        Assert.IsFalse(settings.AutomaticBingDownloads);
        CollectionAssert.AreEqual(new[] { true }, downloader.Checks);

        settings.AutomaticBingDownloads = true;
        await gallery.ScheduledRefreshAsync(false);
        CollectionAssert.AreEqual(new[] { true, false }, downloader.Checks);
    }

    /// <summary>
    /// Checks that energy saver suspends scheduled scans and that they resume when it ends.
    /// </summary>
    [TestMethod]
    public async Task EnergySaverSkipsScheduledScansUntilDisabled()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder });
        await gallery.Initialization;
        var photo = WritePhoto(folder, "local.jpg", DateTime.UtcNow);

        await gallery.ScheduledRefreshAsync(energySaverEnabled: true);
        Assert.AreEqual(0, gallery.TotalImageCount);

        await gallery.ScheduledRefreshAsync(energySaverEnabled: false);
        Assert.AreEqual(photo, gallery.Images.Single().Path);
    }

    /// <summary>
    /// Verifies that a hidden gallery respects the user's network decision during manual refresh.
    /// </summary>
    [TestMethod]
    [DataRow(2u, "Refresh folder only", false)]
    [DataRow(4u, "Check Bing", true)]
    [DataRow(2u, "Dismiss", false)]
    [DataRow(1u, null, true)]
    public async Task ManualRefreshWithoutVisibleWindowRespectsNetworkChoice(uint cost, string? choice, bool check)
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var downloader = new TestDownloader { Result = BingDownloadResult.Failed };
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder }, bingDownloader: downloader);
        await gallery.Initialization;
        var photo = WritePhoto(folder, "local.jpg", DateTime.UtcNow);
        var prompts = 0;
        var metered = WindowsBackgroundActivity.ClassifyNetworkCost(0, cost).Metered;
        gallery.AllowManualBingCheck = () => AppMenuCommands.AllowManualBingCheck(metered, null, (handle, page) =>
        {
            prompts++;
            Assert.AreEqual(IntPtr.Zero, handle);
            Assert.IsTrue(page.AllowCancel);
            Assert.AreEqual("&Refresh folder only", page.DefaultButton?.Text);
            return choice == "Dismiss" ? Forms.TaskDialogButton.Cancel
                : page.Buttons.Single(button => button.Text?.Replace("&", "") == choice);
        });
        downloader.Result = BingDownloadResult.Current;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        gallery.NotificationRequested += _ => finished.TrySetResult();

        Assert.IsTrue(gallery.RetryRefreshCommand.CanExecute(null));
        gallery.RetryRefreshCommand.Execute(null);
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.AreEqual(choice is null ? 0 : 1, prompts);
        Assert.AreEqual(photo, gallery.Images.Single().Path);
        CollectionAssert.AreEqual(check ? new[] { false, true } : new[] { false }, downloader.Checks);
    }

    /// <summary>
    /// Checks that a manual request cannot bypass restrictions on a running automatic scan.
    /// </summary>
    [TestMethod]
    public async Task ManualRefreshDuringScheduledScanKeepsAutomaticRestrictions()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var downloader = new TestDownloader();
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder }, bingDownloader: downloader);
        await gallery.Initialization;
        WritePhoto(folder, "local.jpg", DateTime.UtcNow);
        Task? manual = null;
        gallery.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(gallery.TotalImageCount))
            {
                manual = gallery.RefreshAsync(manual: true);
            }
        };

        var scheduled = gallery.ScheduledRefreshAsync(false);
        await scheduled;

        Assert.AreSame(scheduled, manual);
        CollectionAssert.AreEqual(new[] { false, false }, downloader.Checks);
    }

    /// <summary>
    /// Verifies that local photos survive a Bing error and a successful retry clears the warning.
    /// </summary>
    [TestMethod]
    public async Task BingFailureKeepsLocalPhotosAndManualBingCheckClearsRetry()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var photo = WritePhoto(folder, "local.jpg", DateTime.UtcNow);
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder },
            bingDownloader: new RetryBingDownloader());

        await gallery.Initialization;

        Assert.AreEqual(photo, gallery.Images.Single().Path);
        Assert.IsTrue(gallery.RetryRefreshCommand.CanExecute(null));
        Assert.AreEqual("Could not update Bing wallpapers.", gallery.GalleryRefreshStatus);

        await gallery.RefreshAsync(manual: true);

        Assert.IsFalse(gallery.RetryRefreshCommand.CanExecute(null));
        Assert.IsNull(gallery.GalleryRefreshStatus);
        Assert.AreEqual(photo, gallery.Images.Single().Path);
    }

    /// <summary>
    /// Checks that paging through local photos preserves the selected row.
    /// </summary>
    [TestMethod]
    public async Task GalleryLoadsLocalPhotosInPagesAndKeepsTheSelectedPhoto()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var first = WritePhoto(folder, "first.JPG", new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc));
        var second = WritePhoto(folder, "second.png", new DateTime(2026, 12, 4, 0, 0, 0, DateTimeKind.Utc));
        WritePhoto(folder, "notes.txt", new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc));
        var settings = new ApplicationSettings { BasePath = folder, InitialLoadingImageCount = 1 };
        var viewModel = CreateViewModel(db, settings);
        await viewModel.Initialization;

        CollectionAssert.AreEqual(new[] { first }, viewModel.Images.Select(image => image.Path).ToArray());
        Assert.AreEqual(2, viewModel.TotalImageCount);
        viewModel.UpdateViewport(0, 1);
        Assert.AreEqual(first, viewModel.SelectedImage?.Path);
        viewModel.SelectedImage = viewModel.Images[1];

        var newest = WritePhoto(folder, "newest.bmp", new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc));
        await viewModel.RefreshAsync();

        CollectionAssert.AreEqual(new[] { newest, first, second },
            viewModel.Images.Select(image => image.Path).ToArray());
        Assert.AreEqual(second, viewModel.SelectedImage?.Path);
        Assert.AreEqual(3, viewModel.TotalImageCount);
        Assert.IsNull(viewModel.GalleryRefreshStatus);
        Assert.AreEqual(3, await db.Images.CountAsync());
    }

    /// <summary>
    /// Verifies selection of the next row or the last remaining row after removal.
    /// </summary>
    [TestMethod]
    public async Task RemovingTheSelectionKeepsTheNextRowOrTheLastRemainingRow()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var date = DateTime.UtcNow;
        for (var i = 0; i < 4; i++)
        {
            WritePhoto(folder, $"{i}.jpg", date.AddDays(-i));
        }

        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder });
        await gallery.Initialization;
        gallery.SelectedImage = gallery.Images[2];
        File.Delete(gallery.Images[2].Path);
        await gallery.RefreshAsync();
        Assert.AreEqual("3.jpg", gallery.SelectedImage?.Name);

        File.Delete(gallery.Images[2].Path);
        await gallery.RefreshAsync();
        Assert.AreEqual("1.jpg", gallery.SelectedImage?.Name);
    }

    /// <summary>
    /// Checks that source and text filters reflect updated photo credits after a scan.
    /// </summary>
    [TestMethod]
    public async Task SourceFilterCombinesWithSearchAndRechecksCreditsOnRefresh()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var settings = new ApplicationSettings { BasePath = _workspace.GetPath("Photos") };
        var local = WritePhoto(settings.BasePath, "Bing-20261217.jpg", DateTime.UtcNow);
        var file = new FileInfo(WritePhoto(settings.BasePath, "photo.jpg", DateTime.UtcNow.AddDays(-1)));
        var downloader = new TestDownloader();
        var gallery = CreateViewModel(db, settings, bingDownloader: downloader);
        await gallery.Initialization;

        gallery.SelectedSource = MainViewModel.PhotoSource.Local;
        Assert.AreEqual(2, gallery.ResultCount);
        Assert.AreEqual(local, gallery.SelectedImage?.Path);
        gallery.SelectedSource = MainViewModel.PhotoSource.Bing;
        Assert.AreEqual(0, gallery.ResultCount);
        Assert.AreEqual(2, gallery.TotalImageCount);
        Assert.IsNull(gallery.SelectedImage);
        Assert.IsFalse(gallery.CanChooseFolder);

        gallery.SearchText = "LAKE";
        downloader.OnCheck = () => new WallpaperLibrary(db).SaveBingMetadataAsync(new()
        {
            Path = file.FullName,
            ModifiedUtc = file.LastWriteTimeUtc,
            FileLength = file.Length,
            Market = "en-US",
            ImageUrl = "https://www.bing.com/th?id=existing",
            ArchiveEntry = """{"title":"Mountain Lake"}"""
        }, CancellationToken.None);
        downloader.Result = BingDownloadResult.MetadataUpdated;
        await gallery.ScheduledRefreshAsync(false);
        Assert.AreEqual(1, gallery.ResultCount);
        Assert.AreEqual(file.FullName, gallery.SelectedImage?.Path);
        gallery.SelectedSource = MainViewModel.PhotoSource.Local;
        Assert.AreEqual(0, gallery.ResultCount);
        gallery.SearchText = "";
        Assert.AreEqual(local, gallery.Images.Single().Path);
        gallery.SelectedSource = MainViewModel.PhotoSource.All;
        Assert.AreEqual(local, gallery.SelectedImage?.Path);
        Assert.AreEqual(2, gallery.ResultCount);

        gallery.SelectedSource = MainViewModel.PhotoSource.Bing;
        gallery.SearchText = "photo";
        File.SetLastWriteTimeUtc(file.FullName, file.LastWriteTimeUtc.AddHours(1));
        await gallery.RefreshAsync(manual: true);
        Assert.AreEqual(0, gallery.ResultCount);
        Assert.IsNull(gallery.SelectedImage);
        settings.BasePath = _workspace.GetPath("Other");
        var other = WritePhoto(settings.BasePath, "other.jpg", DateTime.UtcNow);
        await gallery.RefreshAsync(manual: true);
        Assert.AreEqual(MainViewModel.PhotoSource.All, gallery.SelectedSource);
        Assert.AreEqual("", gallery.SearchText);
        Assert.AreEqual(other, gallery.SelectedImage?.Path);
    }

    /// <summary>
    /// Verifies that search covers unloaded photos and pages only matching titles or filenames.
    /// </summary>
    [TestMethod]
    public async Task SearchFindsUnloadedTitlesAndFilenamesAndPagesOnlyMatches()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var date = DateTime.UtcNow;
        for (var i = 0; i < 80; i++)
        {
            WritePhoto(folder, $"{i:D2}.jpg", date.AddMinutes(-i));
        }
        var file = new FileInfo(WritePhoto(folder, "Archive.jpg", date.AddDays(-1)));
        await new WallpaperLibrary(db).SaveBingMetadataAsync(new()
        {
            Path = file.FullName,
            ModifiedUtc = file.LastWriteTimeUtc,
            FileLength = file.Length,
            Market = "en-US",
            ImageUrl = "https://www.bing.com/th?id=existing",
            ArchiveEntry = """{"title":"Mountain Lake"}"""
        }, CancellationToken.None);
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder });
        await gallery.Initialization;
        Assert.HasCount(10, gallery.Images);
        gallery.SelectedImage = gallery.Images[6];
        gallery.SearchText = "TAIN la";
        Assert.AreEqual(file.FullName, gallery.Images.Single().Path);
        gallery.SearchText = "chIVE.J";
        Assert.AreEqual("Mountain Lake", gallery.SelectedImage?.DisplayName);
        gallery.SearchText = "missing";
        Assert.AreEqual(0, gallery.ResultCount);
        Assert.AreEqual(81, gallery.TotalImageCount);
        Assert.IsNull(gallery.SelectedImage);
        Assert.IsFalse(gallery.CanChooseFolder);

        gallery.SearchText = "1";
        Assert.AreEqual(17, gallery.ResultCount);
        Assert.HasCount(10, gallery.Images);
        gallery.UpdateViewport(1, 8);
        Assert.HasCount(17, gallery.Images);
        Assert.IsTrue(gallery.Images.All(image => image.Name.Contains('1')));
        gallery.SelectedImage = gallery.Images[^1];
        WritePhoto(folder, "101.jpg", date.AddMinutes(1));
        await gallery.RefreshAsync();
        Assert.AreEqual(18, gallery.ResultCount);
        Assert.AreEqual("71.jpg", gallery.SelectedImage?.Name);
        File.Delete(gallery.SelectedImage!.Path);
        await gallery.RefreshAsync();
        Assert.AreEqual("61.jpg", gallery.SelectedImage?.Name);
        gallery.SearchText = "";
        Assert.AreEqual("06.jpg", gallery.SelectedImage?.Name);
        gallery.SelectedSource = MainViewModel.PhotoSource.Bing;
        Assert.AreEqual(file.FullName, gallery.Images.Single().Path);
        gallery.SelectedSource = MainViewModel.PhotoSource.All;
        Assert.AreEqual(file.FullName, gallery.SelectedImage?.Path);
    }

    /// <summary>
    /// Checks that clearing search restores the earlier selection after navigating results.
    /// </summary>
    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task SearchKeepsTheBoundSelectionAndClearRestoresItAfterNavigation()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        WritePhoto(folder, "lake.jpg", DateTime.UtcNow);
        WritePhoto(folder, "lake.png", DateTime.UtcNow.AddDays(-1));
        WritePhoto(folder, "other.jpg", DateTime.UtcNow.AddDays(-2));
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder });
        await gallery.Initialization;
        var window = new MainWindow(gallery);
        try
        {
            window.PhotoList.ItemContainerStyle = null;
            var content = (FrameworkElement)window.Content;
            content.Measure(new Size(960, 500));
            content.Arrange(new Rect(0, 0, 960, 500));
            content.UpdateLayout();
            Assert.AreEqual(3, window.PhotoList.Items.Count);
            Assert.AreEqual("Photo source: All", new ButtonAutomationPeer(window.SourcePicker).GetName());
            var menu = window.SourcePicker.ContextMenu!;
            menu.PlacementTarget = window.SourcePicker;
            menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            menu.Arrange(new Rect(menu.DesiredSize));
            menu.UpdateLayout();
            // Clicks the requested source menu item and verifies the bound filter.
            void SelectSource(MainViewModel.PhotoSource source)
            {
                var item = (MenuItem)menu.ItemContainerGenerator.ContainerFromItem(source);
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.AreEqual(source, gallery.SelectedSource);
            }
            SelectSource(MainViewModel.PhotoSource.Bing);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(0, window.PhotoList.Items.Count);
            Assert.AreEqual("Search Bing wallpapers", window.SearchHint.Text);
            SelectSource(MainViewModel.PhotoSource.Local);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(3, window.PhotoList.Items.Count);
            window.PhotoList.SelectedIndex = 1;
            window.PhotoSearch.SetCurrentValue(TextBox.TextProperty, "lake");
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(Visibility.Collapsed, window.SearchHint.Visibility);
            Assert.AreEqual(2, window.PhotoList.Items.Count);
            Assert.AreEqual(1, window.PhotoList.SelectedIndex);
            Assert.IsTrue(window.PhotoList.IsTextSearchEnabled);
            window.PhotoList.SelectedIndex = 0;
            Assert.AreEqual(Visibility.Visible, window.ClearSearchButton.Visibility);
            window.ClearSearchButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(Visibility.Visible, window.SearchHint.Visibility);
            Assert.AreEqual("Search local wallpapers", window.SearchHint.Text);
            Assert.AreEqual(3, window.PhotoList.Items.Count);
            Assert.AreEqual(1, window.PhotoList.SelectedIndex);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Verifies that scrolling loads one batch at a time until the last result.
    /// </summary>
    [TestMethod]
    public async Task ScrollingNearTheEndLoadsOneBatchAndStopsAtTheLastPhoto()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var date = DateTime.UtcNow;
        for (var i = 0; i < 23; i++)
        {
            WritePhoto(folder, $"{i}.jpg", date.AddDays(-i));
        }

        var viewModel = CreateViewModel(db, new ApplicationSettings { BasePath = folder });
        await viewModel.Initialization;

        Assert.AreEqual(23, viewModel.TotalImageCount);
        viewModel.UpdateViewport(0, 8);
        Assert.HasCount(10, viewModel.Images);
        viewModel.UpdateViewport(1, 8);
        Assert.HasCount(20, viewModel.Images);
        viewModel.UpdateViewport(12, 8);
        viewModel.UpdateViewport(15, 8);
        Assert.HasCount(23, viewModel.Images);
        Assert.AreEqual("22.jpg", viewModel.Images[^1].Name);
        Assert.AreEqual("0.jpg", viewModel.SelectedImage?.Name);
    }

    /// <summary>
    /// Checks that a short first page still permits scrolling after a folder change.
    /// </summary>
    [TestMethod]
    public async Task ChangingFoldersKeepsAShortFirstPageScrollable()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var settings = new ApplicationSettings
        {
            BasePath = _workspace.GetPath("Original"),
            InitialLoadingImageCount = 1
        };
        WritePhoto(settings.BasePath, "original.jpg", DateTime.UtcNow);
        var viewModel = CreateViewModel(db, settings);
        await viewModel.Initialization;
        viewModel.UpdateViewport(0, 1);

        settings.BasePath = _workspace.GetPath("Selected");
        WritePhoto(settings.BasePath, "first.jpg", DateTime.UtcNow);
        WritePhoto(settings.BasePath, "second.jpg", DateTime.UtcNow.AddDays(-1));
        await viewModel.RefreshAsync();

        Assert.HasCount(2, viewModel.Images);
        Assert.AreEqual("first.jpg", viewModel.SelectedImage?.Name);
    }

    /// <summary>
    /// Verifies that switching folders updates the gallery and leaves source files in place.
    /// </summary>
    [TestMethod]
    public async Task ChangingTheFolderReplacesTheGalleryWithoutMovingFiles()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var original = _workspace.GetPath("Original");
        var selected = _workspace.GetPath("Selected");
        var date = new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc);
        var originalPhoto = WritePhoto(original, "photo.jpg", date);
        var selectedPhoto = WritePhoto(selected, "other.jpeg", date);
        var settings = new ApplicationSettings { BasePath = original };
        var viewModel = CreateViewModel(db, settings);
        await viewModel.Initialization;

        settings.BasePath = selected;
        await viewModel.RefreshAsync();

        Assert.AreEqual(selectedPhoto, viewModel.SelectedImage?.Path);
        Assert.AreEqual(selectedPhoto, await db.Images.Select(image => image.Path).SingleAsync());
        Assert.IsTrue(File.Exists(originalPhoto));
        Assert.AreEqual("photo fixture", File.ReadAllText(selectedPhoto));

        File.Delete(selectedPhoto);
        WritePhoto(Path.Combine(selected, "Nested"), "nested.jpg", date);
        File.WriteAllText(Path.Combine(selected, "notes.txt"), "notes");
        await viewModel.RefreshAsync();

        Assert.IsEmpty(viewModel.Images);
        Assert.AreEqual(0, viewModel.TotalImageCount);
        Assert.IsNull(viewModel.SelectedImage);
        Assert.IsTrue(viewModel.CanChooseFolder);
        StringAssert.Contains(viewModel.FolderHint, selected);
        StringAssert.Contains(viewModel.FolderHint, "JPEG, PNG, or BMP");
        StringAssert.Contains(viewModel.FolderHint, "directly in this folder");
        StringAssert.Contains(viewModel.FolderHint, "leaves existing photos in place");
        Assert.IsFalse(await db.Images.AnyAsync());

        var added = WritePhoto(selected, "added.jpg", date);
        await viewModel.RefreshAsync(manual: true);

        Assert.AreEqual(added, viewModel.Images.Single().Path);
        Assert.IsNull(viewModel.FolderHint);
    }

    /// <summary>
    /// Checks the available recovery actions before and after the first photo arrives.
    /// </summary>
    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task EmptyGalleryShowsAvailableActionsUntilFirstPhotoArrives()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath(new string('W', 180));
        var settings = new ApplicationSettings { BasePath = folder };
        var downloader = new TestDownloader { Result = BingDownloadResult.Current };
        var gallery = CreateViewModel(db, settings, bingDownloader: downloader);
        await gallery.Initialization;
        var window = new MainWindow(gallery);
        try
        {
            var content = (FrameworkElement)window.Content;
            var size = new Size(window.MinWidth - 16, window.MinHeight - 40);
            // Compares empty-gallery feedback and available actions with the expected refresh state.
            void CheckEmptyState(string status, bool busy, bool retry, bool choose)
            {
                content.Measure(size);
                content.Arrange(new Rect(size));
                content.UpdateLayout();
                Assert.AreEqual(status, window.RefreshFeedback.Text);
                Assert.AreEqual(busy, window.RefreshProgress.Visibility == Visibility.Visible);
                Assert.AreEqual(retry, window.RetryButton.Visibility == Visibility.Visible);
                Assert.AreEqual(choose, window.ChooseFolderButton.Visibility == Visibility.Visible);
                Assert.IsFalse(window.PhotoList.IsTabStop);
                Assert.IsTrue(window.RefreshButton.IsTabStop);
                Assert.IsTrue(window.WallpaperSetupButton.IsTabStop);
                Assert.AreEqual("Refresh folder and check Bing", AutomationProperties.GetName(window.RefreshButton));
                Assert.IsTrue(window.RefreshFooter.TranslatePoint(new Point(), content).Y >=
                    window.Toolbar.TranslatePoint(new Point(0, window.Toolbar.ActualHeight), content).Y);
            }

            CheckEmptyState("No photos in this folder", busy: false, retry: false, choose: true);
            StringAssert.Contains(window.FolderHintText.Text, "JPEG, PNG, or BMP");
            StringAssert.Contains(window.FolderHintText.Text, folder);
            Assert.IsGreaterThan(0d, window.RefreshStatusScroll.ScrollableHeight);
            Assert.IsTrue(window.RefreshStatusScroll.Focusable);

            downloader.Result = BingDownloadResult.Paused;
            await gallery.ScheduledRefreshAsync(false);
            CheckEmptyState(PauseMessage, busy: false, retry: false, choose: true);
            StringAssert.Contains(window.FolderHintText.Text, folder);
            Assert.IsTrue(window.ChooseFolderButton.IsEnabled);

            downloader.Result = BingDownloadResult.Failed;
            var refresh = gallery.RefreshAsync();
            CheckEmptyState("Scanning the wallpaper folder…", busy: true, retry: false, choose: false);
            await refresh;
            CheckEmptyState("Could not update Bing wallpapers.", busy: false, retry: true, choose: true);
            AssertRetryAction(window, "Retry Bing");
            StringAssert.Contains(window.FolderHintText.Text, "Retry Bing");

            settings.AutomaticBingDownloads = false;
            await gallery.RefreshAsync(manual: true);
            CheckEmptyState("Could not update Bing wallpapers.", busy: false, retry: true, choose: true);
            AssertRetryAction(window, "Retry folder scan");
            StringAssert.Contains(window.FolderHintText.Text, "Retry folder scan");
            StringAssert.Contains(window.FolderHintText.Text, "Refresh to check Bing");
            var checks = downloader.Checks.Count;
            window.RetryButton.Command.Execute(null);
            await gallery.RefreshAsync(manual: true);
            Assert.HasCount(checks, downloader.Checks);

            settings.AutomaticBingDownloads = true;
            settings.BasePath = Path.Combine(folder, "blocked");
            File.WriteAllText(settings.BasePath, "Unavailable");
            await gallery.RefreshAsync();
            CheckEmptyState("Wallpaper folder unavailable.", busy: false, retry: true, choose: true);
            AssertRetryAction(window, "Retry folder scan");
            StringAssert.Contains(window.FolderHintText.Text, "Retry folder scan");
            StringAssert.Contains(window.FolderHintText.Text, settings.BasePath);

            File.Delete(settings.BasePath);
            Directory.CreateDirectory(settings.BasePath);
            var photo = Path.Combine(settings.BasePath, "first.png");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1, 1, 96, 96, PixelFormats.Gray8, null,
                new byte[1], 1)));
            using (var stream = File.Create(photo))
            {
                encoder.Save(stream);
            }
            downloader.Result = BingDownloadResult.Current;
            Assert.IsTrue(window.RetryButton.Command.CanExecute(null));
            window.RetryButton.Command.Execute(null);
            Assert.IsTrue(gallery.IsRefreshing);
            await gallery.RefreshAsync();
            Assert.HasCount(checks, downloader.Checks);
            Assert.AreEqual(Visibility.Collapsed, window.RefreshFooter.Visibility);
            Assert.IsTrue(window.PhotoList.IsTabStop);
            Assert.AreSame(gallery.Images.Single(), window.PhotoList.SelectedItem);
            Assert.AreSame(gallery.SelectedImage, window.PreviewImage.Photo);
            Assert.AreEqual(photo, window.PreviewImage.Photo?.Path);
            Assert.AreEqual(Visibility.Visible, window.Preview.Visibility);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Verifies that gallery controls and refresh warnings use the active Fluent palette.
    /// </summary>
    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task GalleryAndRefreshWarningFollowFluentColors(bool hasPhoto)
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = Directory.CreateDirectory(_workspace.GetPath("Photos")).FullName;
        if (hasPhoto)
        {
            WritePhoto(folder, "local.jpg", DateTime.UtcNow);
        }
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder },
            bingDownloader: new TestDownloader { Result = BingDownloadResult.Failed });
        await gallery.Initialization;
        var window = new MainWindow(gallery) { Width = 320, Height = 300 };
        try
        {
            var resources = new ResourceDictionary();
            window.Resources.MergedDictionaries.Insert(0, resources);
            foreach (var mode in new[] { "Light", "Dark", "HC" })
            {
                var uri = new Uri($"/PresentationFramework.Fluent;component/Themes/Fluent.{mode}.xaml", UriKind.Relative);
                var theme = (ResourceDictionary)Application.LoadComponent(uri);
                resources.MergedDictionaries.Clear();
                resources.MergedDictionaries.Add(theme);
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                var reference = new Window { Resources = resources, Style = (Style)theme[typeof(Window)] };
                Assert.AreEqual(reference.Background, window.Background, mode);
                Assert.AreEqual(reference.Foreground, window.Foreground, mode);
                reference.Close();

                var card = (Brush)theme["CardBackgroundFillColorDefaultBrush"];
                Assert.IsNull(window.PhotoViewport.Background);
                Assert.AreEqual(Visibility.Visible, window.RefreshFooter.Visibility);
                Assert.AreEqual(hasPhoto ? theme["SystemFillColorCautionBackgroundBrush"] : card,
                    window.RefreshFooter.Background);
                Assert.AreEqual(window.Foreground, window.RefreshFeedback.Foreground);
                Assert.AreEqual(Visibility.Visible, window.RetryButton.Visibility);
                Assert.IsTrue(window.RetryButton.IsEnabled);
                Assert.AreEqual(hasPhoto ? Visibility.Collapsed : Visibility.Visible,
                    window.ChooseFolderButton.Visibility);
                if (!hasPhoto)
                {
                    Assert.IsTrue(window.ChooseFolderButton.IsEnabled);
                    var hint = (SolidColorBrush)theme[SystemParameters.HighContrast
                        ? "WindowForeground" : "TextFillColorSecondaryBrush"];
                    Assert.AreEqual(hint.Color, ((SolidColorBrush)window.FolderHintText.Foreground).Color);
                }
            }
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Checks the retry button's accessible label, help text, tooltip, and shortcut assignments.
    /// </summary>
    private static void AssertRetryAction(MainWindow window, string label)
    {
        var retry = new ButtonAutomationPeer(window.RetryButton);
        Assert.AreEqual(label, retry.GetName());
        Assert.IsTrue(string.IsNullOrEmpty(retry.GetAcceleratorKey()));
        Assert.AreEqual("F5, Alt+R", AutomationProperties.GetAcceleratorKey(window.RefreshButton));
        Assert.AreEqual(((MainViewModel)window.DataContext).RefreshHistory, retry.GetHelpText());
        Assert.AreEqual(label, window.RetryButton.ToolTip);
    }

    /// <summary>
    /// Verifies that a failed refresh preserves cached photos and offers a way to retry.
    /// </summary>
    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RefreshWarningKeepsCachedPhotosAndOffersRecovery(bool unavailableFolder)
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var backup = _workspace.GetPath("Backup");
        var photo = WritePhoto(folder, "local.jpg", DateTime.UtcNow);
        var downloader = new TestDownloader { Result = BingDownloadResult.Current };
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder }, bingDownloader: downloader);
        await gallery.Initialization;
        var window = new MainWindow(gallery);
        try
        {
            if (unavailableFolder)
            {
                Directory.Move(folder, backup);
                File.WriteAllText(folder, "Unavailable");
            }
            downloader.Result = BingDownloadResult.Failed;
            List<GalleryFeedback> feedback = [];
            gallery.AnnounceFeedback += feedback.Add;
            await gallery.RefreshAsync(manual: true);

            var footer = window.RefreshFooter;
            footer.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            var width = window.MinWidth - 32;
            footer.Measure(new Size(width, double.PositiveInfinity));
            footer.Arrange(new Rect(0, 0, width, footer.DesiredSize.Height));
            footer.UpdateLayout();

            Assert.AreEqual(photo, gallery.SelectedImage?.Path);
            Assert.AreEqual(photo, gallery.Images.Single().Path);
            Assert.AreEqual(Visibility.Visible, window.RefreshFooter.Visibility);
            Assert.IsGreaterThan(0d, window.RefreshWarningIcon.ActualWidth);
            Assert.AreEqual(unavailableFolder ? "Folder unavailable." : "Could not update Bing wallpapers.",
                window.RefreshFeedback.Text);
            Assert.AreEqual(0d, window.RefreshStatusScroll.ScrollableHeight);
            Assert.AreEqual(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(window.RefreshFeedback));
            Assert.AreEqual(1, feedback.Count(item => item == GalleryFeedback.Refresh));
            Assert.AreEqual(Visibility.Collapsed, window.ToastPanel.Visibility);
            Assert.IsTrue(window.RetryButton.IsEnabled);
            AssertRetryAction(window, unavailableFolder ? "Retry folder scan" : "Retry Bing");
            Assert.AreEqual(unavailableFolder ? Visibility.Visible : Visibility.Collapsed,
                window.ChooseFolderButton.Visibility);

            if (unavailableFolder)
            {
                File.Delete(folder);
                Directory.Move(backup, folder);
            }
            downloader.Result = BingDownloadResult.Current;
            window.RetryButton.Command.Execute(null);
            await gallery.RefreshAsync(manual: true);
            CollectionAssert.AreEqual(unavailableFolder ? new[] { false } : new[] { false, true, true },
                downloader.Checks);
            footer.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(Visibility.Collapsed, window.RefreshFooter.Visibility);
            Assert.AreEqual(photo, gallery.SelectedImage?.Path);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Checks that fixing an unavailable directory allows the scan to succeed.
    /// </summary>
    [TestMethod]
    public async Task UnavailableFolderCanBeCorrectedAndRetried()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var unavailable = _workspace.GetPath("Unavailable");
        File.WriteAllText(unavailable, "A file occupies the folder path.");
        var settings = new ApplicationSettings { BasePath = unavailable };
        var viewModel = CreateViewModel(db, settings);
        await viewModel.Initialization;

        Assert.AreEqual(unavailable, viewModel.UnavailableFolder);
        StringAssert.Contains(viewModel.FolderHint, "Reconnect");
        StringAssert.Contains(viewModel.FolderHint, unavailable);
        Assert.IsTrue(viewModel.CanRetryRefresh);
        Assert.IsTrue(viewModel.CanChooseFolder);

        var requested = false;
        viewModel.ChooseFolderRequested += () => requested = true;
        Assert.IsTrue(viewModel.ChooseFolderCommand.CanExecute(null));
        viewModel.ChooseFolderCommand.Execute(null);
        Assert.IsTrue(requested);

        settings.BasePath = _workspace.GetPath("Photos");
        await viewModel.RefreshAsync();

        Assert.IsTrue(Directory.Exists(settings.BasePath));
        Assert.IsNull(viewModel.UnavailableFolder);
        Assert.IsFalse(viewModel.CanRetryRefresh);
        Assert.IsTrue(viewModel.CanChooseFolder);
    }

    /// <summary>
    /// Verifies that stopping refresh prevents further scans until explicitly resumed.
    /// </summary>
    [TestMethod]
    public async Task StoppingRefreshBlocksNewScansUntilResumed()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var viewModel = CreateViewModel(db, new ApplicationSettings { BasePath = folder });
        await viewModel.Initialization;

        await viewModel.StopRefreshAsync();
        var photo = WritePhoto(folder, "added.jpg", DateTime.UtcNow);
        await viewModel.RefreshAsync(manual: true);
        Assert.IsEmpty(viewModel.Images);
        Assert.IsFalse(await db.Images.AnyAsync());

        await viewModel.ResumeRefreshAsync();
        Assert.AreEqual(photo, viewModel.Images.Single().Path);
    }

    /// <summary>
    /// Checks that a failed preview disables wallpaper changes until a valid image loads.
    /// </summary>
    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task DamagedPreviewBlocksWallpaperUntilRetryOrAnotherPhotoLoads()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var damaged = WritePhoto(folder, "broken.jpg", DateTime.UtcNow);
        var valid = Path.Combine(folder, "valid.jpg");
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1920, 1080, 96, 96, PixelFormats.Bgr24, null,
            new byte[1920 * 1080 * 3], 1920 * 3)));
        using (var stream = File.Create(valid))
        {
            encoder.Save(stream);
        }
        List<string> applied = [];
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder }, applied.Add);
        await gallery.Initialization;
        var brokenPhoto = gallery.Images.Single(photo => photo.Path == damaged);
        var goodPhoto = gallery.Images.Single(photo => photo.Path == valid);
        gallery.SelectedImage = brokenPhoto;
        var window = new MainWindow(gallery)
        {
            ShowActivated = false, ShowInTaskbar = false, Left = -10000,
            WindowStartupLocation = WindowStartupLocation.Manual, Width = 320, Height = 300
        };
        // Waits for the preview to load or report a decoding failure.
        Task WaitForPreview() => WaitForDispatcherAsync(() =>
            window.PreviewImage.Source is not null || window.PreviewImage.LoadFailed);

        // Processes pending window callbacks until the photo command finishes.
        async Task WaitForFileActionAsync()
        {
            // WPF commands can resume on the window dispatcher instead of the MSTest STA context.
            await WaitForDispatcherAsync(() => gallery.FileAction.IsCompleted);
            await gallery.FileAction;
        }

        // Pumps the WPF dispatcher until the condition is met or the test times out.
        async Task WaitForDispatcherAsync(Func<bool> ready)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!ready())
            {
                await Task.Delay(10, timeout.Token);
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            }
        }

        try
        {
            window.PhotoList.Visibility = Visibility.Collapsed;
            window.Show();
            await WaitForPreview();
            Assert.IsTrue(window.PreviewImage.LoadFailed);
            gallery.SetWallpaperCommand.Execute(null);
            Assert.IsEmpty(applied);
            Assert.IsFalse(gallery.SetWallpaperCommand.CanExecute(null));
            Assert.IsTrue(gallery.ShowInFolderCommand.CanExecute(null));
            Assert.IsTrue(window.RetryPreviewButton.IsVisible);
            Assert.AreEqual(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(window.PreviewError));
            Assert.AreEqual("Retry preview", new ButtonAutomationPeer(window.RetryPreviewButton).GetName());

            File.Copy(valid, damaged, overwrite: true);
            window.RetryPreviewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.IsFalse(gallery.SetWallpaperCommand.CanExecute(null));
            await WaitForPreview();
            Assert.IsFalse(window.RetryPreviewButton.IsVisible);
            var details = $"1920 × 1080 px · {WallpaperImage.FormatSize(new FileInfo(valid).Length)}";
            Assert.AreEqual(details, window.PhotoFileDetails.Text);
            Assert.IsTrue(gallery.SetWallpaperCommand.CanExecute(null));
            window.UpdateLayout();
            Assert.AreEqual(details, window.PreviewImage.ToolTip);
            Assert.IsGreaterThan(window.ActionRow.ActualWidth, window.Actions.ActualWidth +
                window.PhotoFileDetails.ActualWidth + window.PhotoFileDetails.Margin.Left);
            Assert.IsFalse(window.PhotoFileDetails.IsVisible);
            window.Width = 1060;
            await WaitForDispatcherAsync(() => window.PhotoFileDetails.IsVisible);
            Assert.AreEqual(window.ActionRow.ActualWidth, window.PhotoFileDetails.TranslatePoint(
                new Point(window.PhotoFileDetails.ActualWidth, 0), window.ActionRow).X, 1d);
            window.Width = 320;
            await WaitForDispatcherAsync(() => !window.PhotoFileDetails.IsVisible);
            var wallpaper = (Button)window.Actions.Children[0];
            Assert.IsTrue(wallpaper.IsVisible);
            Assert.AreSame(gallery.SetWallpaperCommand, wallpaper.Command);
            Assert.AreEqual("Set as wallpaper", new ButtonAutomationPeer(wallpaper).GetName());
            AccessKeyManager.ProcessKey(PresentationSource.FromVisual(window), "S", false);
            await WaitForFileActionAsync();
            Assert.AreEqual(damaged, applied.Single());

            gallery.SelectedImage = goodPhoto;
            File.WriteAllText(damaged, "damaged again");
            gallery.SelectedImage = brokenPhoto;
            await WaitForPreview();
            Assert.IsTrue(window.PreviewImage.LoadFailed);
            Assert.IsEmpty(window.PhotoFileDetails.Text);
            Assert.IsNull(window.PreviewImage.ToolTip);
            Assert.IsFalse(wallpaper.IsEnabled);
            AccessKeyManager.ProcessKey(PresentationSource.FromVisual(window), "S", false);
            await WaitForFileActionAsync();
            Assert.AreEqual(damaged, applied.Single());
            gallery.SelectedImage = goodPhoto;
            gallery.SelectedImage = brokenPhoto;
            gallery.SelectedImage = goodPhoto;
            Assert.IsFalse(gallery.SetWallpaperCommand.CanExecute(null));
            await WaitForPreview();
            Assert.AreEqual(details, window.PhotoFileDetails.Text);
            Assert.IsTrue(gallery.SetWallpaperCommand.CanExecute(null));
            ((IInvokeProvider)new ButtonAutomationPeer(wallpaper)).Invoke();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            await WaitForFileActionAsync();
            CollectionAssert.AreEqual(new[] { damaged, valid }, applied);
            File.Delete(valid);
            AccessKeyManager.ProcessKey(PresentationSource.FromVisual(window), "S", false);
            await WaitForFileActionAsync();
            Assert.IsFalse(gallery.SetWallpaperCommand.CanExecute(null));
            CollectionAssert.AreEqual(new[] { damaged, valid }, applied);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Verifies that a stale preview cannot enable wallpaper changes for a newer file.
    /// </summary>
    [TestMethod]
    public async Task OnlyTheCurrentFileVersionCanEnableWallpaper()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var path = WritePhoto(folder, "photo.jpg", DateTime.UtcNow);
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder });
        await gallery.Initialization;
        var previous = gallery.SelectedImage!;
        gallery.SetPreviewReady(previous, true);
        Assert.IsTrue(gallery.SetWallpaperCommand.CanExecute(null));

        File.SetLastWriteTimeUtc(path, previous.ModifiedUtc.AddMinutes(1));
        await gallery.RefreshAsync();
        Assert.IsFalse(gallery.SetWallpaperCommand.CanExecute(null));
        gallery.SetPreviewReady(previous, true);
        Assert.IsFalse(gallery.SetWallpaperCommand.CanExecute(null));
        gallery.SetPreviewReady(gallery.SelectedImage!, true);
        gallery.SetPreviewReady(previous, false);
        Assert.IsTrue(gallery.SetWallpaperCommand.CanExecute(null));
    }

    /// <summary>
    /// Checks that file commands target the selection and handle its disappearance.
    /// </summary>
    [TestMethod]
    public async Task FileActionsUseTheSelectedPathAndHandleAMissingFile()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Wallpapers");
        var path = WritePhoto(folder, "picture.png", new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc));
        List<string> applied = [];
        List<string> opened = [];
        var viewModel = CreateViewModel(db, new ApplicationSettings { BasePath = folder }, applied.Add, selected =>
        {
            opened.Add(selected);
            return Task.CompletedTask;
        });
        await viewModel.Initialization;

        List<string> notifications = [];
        viewModel.NotificationRequested += notifications.Add;
        viewModel.SetPreviewReady(viewModel.SelectedImage!, true);
        viewModel.SetWallpaperCommand.Execute(null);
        await viewModel.FileAction;
        viewModel.ShowInFolderCommand.Execute(null);
        await viewModel.FileAction;

        Assert.AreEqual(path, applied.Single());
        Assert.AreEqual(path, opened.Single());

        using var release = new ManualResetEventSlim();
        viewModel.FileExists = _ => release.Wait(TimeSpan.FromSeconds(5));
        viewModel.SetWallpaperCommand.Execute(null);
        var selected = viewModel.SelectedImage;
        viewModel.SelectedImage = null;
        viewModel.SelectedImage = selected;
        release.Set();
        await viewModel.FileAction;
        Assert.HasCount(1, applied);

        viewModel.FileExists = File.Exists;
        viewModel.SetPreviewReady(selected!, true);
        File.Delete(path);
        viewModel.SetWallpaperCommand.Execute(null);
        await viewModel.FileAction;
        Assert.AreEqual("Wallpaper set.", notifications.Single());
        Assert.HasCount(1, applied);
        Assert.IsFalse(viewModel.SetWallpaperCommand.CanExecute(null));
        StringAssert.Contains(viewModel.PhotoStatus, "Wallpaper file unavailable.");
    }

    /// <summary>
    /// Verifies that changing the wallpaper preserves the Windows positioning preference.
    /// </summary>
    [TestMethod]
    public async Task SetWallpaperKeepsWindowsPosition()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        WritePhoto(folder, "picture.png", DateTime.UtcNow);
        List<NativeMethods.WallpaperStyle?> applied = [];
        var gallery = new MainViewModel(new ApplicationSettings { BasePath = folder }, new WallpaperLibrary(db),
            NullLogger<MainViewModel>.Instance, action => action(), (_, position) => applied.Add(position));
        await gallery.Initialization;
        gallery.SetPreviewReady(gallery.SelectedImage!, true);
        Assert.HasCount(0, applied);
        gallery.SetWallpaperCommand.Execute(null);
        await gallery.FileAction;
        Assert.IsNull(applied.Single());
    }

    /// <summary>
    /// Checks that a failed wallpaper change gives feedback and allows another attempt.
    /// </summary>
    [TestMethod]
    public async Task WallpaperFailureIsReportedAndCanBeRetried()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        WritePhoto(folder, "picture.png", new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc));
        var fail = true;
        var viewModel = CreateViewModel(db, new ApplicationSettings { BasePath = folder }, _ =>
        {
            if (fail)
            {
                throw new UnauthorizedAccessException("Windows denied the wallpaper change.");
            }
        });
        await viewModel.Initialization;

        viewModel.SetPreviewReady(viewModel.SelectedImage!, true);
        viewModel.SetWallpaperCommand.Execute(null);
        await viewModel.FileAction;
        Assert.AreEqual("Could not set the wallpaper. Try another photo.", viewModel.PhotoStatus);

        fail = false;
        viewModel.SetWallpaperCommand.Execute(null);
        await viewModel.FileAction;
        Assert.IsNull(viewModel.PhotoStatus);
    }

    /// <summary>
    /// Verifies that Explorer failures offer recovery without exposing exception details.
    /// </summary>
    [TestMethod]
    public async Task ExplorerFailureSuggestsRetryWithoutShowingTechnicalDetails()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        WritePhoto(folder, "picture.png", DateTime.UtcNow);
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder },
            open: _ => throw new IOException("Internal error"));

        await gallery.Initialization;
        gallery.ShowInFolderCommand.Execute(null);
        await gallery.FileAction;

        Assert.AreEqual("Could not show the photo in File Explorer. Try again.", gallery.PhotoStatus);
        Assert.IsTrue(gallery.ShowInFolderCommand.CanExecute(null));
    }

    /// <summary>
    /// Creates a gallery view model with test storage and configurable action handlers.
    /// </summary>
    private static MainViewModel CreateViewModel(ApplicationDbContext db, ApplicationSettings settings,
        Action<string>? apply = null, Func<string, Task>? open = null, IBingDownloaderService? bingDownloader = null) =>
        new(settings, new WallpaperLibrary(db), NullLogger<MainViewModel>.Instance, action => action(),
            (path, _) => apply?.Invoke(path), open, bingDownloader)
        {
            AllowManualBingCheck = () => true
        };

    private sealed class TestDownloader : IBingDownloaderService
    {
        public DateTimeOffset? LastSuccessfulCheck { get; set; }
        public List<bool> Checks { get; } = [];
        public BingDownloadResult Result { get; set; }
        public Func<Task>? OnCheck { get; set; }

        /// <summary>
        /// Records the check mode and runs the optional callback before returning the simulated result.
        /// </summary>
        public async Task<BingDownloadResult> CheckAsync(string folder, bool checkNow, CancellationToken cancellationToken)
        {
            Checks.Add(checkNow);
            if (OnCheck is not null)
            {
                await OnCheck();
            }
            return Result;
        }
    }

    private sealed class RetryBingDownloader : IBingDownloaderService
    {
        public DateTimeOffset? LastSuccessfulCheck => null;
        /// <summary>
        /// Simulates a Bing failure that clears only after a manual check.
        /// </summary>
        public Task<BingDownloadResult> CheckAsync(string folder, bool checkNow, CancellationToken cancellationToken) =>
            Task.FromResult(checkNow ? BingDownloadResult.Current : BingDownloadResult.Failed);
    }

    /// <summary>
    /// Creates a file with a controlled modification time for gallery ordering tests.
    /// </summary>
    private static string WritePhoto(string directory, string name, DateTime date)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, "photo fixture");
        File.SetLastWriteTimeUtc(path, date);
        return path;
    }
}
