using System.Windows.Automation;
using System.Windows.Automation.Peers;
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

namespace DaywardGallery.Tests.Presentation.Gallery;

[TestClass]
public class MainViewModelTests
{
    private readonly TestWorkspace _workspace = new();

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

    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task ExpandedPhotoBoundsZoomAndPanAndResetsOnFitSelectionAndExit()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        WritePhoto(folder, "first.jpg", DateTime.UtcNow);
        WritePhoto(folder, "second.jpg", DateTime.UtcNow.AddMinutes(-1));
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder });
        await gallery.Initialization;
        var window = new MainWindow(gallery);
        try
        {
            window.PhotoList.Visibility = Visibility.Collapsed;
            var content = (FrameworkElement)window.Content;
            void Resize(double width, double height)
            {
                var size = new Size(width, height);
                content.Measure(size);
                content.Arrange(new Rect(size));
                content.UpdateLayout();
            }

            static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var image = window.PreviewImage;
            var viewport = window.PhotoViewport;
            var photo = BitmapSource.Create(4096, 2048, 96, 96, PixelFormats.Gray8, null,
                new byte[4096 * 2048], 4096);
            Resize(960, 500);
            image.Source = photo;
            Click(window.ExpandButton);
            Resize(960, 500);
            Assert.IsFalse(window.PanPhoto(Key.Left));
            for (var i = 0; i < 50; i++)
            {
                Click(window.ZoomInButton);
            }

            Assert.AreEqual(8d, image.RenderTransform.Value.M11);
            Assert.IsNull(image.Clip);
            Assert.IsFalse(window.PanPhoto(Key.Tab));
            for (var i = 0; i < 100; i++)
            {
                Assert.IsTrue(window.PanPhoto(Key.Right));
                Assert.IsTrue(window.PanPhoto(Key.Down));
            }

            foreach (var size in new[] { new Size(960, 500), new Size(320, 620) })
            {
                Resize(size.Width, size.Height);
                var bounds = image.TransformToAncestor(viewport).TransformBounds(new Rect(image.RenderSize));
                Assert.AreEqual(viewport.ActualWidth, bounds.Right, 0.01);
                Assert.AreEqual(viewport.ActualHeight, bounds.Bottom, 0.01);
            }

            Click(window.FitButton);
            Assert.IsTrue(image.RenderTransform.Value.IsIdentity);
            Assert.IsNotNull(image.Clip);
            var backEdge = window.BackButton.TranslatePoint(new Point(window.BackButton.ActualWidth, 0), content);
            Assert.IsTrue(backEdge.X <= window.ZoomOutButton.TranslatePoint(default, content).X);
            Click(window.ZoomInButton);
            Assert.IsTrue(window.PanPhoto(Key.Left));
            Assert.IsFalse(window.PanPhoto(Key.Up));
            Click(window.ZoomOutButton);
            Click(window.ZoomOutButton);
            Assert.IsTrue(image.RenderTransform.Value.IsIdentity);
            Assert.AreSame(photo, image.Source);

            Click(window.ZoomInButton);
            gallery.SelectedImage = gallery.Images.Single(item => item != gallery.SelectedImage);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreSame(gallery.SelectedImage, image.Photo);
            Assert.IsTrue(image.RenderTransform.Value.IsIdentity);
            image.Source = photo;
            Resize(320, 620);
            Click(window.ZoomInButton);
            Assert.IsTrue(window.PanPhoto(Key.Right));
            Click(window.BackButton);
            Assert.IsTrue(image.RenderTransform.Value.IsIdentity);
        }
        finally
        {
            window.Close();
        }
    }

    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task ScheduledRefreshKeepsExpandedPhotoAndZoomUntilFileIsRemoved()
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
            window.ExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var content = (FrameworkElement)window.Content;
            var size = new Size(960, 500);
            content.Measure(size);
            content.Arrange(new Rect(size));
            content.UpdateLayout();
            window.ZoomInButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.IsTrue(window.PanPhoto(Key.Right));
            var transform = window.PreviewImage.RenderTransform.Value;
            Assert.IsLessThan(0d, transform.OffsetX);

            var other = WritePhoto(folder, "new.jpg", DateTime.UtcNow.AddMinutes(1));
            await gallery.ScheduledRefreshAsync(false);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(path, gallery.SelectedImage?.Path);
            Assert.AreSame(gallery.SelectedImage, window.PhotoList.SelectedItem);
            Assert.AreSame(bitmap, window.PreviewImage.Source);
            Assert.AreEqual(Visibility.Visible, window.BackButton.Visibility);
            Assert.AreEqual(transform, window.PreviewImage.RenderTransform.Value);

            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(2));
            await gallery.ScheduledRefreshAsync(false);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(Visibility.Visible, window.BackButton.Visibility);
            Assert.IsTrue(window.PreviewImage.RenderTransform.Value.IsIdentity);
            Assert.IsNull(window.PreviewImage.Source);

            File.Delete(path);
            await gallery.ScheduledRefreshAsync(false);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(other, gallery.SelectedImage?.Path);
            Assert.AreEqual(Visibility.Collapsed, window.BackButton.Visibility);
            Assert.IsTrue(window.PreviewImage.RenderTransform.Value.IsIdentity);
        }
        finally
        {
            window.Close();
        }
    }

    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    public async Task ExpandedPreviewFitsAcrossLayoutsAndReturnsWhenFileDisappears()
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
            void Resize(double width, double height)
            {
                var size = new Size(width, height);
                content.Measure(size);
                content.Arrange(new Rect(size));
                content.UpdateLayout();
            }

            Resize(960, 500);
            Assert.AreEqual(Visibility.Collapsed, window.ExpandButton.Visibility);
            foreach (var (width, height) in new[] { (80, 40), (40, 80) })
            {
                var photo = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null,
                    new byte[width * height], width);
                window.PreviewImage.Source = photo;
                Assert.AreEqual(Visibility.Visible, window.ExpandButton.Visibility);
                window.ExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                foreach (var size in new[] { new Size(960, 500), new Size(340, 620) })
                {
                    Resize(size.Width, size.Height);
                    Assert.AreEqual(Visibility.Visible, window.BackButton.Visibility);
                    Assert.AreEqual(Visibility.Hidden, window.Library.Visibility);
                    Assert.AreSame(photo, window.PreviewImage.Source);
                    Assert.AreEqual(content.ActualWidth, window.Preview.ActualWidth);
                    var image = window.PreviewImage;
                    Assert.AreEqual((double)width / height, image.ActualWidth / image.ActualHeight, 0.01);
                    Assert.IsTrue(image.ActualWidth <= window.Preview.ActualWidth);
                    Assert.IsTrue(image.ActualHeight + window.BackButton.ActualHeight <= window.Preview.ActualHeight);
                }

                window.BackButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.AreEqual(Visibility.Visible, window.Library.Visibility);
                Assert.AreEqual(1, Grid.GetRow(window.Preview));
                Assert.AreSame(selected, gallery.SelectedImage);
                Resize(960, 500);
                Assert.AreEqual(1, Grid.GetColumn(window.Preview));
            }

            window.ExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            File.Delete(path);
            gallery.CheckSelectedFile();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(Visibility.Collapsed, window.BackButton.Visibility);
            Assert.AreEqual(Visibility.Visible, window.Library.Visibility);
            Assert.IsNull(window.PreviewImage.Photo);
        }
        finally
        {
            window.Close();
        }
    }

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
                    Assert.AreEqual(width >= 380, double.IsNaN(window.FolderLabel.Width));
                    Assert.AreEqual(photo == bing, source.Visibility == Visibility.Visible);
                    if (photo == bing)
                    {
                        var name = width >= 444 ? "Photo source" : "More photo source actions";
                        Assert.AreEqual(name, AutomationProperties.GetName(source));
                        Assert.AreEqual($"{name} (Alt+P)", source.ToolTip);
                        Assert.AreEqual(width >= 444, window.SourceLabel.ActualWidth > 0);
                        Assert.AreEqual(width < 444, window.MoreIcon.Visibility == Visibility.Visible);
                        Assert.AreEqual(width >= 444, window.SourceChevron.Visibility == Visibility.Visible);
                    }
                }
            }

            gallery.SelectedImage = bing;
            var menu = source.ContextMenu!;
            menu.PlacementTarget = source;
            menu.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(Visibility.Collapsed, ((MenuItem)menu.Items[0]).Visibility);
            Assert.AreEqual(Visibility.Visible, ((MenuItem)menu.Items[1]).Visibility);
            Assert.AreEqual(Visibility.Collapsed, ((MenuItem)menu.Items[2]).Visibility);
        }
        finally
        {
            window.Close();
        }
    }

    [TestCleanup]
    public void DeleteTemporaryDirectory() => _workspace.Dispose();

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
        Assert.AreEqual("Bing paused by Windows network or power settings.", gallery.RefreshStatus);
        Assert.IsFalse(gallery.RetryRefreshCommand.CanExecute(null));
        Assert.IsEmpty(notifications);

        downloader.Result = BingDownloadResult.Downloaded | BingDownloadResult.Failed;
        await gallery.ScheduledRefreshAsync(false);
        downloader.Result = BingDownloadResult.Failed;
        await gallery.ScheduledRefreshAsync(false);
        Assert.AreEqual(("Downloaded new Bing wallpapers. Some updates failed.", true),
            notifications.Single());

        await gallery.RefreshAsync(announceResult: true);
        Assert.HasCount(2, notifications);
        downloader.Result = BingDownloadResult.Downloaded;
        await gallery.ScheduledRefreshAsync(false);
        Assert.AreEqual(("Downloaded new Bing wallpapers.", false), notifications.Last());
        downloader.Result = BingDownloadResult.Failed;
        await gallery.ScheduledRefreshAsync(false);
        Assert.HasCount(4, notifications);
        Assert.AreEqual(("Could not update Bing wallpapers.", true), notifications.Last());
    }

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

    [TestMethod]
    public async Task PartialMetadataUpdateShowsCreditAndWarnsOnceUntilSuccessfulRetry()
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
        await gallery.RefreshAsync(announceResult: true);
        Assert.IsNull(gallery.GalleryRefreshStatus);
        Assert.IsFalse(gallery.RetryRefreshCommand.CanExecute(null));
        downloader.Result = BingDownloadResult.Failed;
        await gallery.ScheduledRefreshAsync(false);
        Assert.AreEqual(("Could not update Bing wallpapers.", true), notifications.Last());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ManualRefreshUsesSameMessageForToastAndWindows(bool downloaded)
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

        await gallery.RefreshAsync(announceResult: true);
        StringAssert.StartsWith(gallery.RefreshStatus, "Gallery refreshed at ");
        var expected = downloaded ? "Downloaded new Bing wallpapers." : gallery.RefreshStatus;
        Assert.AreEqual(expected, toasts.Single());
        Assert.IsEmpty(windows);

        active = false;
        await gallery.RefreshAsync(announceResult: true);
        expected = downloaded ? "Downloaded new Bing wallpapers." : gallery.RefreshStatus;
        Assert.AreEqual((expected, false), windows.Single());
        Assert.HasCount(1, toasts);
    }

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
        await gallery.RefreshAsync(announceResult: true);
        Assert.AreEqual("No photos in this folder.", messages.Single());

        settings.BasePath = WritePhoto(settings.BasePath, "file.jpg", DateTime.UtcNow);
        await gallery.ScheduledRefreshAsync(false);
        await gallery.ScheduledRefreshAsync(false);
        Assert.HasCount(2, messages);
        Assert.AreEqual("Wallpaper folder unavailable. Choose a folder in Settings.", messages.Last());
    }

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

    [TestMethod]
    public async Task BingFailureKeepsLocalPhotosAndManualRefreshClearsRetry()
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

        await gallery.RefreshAsync(announceResult: true);

        Assert.IsFalse(gallery.RetryRefreshCommand.CanExecute(null));
        Assert.IsNull(gallery.GalleryRefreshStatus);
        Assert.AreEqual(photo, gallery.Images.Single().Path);
    }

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
        await viewModel.RefreshAsync();

        Assert.IsEmpty(viewModel.Images);
        Assert.AreEqual(0, viewModel.TotalImageCount);
        Assert.IsNull(viewModel.SelectedImage);
        Assert.IsTrue(viewModel.CanChooseFolder);
        StringAssert.Contains(viewModel.FolderHint, selected);
        StringAssert.Contains(viewModel.FolderHint, "JPEG");
        Assert.IsFalse(await db.Images.AnyAsync());
    }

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
                Assert.IsTrue(window.RefreshFooter.TranslatePoint(new Point(), content).Y >=
                    window.RefreshButton.TranslatePoint(new Point(0, window.RefreshButton.ActualHeight), content).Y);
            }

            CheckEmptyState("No photos in this folder", busy: false, retry: false, choose: true);
            StringAssert.Contains(window.FolderHintText.Text, "JPEG, PNG, or BMP");
            StringAssert.Contains(window.FolderHintText.Text, folder);
            Assert.IsGreaterThan(0d, window.RefreshStatusScroll.ScrollableHeight);
            Assert.IsTrue(window.RefreshStatusScroll.Focusable);

            downloader.Result = BingDownloadResult.Failed;
            var refresh = gallery.RefreshAsync();
            CheckEmptyState("Scanning the wallpaper folder…", busy: true, retry: false, choose: false);
            await refresh;
            CheckEmptyState("Could not update Bing wallpapers.", busy: false, retry: true, choose: true);
            StringAssert.Contains(window.FolderHintText.Text, "Select Retry to check Bing again");

            settings.BasePath = Path.Combine(folder, "blocked");
            File.WriteAllText(settings.BasePath, "Unavailable");
            await gallery.RefreshAsync();
            CheckEmptyState("Wallpaper folder unavailable.", busy: false, retry: true, choose: true);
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
                Assert.AreEqual(card, window.PhotoViewport.Background);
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

    [DoNotParallelize]
    [STATestMethod(UseSTASynchronizationContext = true)]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public async Task RefreshWarningKeepsCachedPhotosAndOffersRecovery(bool unavailableFolder, bool expanded)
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
            if (expanded)
            {
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                window.PreviewImage.Source = BitmapSource.Create(80, 40, 96, 96, PixelFormats.Gray8, null,
                    new byte[80 * 40], 80);
                window.ExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            if (unavailableFolder)
            {
                Directory.Move(folder, backup);
                File.WriteAllText(folder, "Unavailable");
            }
            downloader.Result = BingDownloadResult.Failed;
            List<GalleryFeedback> feedback = [];
            gallery.AnnounceFeedback += feedback.Add;
            await gallery.RefreshAsync(announceResult: true);

            var footer = window.RefreshFooter;
            footer.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            var width = window.MinWidth - 32;
            footer.Measure(new Size(width, double.PositiveInfinity));
            footer.Arrange(new Rect(0, 0, width, footer.DesiredSize.Height));
            footer.UpdateLayout();

            Assert.AreEqual(photo, gallery.SelectedImage?.Path);
            Assert.AreEqual(photo, gallery.Images.Single().Path);
            Assert.AreEqual(expanded, window.BackButton.Visibility == Visibility.Visible);
            Assert.AreEqual(Visibility.Visible, window.RefreshFooter.Visibility);
            Assert.IsGreaterThan(0d, window.RefreshWarningIcon.ActualWidth);
            Assert.AreEqual(unavailableFolder ? "Folder unavailable." : "Could not update Bing wallpapers.",
                window.RefreshFeedback.Text);
            Assert.AreEqual(0d, window.RefreshStatusScroll.ScrollableHeight);
            Assert.AreEqual(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(window.RefreshFeedback));
            Assert.AreEqual(1, feedback.Count(item => item == GalleryFeedback.Refresh));
            Assert.AreEqual(Visibility.Collapsed, window.ToastPanel.Visibility);
            Assert.IsTrue(window.RetryButton.IsEnabled);
            Assert.AreEqual(unavailableFolder ? Visibility.Visible : Visibility.Collapsed,
                window.ChooseFolderButton.Visibility);

            if (unavailableFolder)
            {
                File.Delete(folder);
                Directory.Move(backup, folder);
            }
            downloader.Result = BingDownloadResult.Current;
            await gallery.RefreshAsync(announceResult: true);
            footer.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Assert.AreEqual(Visibility.Collapsed, window.RefreshFooter.Visibility);
            Assert.AreEqual(photo, gallery.SelectedImage?.Path);
        }
        finally
        {
            window.Close();
        }
    }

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
        await viewModel.RefreshAsync(announceResult: true);
        Assert.IsEmpty(viewModel.Images);
        Assert.IsFalse(await db.Images.AnyAsync());

        await viewModel.ResumeRefreshAsync();
        Assert.AreEqual(photo, viewModel.Images.Single().Path);
    }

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
        viewModel.SetWallpaperCommand.Execute(null);
        viewModel.ShowInFolderCommand.Execute(null);

        Assert.AreEqual(path, applied.Single());
        Assert.AreEqual(path, opened.Single());

        File.Delete(path);
        viewModel.SetWallpaperCommand.Execute(null);
        Assert.AreEqual("Wallpaper set.", notifications.Single());
        Assert.HasCount(1, applied);
        Assert.IsFalse(viewModel.SetWallpaperCommand.CanExecute(null));
        StringAssert.Contains(viewModel.PhotoStatus, "Wallpaper file unavailable.");
    }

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

        viewModel.SetWallpaperCommand.Execute(null);
        Assert.AreEqual("Could not set the wallpaper. Try another photo.", viewModel.PhotoStatus);

        fail = false;
        viewModel.SetWallpaperCommand.Execute(null);
        Assert.IsNull(viewModel.PhotoStatus);
    }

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

        Assert.AreEqual("Could not show the photo in File Explorer. Try again.", gallery.PhotoStatus);
        Assert.IsTrue(gallery.ShowInFolderCommand.CanExecute(null));
    }

    private static MainViewModel CreateViewModel(ApplicationDbContext db, ApplicationSettings settings,
        Action<string>? apply = null, Func<string, Task>? open = null, IBingDownloaderService? bingDownloader = null) =>
        new(settings, new WallpaperLibrary(db), NullLogger<MainViewModel>.Instance, action => action(),
            apply ?? (_ => { }), open, bingDownloader);

    private sealed class TestDownloader : IBingDownloaderService
    {
        public BingDownloadResult Result { get; set; }
        public Func<Task>? OnCheck { get; set; }

        public async Task<BingDownloadResult> CheckAsync(string folder, bool checkNow, CancellationToken cancellationToken)
        {
            if (OnCheck is not null)
            {
                await OnCheck();
            }
            return Result;
        }
    }

    private sealed class RetryBingDownloader : IBingDownloaderService
    {
        public Task<BingDownloadResult> CheckAsync(string folder, bool checkNow, CancellationToken cancellationToken) =>
            Task.FromResult(checkNow ? BingDownloadResult.Current : BingDownloadResult.Failed);
    }

    private static string WritePhoto(string directory, string name, DateTime date)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, "photo fixture");
        File.SetLastWriteTimeUtc(path, date);
        return path;
    }
}
