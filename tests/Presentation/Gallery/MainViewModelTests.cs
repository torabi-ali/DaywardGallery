using System.Collections.Specialized;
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

    [TestMethod]
    public async Task FilteringKeepsUnchangedRowsAndOnlyRemovesExcludedPhotos()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var date = DateTime.UtcNow;
        const int count = 40;
        for (var i = 0; i < count; i++)
        {
            WritePhoto(folder, i == 1 ? "other.jpg" : $"lake{i}.jpg", date.AddMinutes(-i));
        }

        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder, InitialLoadingImageCount = count });
        await gallery.Initialization;
        Assert.AreEqual(count, gallery.Images.Count);
        var selected = gallery.Images.Last();
        gallery.SelectedImage = selected;
        var changes = 0;
        ((INotifyCollectionChanged)gallery.Images).CollectionChanged += (_, _) => changes++;
        gallery.SearchText = "lake";
        Assert.AreEqual(count - 1, gallery.Images.Count);
        Assert.AreSame(selected, gallery.SelectedImage);
        Assert.AreEqual(1, changes);
        gallery.SearchText = "";
        Assert.AreEqual("other.jpg", gallery.Images[1].Name);
        Assert.AreSame(selected, gallery.SelectedImage);
        Assert.AreEqual(2, changes);
    }

    [TestMethod]
    public async Task SlowFilePollIgnoresChangedSelectionHideAndExitAndRecoversOnReconnect()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        WritePhoto(folder, "first.png", DateTime.UtcNow);
        WritePhoto(folder, "second.png", DateTime.UtcNow.AddMinutes(-1));
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder });
        await gallery.Initialization;
        using var release = new ManualResetEventSlim();
        gallery.FileExists = _ =>
        {
            Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(5)));
            return false;
        };

        var poll = gallery.CheckSelectedFileAsync();
        Assert.AreSame(poll, gallery.CheckSelectedFileAsync());
        var second = gallery.Images[1];
        gallery.SelectedImage = second;
        release.Set();
        await poll;
        Assert.AreSame(second, gallery.PreviewPhoto);

        release.Reset();
        poll = gallery.CheckSelectedFileAsync();
        gallery.InvalidateFileCheck();
        release.Set();
        await poll;
        Assert.AreSame(second, gallery.PreviewPhoto);

        await gallery.CheckSelectedFileAsync();
        Assert.IsNull(gallery.PreviewPhoto);
        var offline = gallery.FileExists;
        gallery.FileExists = File.Exists;
        await gallery.CheckSelectedFileAsync();
        Assert.AreSame(second, gallery.PreviewPhoto);

        release.Reset();
        gallery.FileExists = offline;
        poll = gallery.CheckSelectedFileAsync();
        await gallery.StopRefreshAsync();
        release.Set();
        await poll;
        Assert.AreSame(second, gallery.PreviewPhoto);
    }

    [TestMethod]
    public async Task EmptyGalleryOffersRecoveryUntilFirstPhotoArrives()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = _workspace.GetPath("Photos");
        var downloader = new TestDownloader { Result = BingDownloadResult.Failed };
        var gallery = CreateViewModel(db, new ApplicationSettings { BasePath = folder }, bingDownloader: downloader);
        await gallery.Initialization;
        Assert.IsTrue(gallery.ChooseFolderCommand.CanExecute(null));
        Assert.IsTrue(gallery.RetryRefreshCommand.CanExecute(null));
        StringAssert.Contains(gallery.FolderHint!, "Retry Bing");

        downloader.Result = BingDownloadResult.Current;
        await gallery.RefreshAsync(manual: true);
        Assert.IsFalse(gallery.RetryRefreshCommand.CanExecute(null));
        Assert.IsTrue(gallery.ChooseFolderCommand.CanExecute(null));
        StringAssert.Contains(gallery.FolderHint!, folder);

        var path = WritePhoto(folder, "first.png", DateTime.UtcNow);
        await gallery.ScheduledRefreshAsync(false);
        Assert.AreEqual(path, gallery.PreviewPhoto?.Path);
        Assert.IsFalse(gallery.ChooseFolderCommand.CanExecute(null));
        Assert.IsNull(gallery.FolderHint);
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
        var service = new NotificationService(() => false, (_, _) => Assert.Fail("Unexpected toast."),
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
    [TestMethod]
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
        List<(string Message, bool Warning)> notifications = [];
        gallery.BackgroundRefreshNotification += (message, warning) => notifications.Add((message, warning));
        await gallery.ScheduledRefreshAsync(false);
        Assert.AreEqual(PauseMessage, gallery.GalleryRefreshStatus);
        Assert.IsFalse(gallery.CanRetryRefresh);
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
        Assert.AreEqual(PauseMessage, gallery.GalleryRefreshStatus);
        Assert.AreEqual(("Downloaded new Bing wallpapers.", false), notifications.Single());

        downloader.OnCheck = null;
        downloader.Result = BingDownloadResult.Current;
        await gallery.ScheduledRefreshAsync(false);
        Assert.IsNull(gallery.GalleryRefreshStatus);
        Assert.AreEqual(selected, gallery.SelectedImage?.Path);
        Assert.HasCount(1, notifications);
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
        var service = new NotificationService(() => active, (message, _) => toasts.Add(message),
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
        gallery.AllowManualBingCheck = () => GalleryCommands.AllowManualBingCheck(metered, null, (handle, page) =>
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
            ArchiveEntry = """{"title":"Mountain Lake","startdate":"20261217"}"""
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

    [TestMethod]
    public async Task ExitWaitsForActiveCheckAndDiscardsLateRefreshResults()
    {
        using var db = _workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var downloader = new TestDownloader
        {
            Result = BingDownloadResult.Failed,
            OnCheck = () =>
            {
                started.SetResult();
                return release.Task;
            }
        };
        var settings = new ApplicationSettings { BasePath = _workspace.GetPath("Photos"), AutomaticBingDownloads = true };
        var gallery = CreateViewModel(db, settings, bingDownloader: downloader);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var stop = gallery.StopRefreshAsync();
        Assert.AreSame(stop, gallery.RefreshAsync(manual: true));
        Assert.IsFalse(stop.IsCompleted);
        release.SetResult();
        await stop;
        Assert.HasCount(1, downloader.Checks);
        Assert.IsFalse(gallery.IsRefreshing);
        Assert.IsFalse(gallery.CanRetryRefresh);
        Assert.AreEqual("Refresh stopped.", gallery.RefreshStatus);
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
        var enabled = false;
        gallery.SetWallpaperCommand.CanExecuteChanged += (_, _) =>
            enabled = gallery.SetWallpaperCommand.CanExecute(null);
        gallery.SetPreviewReady(previous, true);
        Assert.IsTrue(enabled);
        Assert.IsTrue(gallery.SetWallpaperCommand.CanExecute(null));

        File.SetLastWriteTimeUtc(path, previous.ModifiedUtc.AddMinutes(1));
        await gallery.RefreshAsync();
        Assert.IsFalse(enabled);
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
            NullLogger<MainViewModel>.Instance, (_, position) => applied.Add(position));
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
        var announcements = new List<GalleryFeedback>();
        gallery.AnnounceFeedback += announcements.Add;
        gallery.ShowInFolderCommand.Execute(null);
        await gallery.FileAction;
        Assert.AreEqual(GalleryFeedback.Photo, announcements.Single());
    }

    /// <summary>
    /// Creates a gallery view model with test storage and configurable action handlers.
    /// </summary>
    private static MainViewModel CreateViewModel(ApplicationDbContext db, ApplicationSettings settings,
        Action<string>? apply = null, Func<string, Task>? open = null, IBingDownloaderService? bingDownloader = null) =>
        new(settings, new WallpaperLibrary(db), NullLogger<MainViewModel>.Instance,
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
