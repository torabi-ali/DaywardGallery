using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security;
using System.Security.Cryptography;
using DaywardGallery.Data.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Windows.Graphics.Imaging;

namespace DaywardGallery.Services.Wallpapers;

/// <summary>
/// Connects Bing requests to the local photo index, check history, and scheduling preferences.
/// </summary>
internal sealed class BingDownloaderService(IHttpClientFactory clients, string statePath,
    ILogger<BingDownloaderService> logger, TimeProvider clock, Func<string> getMarket, WallpaperLibrary library,
    Func<bool> pauseAutomaticDownloads)
    : IBingDownloaderService
{
    internal const string ClientName = "BingWallpaper";
    internal static readonly Uri BaseAddress = new("https://www.bing.com/");
    private const int ArchivePageSize = 8;
    private const int OldestArchiveOffset = 7;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(12);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(3);

    private readonly SemaphoreSlim _checkLock = new(1);
    private CheckState? _lastCheck;

    public DateTimeOffset? LastSuccessfulCheck => (_lastCheck ??= ReadState())?.LastSuccessfulCheck;

    /// <summary>
    /// Serializes Bing checks and respects the retry interval unless an immediate check is requested.
    /// </summary>
    public async Task<BingDownloadResult> CheckAsync(string folder, bool checkNow, CancellationToken cancellationToken)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        await _checkLock.WaitAsync(cancellationToken);
        try
        {
            var now = clock.GetUtcNow();
            var previous = _lastCheck ??= ReadState();
            var market = getMarket();
            var sameFolder = previous?.Folder == folder;
            var sameMarket = previous?.Market == market;
            var backfillMetadata = !sameFolder || !sameMarket || previous?.MetadataBackfilled != true;
            if (!checkNow && sameFolder && previous is { ArchiveFilled: not null }
                && (!backfillMetadata || previous.Failed && (sameMarket || previous.Market is null))
                && now >= previous.CheckedAt && now - previous.CheckedAt < (previous.Failed ? RetryInterval : CheckInterval))
            {
                logger.LogDebug("Skipped Bing check. Last check: {CheckedAt}, failed: {Failed}.",
                    previous.CheckedAt, previous.Failed);
                return previous.Failed ? BingDownloadResult.Failed : BingDownloadResult.Current;
            }

            var previousDate = previous?.LatestPublicationDate;
            logger.LogInformation("Checking Bing wallpapers for {Market}. Manual check: {CheckNow}.", market, checkNow);
            logger.LogDebug("Previous publication: {PreviousDate}. Backfill metadata: {BackfillMetadata}.",
                previousDate, backfillMetadata);
            var (result, latestDate) = await DownloadAsync(folder, market, previousDate, backfillMetadata, checkNow,
                cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (result.HasFlag(BingDownloadResult.Paused))
            {
                logger.LogDebug("Paused automatic Bing check due to Windows network or power settings.");
                return result;
            }

            var failed = result.HasFlag(BingDownloadResult.Failed);
            _lastCheck = new CheckState(folder, now, failed, ArchiveFilled: previous?.ArchiveFilled == true || !failed,
                LatestPublicationDate: failed ? previousDate : latestDate ?? previousDate, Market: market,
                MetadataBackfilled: !backfillMetadata || !failed,
                LastSuccessfulCheck: failed ? previous?.LastSuccessfulCheck : now);
            try
            {
                await WriteFileAsync(statePath, JsonSerializer.SerializeToUtf8Bytes(_lastCheck), overwrite: true,
                    cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                logger.LogWarning(ex, "Could not save the Bing wallpaper check time. {FailureReason}", ex.Message);
            }

            logger.LogInformation("Bing check finished. Result: {BingResult}, latest publication: {LatestDate}.",
                result, latestDate);
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogDebug("Bing check canceled.");
            throw;
        }
        finally
        {
            _checkLock.Release();
        }
    }

    /// <summary>
    /// Processes archive pages and combines photo, metadata, pause, and failure results.
    /// </summary>
    private async Task<(BingDownloadResult Result, DateOnly? LatestDate)> DownloadAsync(string folder, string market,
        DateOnly? previousDate, bool backfillMetadata, bool manual, CancellationToken cancellationToken)
    {
        using var client = clients.CreateClient(ClientName);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DownloadTimeout);
        var dates = new HashSet<DateOnly>();
        DateOnly? latestDate = null;
        var result = BingDownloadResult.Current;
        if (!await DownloadPageAsync(0))
        {
            // Bing caps the offset at seven, so the two pages overlap by one day.
            if (timeout.IsCancellationRequested)
            {
                result |= BingDownloadResult.Failed;
            }
            else
            {
                await DownloadPageAsync(OldestArchiveOffset);
            }
        }

        if (latestDate is { } latest && market != "en-GB" && !timeout.IsCancellationRequested
            && !result.HasFlag(BingDownloadResult.Paused))
        {
            await FillMissingTitlesAsync(latest);
        }

        return (result, latestDate);

        async Task FillMissingTitlesAsync(DateOnly latestDateInArchive)
        {
            try
            {
                // Include previously verified photos even when the regional check stopped at the latest date.
                var daysAvailable = Math.Min(latestDateInArchive.DayNumber + 1, ArchivePageSize + OldestArchiveOffset);
                var paths = Enumerable.Range(0, daysAvailable)
                    .Select(days => PhotoPath(folder, latestDateInArchive.AddDays(-days))).ToArray();
                var candidates = await library.ReadUntitledCandidatesAsync(paths, timeout.Token);
                var missing = candidates.ToLookup(BingArchiveImage.MissingTitlePhotoId);
                var ids = missing.Select(group => group.Key).OfType<string>().ToHashSet();
                foreach (var offset in new[] { 0, OldestArchiveOffset })
                {
                    if (ids.Count == 0 || ShouldPause())
                    {
                        break;
                    }

                    var archive = await ReadArchiveAsync("en-GB", offset);
                    foreach (var entry in archive?.Images?.Take(ArchivePageSize) ?? [])
                    {
                        if (entry.ValueKind != JsonValueKind.Object || BingArchiveImage.PhotoId(entry) is not { } id
                            || BingArchiveImage.ReadTitle(entry) is not { } title || !ids.Remove(id))
                        {
                            continue;
                        }

                        foreach (var photo in missing[id])
                        {
                            photo.FallbackTitle = title;
                            await library.SaveBingMetadataAsync(photo, timeout.Token);
                            result |= BingDownloadResult.MetadataUpdated;
                        }
                    }
                }
            }
            catch (Exception ex) when (IsDownloadFailure(ex) || ex is DbUpdateException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                logger.LogDebug(ex, "Could not retrieve optional Bing titles. Using regional captions.");
            }
        }

        Task<BingArchive?> ReadArchiveAsync(string region, int offset) =>
            client.GetFromJsonAsync<BingArchive>(
                $"HPImageArchive.aspx?format=js&idx={offset}&n={ArchivePageSize}&mkt={Uri.EscapeDataString(region)}",
                timeout.Token);

        // Records a pause when background requests must stop.
        bool ShouldPause()
        {
            if (manual || !pauseAutomaticDownloads())
            {
                return false;
            }

            result |= BingDownloadResult.Paused;
            return true;
        }

        // Processes one archive page and indicates whether to stop fetching pages.
        async Task<bool> DownloadPageAsync(int offset)
        {
            if (ShouldPause())
            {
                return true;
            }

            try
            {
                logger.LogDebug("Requesting Bing archive page at offset {Offset}.", offset);
                var archive = await ReadArchiveAsync(market, offset);
                if (archive?.Images is not { } images || (offset == 0 && images.Length == 0))
                {
                    throw new InvalidDataException("Bing returned an empty wallpaper list.");
                }

                for (var index = 0; index < Math.Min(ArchivePageSize, images.Length); index++)
                {
                    var newest = offset == 0 && index == 0;
                    var entry = images[index];
                    BingArchiveImage? image = null;
                    var reachedPrevious = false;
                    try
                    {
                        image = entry.Deserialize<BingArchiveImage>();
                        var publishedOn = image?.PublishedOn;
                        reachedPrevious = publishedOn <= previousDate;
                        if (newest)
                        {
                            latestDate = publishedOn;
                        }
                        else if (reachedPrevious && !backfillMetadata)
                        {
                            return true;
                        }

                        var canDownload = newest || !reachedPrevious;
                        var outcome = await DownloadImageAsync(client, folder, market, image, entry, dates, canDownload,
                            ShouldPause, timeout.Token);
                        result |= outcome;
                        if (result.HasFlag(BingDownloadResult.Paused))
                        {
                            return true;
                        }

                        logger.LogTrace("Bing entry {WallpaperDate} at offset {Offset}, index {Index}: {Outcome}.",
                            publishedOn, offset, index, outcome);
                    }
                    catch (HttpRequestException ex) when (!newest
                        && (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                        && !timeout.IsCancellationRequested)
                    {
                        logger.LogDebug("An older Bing wallpaper for {WallpaperDate} is no longer available.",
                            image?.StartDate);
                    }
                    catch (Exception ex) when (IsDownloadFailure(ex) && !timeout.IsCancellationRequested)
                    {
                        logger.LogWarning(ex, "Could not save the Bing wallpaper for {WallpaperDate}. {FailureReason}",
                            image?.StartDate, ex.GetBaseException().Message);
                        result |= BingDownloadResult.Failed;
                    }

                    if (reachedPrevious && !backfillMetadata)
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex) when (IsDownloadFailure(ex))
            {
                cancellationToken.ThrowIfCancellationRequested();
                logger.LogWarning(ex, "Could not get the Bing wallpapers for {WallpaperFolder}. {FailureReason}",
                    folder, ex.GetBaseException().Message);
                result |= BingDownloadResult.Failed;
            }

            return false;
        }
    }

    private static string PhotoPath(string folder, DateOnly date) =>
        Path.Combine(folder, $"Bing-{date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.jpg");

    /// <summary>
    /// Saves a new wallpaper or updates the credits for a matching local photo.
    /// </summary>
    private async Task<BingDownloadResult> DownloadImageAsync(HttpClient client, string folder, string market,
        BingArchiveImage? image, JsonElement entry, HashSet<DateOnly> dates, bool canDownload,
        Func<bool> shouldPause, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (image is null)
        {
            throw new InvalidDataException("Bing returned a missing wallpaper entry.");
        }

        if (image.CanUseAsWallpaper == false)
        {
            return BingDownloadResult.Current;
        }

        if (image.PublishedOn is not { } publishedOn || GetBingUri(image.Url, "/th") is not { } standard)
        {
            throw new InvalidDataException("Bing returned invalid wallpaper metadata.");
        }

        if (!dates.Add(publishedOn))
        {
            return BingDownloadResult.Current;
        }

        var destination = PhotoPath(folder, publishedOn);
        var existing = new FileInfo(destination);
        byte[]? existingHash = null;
        DateTime modifiedUtc = default;
        if (existing.Exists)
        {
            var metadata = await library.ReadBingMetadataAsync(destination, cancellationToken);
            if (metadata is not null && metadata.ModifiedUtc == existing.LastWriteTimeUtc
                && metadata.FileLength == existing.Length)
            {
                return BingDownloadResult.Current;
            }

            // The same calendar date can refer to a different photo in another Bing market.
            using var file = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            modifiedUtc = File.GetLastWriteTimeUtc(file.SafeFileHandle);
            existingHash = await SHA256.HashDataAsync(file, cancellationToken);
        }
        else if (!canDownload)
        {
            return BingDownloadResult.Current;
        }

        var download = await DownloadPhotoAsync(client, standard, image.UrlBase, existingHash, shouldPause,
            cancellationToken);
        if (download is not { } photo)
        {
            return BingDownloadResult.Current;
        }

        if (existingHash is null)
        {
            try
            {
                var publishedAt = publishedOn.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
                modifiedUtc = await WriteFileAsync(destination, photo.Bytes, overwrite: false, cancellationToken,
                    publishedAt);
                logger.LogDebug("Saved Bing wallpaper for {WallpaperDate} ({ByteCount} bytes).",
                    publishedOn, photo.Bytes.Length);
            }
            catch (IOException) when (File.Exists(destination))
            {
                // Another app instance can save to the same folder.
                return BingDownloadResult.Current;
            }
        }

        var result = existingHash is null ? BingDownloadResult.Downloaded : BingDownloadResult.MetadataUpdated;
        try
        {
            await library.SaveBingMetadataAsync(new BingPhotoMetadata
            {
                Path = destination,
                ModifiedUtc = modifiedUtc,
                FileLength = photo.Bytes.LongLength,
                Market = market,
                ImageUrl = photo.Url.AbsoluteUri,
                ArchiveEntry = entry.GetRawText()
            }, cancellationToken);
        }
        catch (Exception ex) when (ex is DbUpdateException or SqliteException)
        {
            logger.LogWarning(ex, "Could not save Bing photo details for {WallpaperPath}. {FailureReason}",
                destination, ex.GetBaseException().Message);
            return result | BingDownloadResult.Failed;
        }

        return result;
    }

    /// <summary>
    /// Identifies errors that can be reported as a failed download.
    /// </summary>
    private static bool IsDownloadFailure(Exception ex) => ex is HttpRequestException or IOException
        or InvalidDataException or UnauthorizedAccessException or SecurityException or JsonException
        or OperationCanceledException or SqliteException;

    /// <summary>
    /// Tries the UHD photo first and falls back to the standard JPEG when needed.
    /// </summary>
    private async Task<(byte[] Bytes, Uri Url)?> DownloadPhotoAsync(HttpClient client, Uri standard, string? urlBase,
        byte[]? existingHash, Func<bool> shouldPause, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(urlBase) && GetBingUri(urlBase + "_UHD.jpg", "/th") is { } uhd)
        {
            if (shouldPause())
            {
                return null;
            }

            try
            {
                var bytes = await GetJpegAsync(client, uhd, cancellationToken);
                if (MatchesExisting(bytes))
                {
                    return (bytes, uhd);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException
                || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                logger.LogDebug(ex, "Could not use the UHD Bing wallpaper. Trying the standard image.");
            }
        }

        if (shouldPause())
        {
            return null;
        }

        var standardBytes = await GetJpegAsync(client, standard, cancellationToken);
        return MatchesExisting(standardBytes) ? (standardBytes, standard) : null;

        // Checks the downloaded bytes against the existing photo's hash when available.
        bool MatchesExisting(byte[] bytes) => existingHash is null
            || SHA256.HashData(bytes).AsSpan().SequenceEqual(existingHash);
    }

    /// <summary>
    /// Downloads the image and checks that the response contains JPEG data.
    /// </summary>
    private static async Task<byte[]> GetJpegAsync(HttpClient client, Uri uri, CancellationToken cancellationToken)
    {
        var bytes = await client.GetByteArrayAsync(uri, cancellationToken);
        using var stream = new MemoryStream(bytes, writable: false);
        try
        {
            using var input = stream.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.JpegDecoderId, input)
                .AsTask(cancellationToken);
            // A readable header alone does not guarantee that the image can be decoded.
            using var bitmap = await decoder.GetSoftwareBitmapAsync().AsTask(cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException
            or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            throw new InvalidDataException("Bing returned an unreadable JPEG.", ex);
        }

        return bytes;
    }

    /// <summary>
    /// Accepts only Bing URLs that match the expected endpoint.
    /// </summary>
    internal static Uri? GetBingUri(string? path, string expectedPath) =>
        Uri.TryCreate(BaseAddress, path, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort
        && uri.Host == BaseAddress.Host && uri.UserInfo.Length == 0 && uri.AbsolutePath == expectedPath ? uri : null;

    /// <summary>
    /// Restores check history and fills missing success times from older state files.
    /// </summary>
    private CheckState? ReadState()
    {
        try
        {
            var state = JsonSerializer.Deserialize<CheckState>(File.ReadAllText(statePath));
            // Older files only recorded the latest attempt.
            return state is { Failed: false, LastSuccessfulCheck: null }
                ? state with { LastSuccessfulCheck = state.CheckedAt }
                : state;
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or JsonException)
        {
            logger.LogWarning(ex, "Could not read the previous Bing wallpaper check time. {FailureReason}", ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Publishes a completed temporary file and returns its modification time in UTC.
    /// </summary>
    private static async Task<DateTime> WriteFileAsync(string path, byte[] content, bool overwrite,
        CancellationToken cancellationToken, DateTime? lastWriteUtc = null)
    {
        var directory = Path.GetDirectoryName(path) ?? throw new IOException("The destination has no parent folder.");
        var temporaryPath = Path.Combine(directory, Path.GetRandomFileName());
        var file = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096,
            FileOptions.Asynchronous);
        try
        {
            using (file)
            {
                await file.WriteAsync(content, cancellationToken);
            }

            if (lastWriteUtc is { } publishedAt)
            {
                File.SetLastWriteTimeUtc(temporaryPath, publishedAt);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var modifiedUtc = File.GetLastWriteTimeUtc(temporaryPath);
            File.Move(temporaryPath, path, overwrite);
            return modifiedUtc;
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    /// <summary>
    /// Records scheduling and archive progress across application restarts.
    /// </summary>
    private sealed record CheckState(string Folder, DateTimeOffset CheckedAt, bool Failed, bool? ArchiveFilled,
        DateOnly? LatestPublicationDate, string? Market, bool? MetadataBackfilled, DateTimeOffset? LastSuccessfulCheck);

    /// <summary>
    /// Maps the image entries from a Bing archive response.
    /// </summary>
    private sealed record BingArchive(JsonElement[]? Images);
}
