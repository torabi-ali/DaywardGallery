using DaywardGallery.Presentation.Gallery;
using DaywardGallery.Services.Wallpapers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace DaywardGallery.Tests.Presentation.Gallery;

[TestClass]
public class MainViewModelTests
{
    private readonly TestWorkspace _workspace = new();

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
        Assert.IsEmpty(notifications);

        downloader.Result = BingDownloadResult.Downloaded | BingDownloadResult.Failed;
        await gallery.ScheduledRefreshAsync(false);
        downloader.Result = BingDownloadResult.Failed;
        await gallery.ScheduledRefreshAsync(false);
        Assert.AreEqual(("Downloaded new Bing wallpapers. Some items could not be updated.", true),
            notifications.Single());

        await gallery.RefreshAsync(announceResult: true);
        Assert.HasCount(2, notifications);
        downloader.Result = BingDownloadResult.Downloaded;
        await gallery.ScheduledRefreshAsync(false);
        Assert.AreEqual(("Downloaded new Bing wallpapers.", false), notifications.Last());
        downloader.Result = BingDownloadResult.Failed;
        await gallery.ScheduledRefreshAsync(false);
        Assert.HasCount(4, notifications);
        Assert.AreEqual(("Could not get the Bing wallpaper.", true), notifications.Last());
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
        Assert.AreEqual(gallery.RefreshStatus, messages.Single());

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
        Assert.AreEqual("Could not get the Bing wallpaper.", gallery.GalleryRefreshStatus);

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
        Assert.AreEqual(unavailable, viewModel.FolderHint);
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

        viewModel.SetWallpaperCommand.Execute(null);
        viewModel.ShowInFolderCommand.Execute(null);

        Assert.AreEqual(path, applied.Single());
        Assert.AreEqual(path, opened.Single());

        File.Delete(path);
        viewModel.SetWallpaperCommand.Execute(null);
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
        StringAssert.Contains(viewModel.PhotoStatus, "Windows denied the wallpaper change.");

        fail = false;
        viewModel.SetWallpaperCommand.Execute(null);
        Assert.IsNull(viewModel.PhotoStatus);
    }

    private static MainViewModel CreateViewModel(ApplicationDbContext db, ApplicationSettings settings,
        Action<string>? apply = null, Func<string, Task>? open = null, IBingDownloaderService? bingDownloader = null) =>
        new(settings, new WallpaperLibrary(db), NullLogger<MainViewModel>.Instance, action => action(),
            apply ?? (_ => { }), open, bingDownloader);

    private sealed class TestDownloader : IBingDownloaderService
    {
        public BingDownloadResult Result { get; set; }

        public Task<BingDownloadResult> CheckAsync(string folder, bool checkNow, CancellationToken cancellationToken) =>
            Task.FromResult(Result);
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
