using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DaywardGallery.Presentation.Gallery;
using DaywardGallery.Services.Wallpapers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Serilog;

namespace DaywardGallery.Tests.Services.Wallpapers;

[TestClass]
public class BingDownloaderServiceTests
{
    private const string ImageUrl = "/th?id=OHR.Fixture_1920x1080.jpg";
    private const string UhdUrl = "/th?id=OHR.Fixture_UHD.jpg";
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private readonly TestWorkspace _workspace = new();
    private ApplicationDbContext _db = null!;
    private string StatePath => _workspace.GetPath("bing-wallpaper.json");

    [TestInitialize]
    public async Task CreateDatabase()
    {
        _db = _workspace.CreateDbContext();
        await _db.Database.MigrateAsync();
    }

    [TestCleanup]
    public void DeleteTemporaryDirectory()
    {
        _db.Dispose();
        _workspace.Dispose();
    }

    [TestMethod]
    public async Task LogsBingChecksAtInformationAndIndividualEntriesOnlyAtTrace()
    {
        using var handler = new StubHttpMessageHandler(_ => Archive("20261206", available: false));
        var path = _workspace.GetPath("bing.log");
        using var logger = new LoggerConfiguration().MinimumLevel.Verbose()
            .WriteTo.File(path, outputTemplate: "{Level:u3} {Message:lj}{NewLine}").CreateLogger();
        using var factory = LoggerFactory.Create(builder => builder.ConfigureLogging(logger));
        var service = new BingDownloaderService(new TestClientFactory(handler), StatePath,
            factory.CreateLogger<BingDownloaderService>(), new TestClock(Start), () => "ja-JP",
            new WallpaperLibrary(_db), () => false);
        var folder = _workspace.GetPath("Wallpapers");
        await CheckAsync(service, folder);
        await CheckAsync(service, folder);

        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        var log = reader.ReadToEnd();
        StringAssert.Contains(log, "INF Checking Bing wallpapers for ja-JP");
        StringAssert.Contains(log, "VRB Bing entry");
        StringAssert.Contains(log, "INF Bing check finished");
        StringAssert.Contains(log, "DBG Skipped Bing check");
        Assert.IsFalse(log.Contains(ImageUrl));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task FirstCheckFillsAvailableArchiveAndLaterChecksDownloadNewPhotos(bool upgrade)
    {
        var clock = new TestClock(Start);
        var folder = Directory.CreateDirectory(_workspace.GetPath("Wallpapers")).FullName;
        var archiveQueries = new List<string>();
        var imageDownloads = 0;
        var publicationDate = new DateOnly(2026, 12, 6);
        var photo = CreateJpeg();
        var firstPhoto = Path.Combine(folder, "Bing-20261206.jpg");
        if (upgrade)
        {
            File.WriteAllBytes(firstPhoto, photo);
            File.WriteAllText(StatePath, JsonSerializer.Serialize(new { Folder = folder, CheckedAt = Start, Failed = false }));
        }

        using var handler = new StubHttpMessageHandler(request =>
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/HPImageArchive.aspx")
            {
                archiveQueries.Add(uri.Query);
                return uri.Query switch
                {
                    "?format=js&idx=0&n=8&mkt=ja-JP" => ArchivePage(publicationDate, 0, 8),
                    "?format=js&idx=7&n=8&mkt=ja-JP" => ArchivePage(publicationDate, 7, 8),
                    _ => throw new AssertFailedException($"Unexpected archive request {uri.Query}.")
                };
            }

            StringAssert.EndsWith(uri.PathAndQuery, "_UHD.jpg");
            imageDownloads++;
            return new HttpResponseMessage { Content = new ByteArrayContent(photo) };
        });

        var initialResult = BingDownloadResult.Downloaded;
        if (upgrade)
        {
            initialResult |= BingDownloadResult.MetadataUpdated;
        }

        var initialService = CreateService(handler, clock);
        Assert.AreEqual<DateTimeOffset?>(upgrade ? Start : null, initialService.LastSuccessfulCheck);
        Assert.AreEqual(initialResult, await CheckAsync(initialService, folder));
        Assert.HasCount(15, Directory.GetFiles(folder));
        var oldest = Path.Combine(folder, "Bing-20261122.jpg");
        Assert.AreEqual(new DateTime(2026, 11, 22), File.GetLastWriteTime(oldest).Date);
        CollectionAssert.AreEqual(photo, File.ReadAllBytes(firstPhoto));
        CollectionAssert.AreEqual(new[] { "?format=js&idx=0&n=8&mkt=ja-JP", "?format=js&idx=7&n=8&mkt=ja-JP" },
            archiveQueries.ToArray());
        const int initialDownloads = 15;
        Assert.AreEqual(initialDownloads, imageDownloads);

        var restarted = CreateService(handler, clock);
        clock.Now = Start.AddHours(12).AddSeconds(-1);
        Assert.AreEqual(BingDownloadResult.Current, await CheckAsync(restarted, folder));
        Assert.HasCount(2, archiveQueries);

        clock.Now = Start.AddHours(12);
        Assert.AreEqual(BingDownloadResult.Current, await CheckAsync(restarted, folder));
        Assert.HasCount(3, archiveQueries);
        Assert.AreEqual("?format=js&idx=0&n=8&mkt=ja-JP", archiveQueries[^1]);
        Assert.AreEqual(initialDownloads, imageDownloads);

        clock.Now = Start.AddDays(1);
        publicationDate = publicationDate.AddDays(1);
        Assert.AreEqual(BingDownloadResult.Downloaded, await CheckAsync(restarted, folder));
        Assert.AreEqual(initialDownloads + 1, imageDownloads);
        Assert.IsTrue(File.Exists(Path.Combine(folder, "Bing-20261207.jpg")));
        CollectionAssert.AreEqual(photo, File.ReadAllBytes(firstPhoto));
    }

    [TestMethod]
    [DataRow(3, false)]
    [DataRow(3, true)]
    [DataRow(10, false)]
    [DataRow(20, false)]
    public async Task StartupDownloadsAndIndexesMissedWallpapers(int daysAway, bool legacyState)
    {
        var db = _db;
        var clock = new TestClock(Start);
        var folder = Directory.CreateDirectory(_workspace.GetPath("Photos")).FullName;
        var latest = DateOnly.FromDateTime(Start.UtcDateTime);
        var photo = CreateJpeg();
        var archiveQueries = new List<string>();
        var imageDownloads = 0;
        using var handler = new StubHttpMessageHandler(request =>
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/HPImageArchive.aspx")
            {
                archiveQueries.Add(uri.Query);
                var offset = uri.Query.Contains("idx=7", StringComparison.Ordinal) ? 7 : 0;
                return ArchivePage(latest, offset, 8);
            }

            imageDownloads++;
            return new HttpResponseMessage { Content = new ByteArrayContent(photo) };
        });
        Assert.AreEqual(BingDownloadResult.Downloaded, await CheckAsync(CreateService(handler, clock), folder));
        var deleted = Path.Combine(folder, "Bing-20261205.jpg");
        if (legacyState)
        {
            File.WriteAllText(StatePath, JsonSerializer.Serialize(new
            {
                Folder = folder,
                CheckedAt = Start,
                Failed = false,
                ArchiveFilled = true
            }));
        }
        else
        {
            File.Delete(deleted);
        }
        archiveQueries.Clear();
        imageDownloads = 0;
        clock.Now = Start.AddDays(daysAway);
        latest = latest.AddDays(daysAway);

        var viewModel = new MainViewModel(new ApplicationSettings { BasePath = folder }, new WallpaperLibrary(db),
            NullLogger<MainViewModel>.Instance, action => action(), (_, _) => { }, bingDownloader: CreateService(handler, clock));
        await viewModel.Initialization;

        var expectedCount = Math.Min(15, daysAway);
        var indexedNames = (await db.Images.Select(image => image.Path).ToListAsync()).Select(Path.GetFileName);
        var expectedNames = Enumerable.Range(0, expectedCount).Select(offset =>
            latest.AddDays(-offset).ToString("'Bing-'yyyyMMdd'.jpg'", CultureInfo.InvariantCulture));
        Assert.AreEqual(expectedCount, imageDownloads);
        Assert.IsTrue(expectedNames.All(indexedNames.Contains));
        Assert.AreEqual(expectedNames.First(), viewModel.Images[0].Name);
        Assert.HasCount(daysAway >= 8 || legacyState ? 2 : 1, archiveQueries);
        Assert.AreEqual(legacyState, File.Exists(deleted));
        Assert.IsFalse(viewModel.CanRetryRefresh);
    }

    [TestMethod]
    public async Task FailedCatchUpRetriesTheMissingDateAcrossRestart()
    {
        var clock = new TestClock(Start);
        var folder = Directory.CreateDirectory(_workspace.GetPath("Photos")).FullName;
        var latest = DateOnly.FromDateTime(Start.UtcDateTime);
        var photo = CreateJpeg();
        var failMiddleDate = true;
        var downloads = new List<string>();
        using var handler = new StubHttpMessageHandler(request =>
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/HPImageArchive.aspx")
            {
                var offset = uri.Query.Contains("idx=7", StringComparison.Ordinal) ? 7 : 0;
                return ArchivePage(latest, offset, 8);
            }

            downloads.Add(uri.Query);
            return failMiddleDate && uri.Query.Contains("20261208", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage { Content = new ByteArrayContent(photo) };
        });
        Assert.AreEqual(BingDownloadResult.Downloaded, await CheckAsync(CreateService(handler, clock), folder));
        clock.Now = Start.AddDays(3);
        latest = latest.AddDays(3);

        Assert.AreEqual(BingDownloadResult.Downloaded | BingDownloadResult.Failed,
            await CheckAsync(CreateService(handler, clock), folder));
        Assert.IsTrue(File.Exists(Path.Combine(folder, "Bing-20261209.jpg")));
        Assert.IsTrue(File.Exists(Path.Combine(folder, "Bing-20261207.jpg")));
        var missing = Path.Combine(folder, "Bing-20261208.jpg");
        Assert.IsFalse(File.Exists(missing));

        downloads.Clear();
        failMiddleDate = false;
        clock.Now = clock.Now.AddMinutes(15);
        Assert.AreEqual(BingDownloadResult.Downloaded, await CheckAsync(CreateService(handler, clock), folder));
        CollectionAssert.AreEqual(new[] { "?id=OHR.Fixture20261208_UHD.jpg" }, downloads.ToArray());
        CollectionAssert.AreEqual(photo, File.ReadAllBytes(missing));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task MissingOrInvalidUhdFallsBackToTheStandardJpeg(bool missing)
    {
        var photo = CreateJpeg();
        var requests = new List<string>();
        using var handler = new StubHttpMessageHandler(request =>
        {
            var uri = request.RequestUri!;
            requests.Add(uri.PathAndQuery);
            return uri.AbsolutePath == "/HPImageArchive.aspx" ? Archive("20261206")
                : uri.PathAndQuery == ImageUrl ? new HttpResponseMessage { Content = new ByteArrayContent(photo) }
                : missing ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage { Content = new StringContent("Invalid image") };
        });
        var service = CreateService(handler, new TestClock(Start));
        var folder = Directory.CreateDirectory(_workspace.GetPath("Photos")).FullName;

        Assert.AreEqual(BingDownloadResult.Downloaded, await CheckAsync(service, folder));
        CollectionAssert.AreEqual(new[] { UhdUrl, ImageUrl }, requests.Where(path => path.StartsWith("/th?",
            StringComparison.Ordinal)).ToArray());
        CollectionAssert.AreEqual(photo, File.ReadAllBytes(Directory.GetFiles(folder).Single()));
    }

    [TestMethod]
    [DataRow(false, ImageUrl)]
    [DataRow(true, "https://example.test/th?id=external.jpg")]
    public async Task SkipsUnavailableImagesAndRejectsAnExternalImageUri(bool available, string imageUrl)
    {
        var folder = Directory.CreateDirectory(_workspace.GetPath("Photos")).FullName;
        var requests = 0;
        using var handler = new StubHttpMessageHandler(_ =>
        {
            requests++;
            return Archive("20261206", imageUrl, available: available);
        });

        var result = await CheckAsync(CreateService(handler, new TestClock(Start)), folder);

        Assert.AreEqual(available ? BingDownloadResult.Failed : BingDownloadResult.Current, result);
        Assert.AreEqual(2, requests);
        Assert.IsEmpty(Directory.GetFiles(folder));
    }

    [TestMethod]
    public async Task CancelledDownloadLeavesNoPhotoOrCheckState()
    {
        using var cancel = new CancellationTokenSource();
        using var handler = new StubHttpMessageHandler((request, token) =>
        {
            if (request.RequestUri!.AbsolutePath == "/HPImageArchive.aspx")
            {
                return Task.FromResult(Archive("20261206"));
            }

            cancel.Cancel();
            return Task.FromCanceled<HttpResponseMessage>(token);
        });
        var folder = Directory.CreateDirectory(_workspace.GetPath("Photos")).FullName;
        var service = CreateService(handler, new TestClock(Start));

        await Assert.ThrowsAsync<OperationCanceledException>(() => service.CheckAsync(folder, false, cancel.Token));

        Assert.IsEmpty(Directory.GetFiles(folder));
        Assert.IsFalse(File.Exists(StatePath));
    }

    [TestMethod]
    public async Task FailedCheckRetriesAfterFifteenMinutesAcrossRestart()
    {
        var clock = new TestClock(Start);
        var folder = Directory.CreateDirectory(_workspace.GetPath("Photos")).FullName;
        var photo = CreateJpeg();
        var online = false;
        var checks = 0;
        using var handler = new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/HPImageArchive.aspx")
            {
                checks++;
                return online ? Archive("20261206") : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            return new HttpResponseMessage { Content = new ByteArrayContent(photo) };
        });

        Assert.AreEqual(BingDownloadResult.Failed, await CheckAsync(CreateService(handler, clock), folder));
        Assert.AreEqual(2, checks);

        online = true;
        var restarted = CreateService(handler, clock);
        Assert.IsNull(restarted.LastSuccessfulCheck);
        clock.Now = Start.AddMinutes(15).AddSeconds(-1);
        Assert.AreEqual(BingDownloadResult.Failed, await CheckAsync(restarted, folder));
        Assert.AreEqual(2, checks);

        clock.Now = Start.AddMinutes(15);
        Assert.AreEqual(BingDownloadResult.Downloaded, await CheckAsync(restarted, folder));
        Assert.AreEqual(4, checks);
        CollectionAssert.AreEqual(photo, File.ReadAllBytes(Path.Combine(folder, "Bing-20261206.jpg")));

        var success = clock.Now;
        Assert.AreEqual(success, restarted.LastSuccessfulCheck);
        clock.Now = clock.Now.AddMinutes(15);
        Assert.AreEqual(BingDownloadResult.Current, await CheckAsync(restarted, folder));
        Assert.AreEqual(4, checks);
        Assert.AreEqual(success, restarted.LastSuccessfulCheck);

        online = false;
        Assert.AreEqual(BingDownloadResult.Failed, await restarted.CheckAsync(folder, true, CancellationToken.None));
        Assert.AreEqual(success, CreateService(handler, clock).LastSuccessfulCheck);
    }

    [TestMethod]
    public async Task PartialBackfillShowsAvailablePhotosAndRetryDownloadsTheMissingPhoto()
    {
        var db = _db;
        var folder = Directory.CreateDirectory(_workspace.GetPath("Photos")).FullName;
        var existing = Path.Combine(folder, "local.jpg");
        var photo = CreateJpeg();
        File.WriteAllBytes(existing, photo);
        var invalidImage = true;
        var archiveChecks = 0;
        var savedOlderDownloads = 0;
        using var handler = new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/HPImageArchive.aspx")
            {
                archiveChecks++;
                return request.RequestUri.Query.Contains("idx=7", StringComparison.Ordinal)
                    ? ArchivePage(new DateOnly(2026, 12, 5), 0, 2)
                    : Archive("20261206", urlBase: null);
            }

            if (request.RequestUri.Query.Contains("20261204", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            if (request.RequestUri.Query.Contains("20261205", StringComparison.Ordinal))
            {
                savedOlderDownloads++;
                return new HttpResponseMessage { Content = new ByteArrayContent(photo) };
            }

            return new HttpResponseMessage
            {
                Content = invalidImage ? new StringContent("Invalid JPEG") : new ByteArrayContent(photo)
            };
        });
        var downloader = CreateService(handler, new TestClock(Start));
        var viewModel = new MainViewModel(new ApplicationSettings { BasePath = folder }, new WallpaperLibrary(db),
            NullLogger<MainViewModel>.Instance, action => action(), (_, _) => { }, bingDownloader: downloader)
        {
            AllowManualBingCheck = () => true
        };
        await viewModel.Initialization;

        Assert.AreEqual(existing, viewModel.SelectedImage?.Path);
        Assert.IsTrue(viewModel.CanRetryRefresh);
        Assert.AreEqual("Downloaded new Bing wallpapers. Some updates failed.",
            viewModel.GalleryRefreshStatus);
        Assert.HasCount(2, viewModel.Images);
        Assert.IsTrue(viewModel.Images.Any(image => image.Name == "Bing-20261205.jpg"));

        invalidImage = false;
        await viewModel.RefreshAsync();
        Assert.AreEqual(2, archiveChecks);
        Assert.IsTrue(viewModel.CanRetryRefresh);
        await viewModel.RefreshAsync(manual: true);
        Assert.AreEqual(2, archiveChecks);
        await viewModel.CheckBingAsync();

        Assert.AreEqual(4, archiveChecks);
        Assert.AreEqual(1, savedOlderDownloads);
        Assert.IsFalse(viewModel.CanRetryRefresh);
        Assert.HasCount(3, viewModel.Images);
        Assert.AreEqual(existing, viewModel.SelectedImage?.Path);
        Assert.IsTrue(await db.Images.AnyAsync(image => image.Path == Path.Combine(folder, "Bing-20261206.jpg")));
        CollectionAssert.AreEqual(photo, File.ReadAllBytes(existing));

        await viewModel.CheckBingAsync();
        Assert.AreEqual(5, archiveChecks);
    }

    [TestMethod]
    [DataRow("A winter morning", "A winter morning")]
    [DataRow("Info", "Bing-20261206.jpg")]
    [DataRow(" INFO ", "Bing-20261206.jpg")]
    public async Task ArchiveDetailsStayWithTheVerifiedPhotoAndKeepUnknownFields(string title, string expectedName)
    {
        var folder = Directory.CreateDirectory(_workspace.GetPath("Photos")).FullName;
        var library = new WallpaperLibrary(_db);
        var photo = CreateJpeg();
        using var handler = new StubHttpMessageHandler(request => request.RequestUri!.AbsolutePath == "/th"
            ? new HttpResponseMessage { Content = new ByteArrayContent(photo) }
            : ArchiveWithTitle(title, "20261206"));

        Assert.AreEqual(BingDownloadResult.Downloaded, await CheckAsync(CreateService(handler, new TestClock(Start)), folder));
        var image = (await library.RefreshAsync(folder, CancellationToken.None)).Single();
        var details = image.BingDetails!;
        Assert.AreEqual(expectedName, image.DisplayName);
        Assert.AreEqual("A snowy field (© Example Photographer)", details.Copyright);
        Assert.AreEqual(new DateOnly(2026, 12, 6), details.PublishedOn);
        Assert.AreEqual("https://www.bing.com/search?q=winter", details.AboutUrl?.AbsoluteUri);
        Assert.IsNull(details.QuizUrl);
        Assert.AreEqual(BingDownloaderService.BaseAddress.GetLeftPart(UriPartial.Authority) + UhdUrl,
            details.ImageUrl?.AbsoluteUri);
        using var archive = JsonDocument.Parse(details.ArchiveEntry);
        Assert.AreEqual("ja-JP", details.Market);
        var entry = archive.RootElement;
        Assert.AreEqual(title, entry.GetProperty("title").GetString());
        Assert.AreEqual("202612060800", entry.GetProperty("fullstartdate").GetString());
        Assert.AreEqual(42, entry.GetProperty("futurefield").GetInt32());

        var otherFolder = Directory.CreateDirectory(_workspace.GetPath("Other")).FullName;
        await library.RefreshAsync(otherFolder, CancellationToken.None);
        await library.RefreshAsync(folder, CancellationToken.None);
        using var restartedDb = _workspace.CreateDbContext();
        var restartedLibrary = new WallpaperLibrary(restartedDb);
        Assert.AreEqual(details, (await restartedLibrary.ReadCachedAsync(folder, CancellationToken.None)).Single().BingDetails);

        File.AppendAllText(image.Path, "replacement");
        Assert.IsNull((await restartedLibrary.ReadCachedAsync(folder, CancellationToken.None)).Single().BingDetails);
        Assert.IsNull((await restartedLibrary.RefreshAsync(folder, CancellationToken.None)).Single().BingDetails);
    }

    [TestMethod]
    public async Task UpgradeEnrichesMatchingArchivePhotosWithoutReplacingExistingFiles()
    {
        var folder = Directory.CreateDirectory(_workspace.GetPath("Photos")).FullName;
        var path = Path.Combine(folder, "Bing-20261205.jpg");
        var differentPhoto = Path.Combine(folder, "Bing-20261204.jpg");
        var photo = CreateJpeg();
        var uhdPhoto = CreateJpeg(127);
        byte[] differentBytes = [.. photo, 0];
        File.WriteAllBytes(path, photo);
        File.WriteAllBytes(differentPhoto, differentBytes);
        File.SetLastWriteTimeUtc(path, Start.UtcDateTime.AddHours(1));
        File.SetLastWriteTimeUtc(differentPhoto, Start.UtcDateTime);
        var originalTimestamp = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(StatePath, JsonSerializer.Serialize(new
        {
            Folder = folder,
            CheckedAt = Start,
            Failed = false,
            ArchiveFilled = true,
            LatestPublicationDate = new DateOnly(2026, 12, 6)
        }));

        using var handler = new StubHttpMessageHandler(request => request.RequestUri!.AbsolutePath == "/th"
            ? new HttpResponseMessage
            {
                Content = new ByteArrayContent(request.RequestUri.PathAndQuery == UhdUrl ? uhdPhoto : photo)
            }
            : request.RequestUri.Query.Contains("idx=7", StringComparison.Ordinal)
                ? ArchivePage(new DateOnly(2026, 11, 29), 0, 1)
                : ArchiveWithDetails("20261205", "20261204"));
        var library = new WallpaperLibrary(_db);
        var downloader = CreateService(handler, new TestClock(Start));
        string? copied = null;
        var viewModel = new MainViewModel(new ApplicationSettings { BasePath = folder }, library,
            NullLogger<MainViewModel>.Instance, action => action(), (_, _) => { }, bingDownloader: downloader,
            copyText: text => copied = text);
        await viewModel.Initialization;

        Assert.AreEqual(path, viewModel.SelectedImage?.Path);
        Assert.AreEqual("A winter morning", viewModel.SelectedImage?.BingDetails?.Title);
        Assert.AreEqual(ImageUrl, viewModel.SelectedImage?.BingDetails?.ImageUrl?.PathAndQuery);
        Assert.IsTrue(viewModel.CopyBingCopyrightCommand.CanExecute(null));
        List<string> notifications = [];
        viewModel.NotificationRequested += notifications.Add;
        viewModel.CopyBingCopyrightCommand.Execute(null);
        Assert.AreEqual("Copyright text copied.", notifications.Single());
        Assert.AreEqual(viewModel.SelectedImage!.BingDetails!.Copyright, copied);
        var unmatched = viewModel.Images.Single(image => image.Path == differentPhoto);
        Assert.IsNull(unmatched.BingDetails);
        viewModel.SelectedImage = unmatched;
        Assert.IsFalse(viewModel.CopyBingCopyrightCommand.CanExecute(null));
        Assert.AreEqual(originalTimestamp, File.GetLastWriteTimeUtc(path));
        CollectionAssert.AreEqual(photo, File.ReadAllBytes(path));
        CollectionAssert.AreEqual(differentBytes, File.ReadAllBytes(differentPhoto));
        Assert.HasCount(2, Directory.GetFiles(folder));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task PausedCheckLeavesBingDueUntilManualRefreshOrRestrictionsEnd(bool manual)
    {
        var paused = true;
        var requests = 0;
        using var handler = new StubHttpMessageHandler(_ =>
        {
            requests++;
            return Archive("20261206", available: false);
        });
        var service = CreateService(handler, new TestClock(Start), () => paused);
        var folder = _workspace.GetPath("Wallpapers");

        Assert.AreEqual(BingDownloadResult.Paused, await CheckAsync(service, folder));
        Assert.AreEqual(0, requests);
        Assert.IsFalse(File.Exists(StatePath));

        paused = manual;
        await service.CheckAsync(folder, manual, CancellationToken.None);
        Assert.IsTrue(requests > 0);
        Assert.IsTrue(File.Exists(StatePath));
    }

    [TestMethod]
    public async Task PauseBetweenPhotosPreservesCompletedPhotoAndPreviousCheckUntilResume()
    {
        var folder = Directory.CreateDirectory(_workspace.GetPath("Wallpapers")).FullName;
        var previous = JsonSerializer.Serialize(new { Folder = folder, CheckedAt = Start.AddDays(-1), Failed = false });
        File.WriteAllText(StatePath, previous);
        var photos = 0;
        var paused = false;
        var jpeg = CreateJpeg();
        using var handler = new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath != "/th")
            {
                return ArchiveWithDetails("20261206", "20261205");
            }

            paused = ++photos == 1;
            return new HttpResponseMessage { Content = new ByteArrayContent(jpeg) };
        });
        var service = CreateService(handler, new TestClock(Start), () => paused);

        Assert.AreEqual(BingDownloadResult.Downloaded | BingDownloadResult.Paused, await CheckAsync(service, folder));
        Assert.AreEqual(1, photos);
        Assert.IsTrue(File.Exists(Path.Combine(folder, "Bing-20261206.jpg")));
        Assert.AreEqual(previous, File.ReadAllText(StatePath));

        paused = false;
        Assert.AreEqual(BingDownloadResult.Downloaded, await CheckAsync(service, folder));
        Assert.AreEqual(2, photos);
        Assert.IsTrue(File.Exists(Path.Combine(folder, "Bing-20261205.jpg")));
        Assert.AreNotEqual(previous, File.ReadAllText(StatePath));
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task PauseStopsNextArchivePageImageOrFallback(bool available, bool tryUhd)
    {
        var requests = 0;
        var limit = tryUhd ? 2 : 1;
        using var handler = new StubHttpMessageHandler(_ => ++requests == 1
            ? Archive("20261206", available: available)
            : new HttpResponseMessage(HttpStatusCode.NotFound));
        var service = CreateService(handler, new TestClock(Start), () => requests >= limit);

        Assert.AreEqual(BingDownloadResult.Paused, await CheckAsync(service, _workspace.GetPath("Wallpapers")));
        Assert.AreEqual(limit, requests);
        Assert.IsFalse(File.Exists(StatePath));
    }

    private BingDownloaderService CreateService(HttpMessageHandler handler, TimeProvider clock,
        Func<bool>? pauseAutomaticDownloads = null) =>
        new(new TestClientFactory(handler), StatePath, NullLogger<BingDownloaderService>.Instance, clock, () => "ja-JP",
            new WallpaperLibrary(_db), pauseAutomaticDownloads ?? (() => false));

    private static Task<BingDownloadResult> CheckAsync(BingDownloaderService service, string folder) =>
        service.CheckAsync(folder, checkNow: false, CancellationToken.None);

    private static HttpResponseMessage Archive(string date, string url = ImageUrl, string? urlBase = "/th?id=OHR.Fixture",
        bool available = true) => new()
        {
            Content = JsonContent.Create(new { images = new[] { new { startdate = date, url, urlbase = urlBase, wp = available } } })
        };

    private static HttpResponseMessage ArchivePage(DateOnly publicationDate, int offset, int count) => new()
    {
        Content = JsonContent.Create(new
        {
            images = Enumerable.Range(offset, count).Select(days =>
            {
                var date = publicationDate.AddDays(-days).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                return new { startdate = date, url = $"/th?id=OHR.Fixture{date}.jpg", urlbase = $"/th?id=OHR.Fixture{date}" };
            })
        })
    };

    private static HttpResponseMessage ArchiveWithDetails(params string[] dates) =>
        ArchiveWithTitle("A winter morning", dates);

    private static HttpResponseMessage ArchiveWithTitle(string title, params string[] dates) => new()
    {
        Content = JsonContent.Create(new
        {
            images = dates.Select(date => new
            {
                startdate = date,
                fullstartdate = date + "0800",
                url = ImageUrl,
                urlbase = "/th?id=OHR.Fixture",
                title,
                copyright = "A snowy field (© Example Photographer)",
                copyrightlink = "/search?q=winter",
                quiz = "https://example.com/search?q=quiz",
                futurefield = 42
            })
        })
    };

    private static byte[] CreateJpeg(byte shade = 0)
    {
        var pixels = new byte[8 * 8 * 3];
        Array.Fill(pixels, shade);
        var source = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgr24, null, pixels, 8 * 3);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class TestClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false)
        {
            BaseAddress = BingDownloaderService.BaseAddress
        };
    }
}
