using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using DaywardGallery.Data.Models;
using DaywardGallery.Presentation.Common;
using DaywardGallery.Services.Wallpapers;

namespace DaywardGallery.Presentation.Gallery;

/// <summary>
/// Maintains the gallery selection, filtered results, and refresh state for the view.
/// Folder scans and Bing checks share one refresh at a time.
/// </summary>
public class MainViewModel : BaseViewModel
{
    private enum RefreshMode { Automatic, FolderOnly, CheckBing }

    private const int MaxFirstPageSize = 100;
    private const string DownloadedMessage = "Downloaded new Bing wallpapers.";

    private readonly ApplicationSettings _settings;
    private readonly WallpaperLibrary _library;
    private readonly ILogger<MainViewModel> _logger;
    private readonly IBingDownloaderService? _bingDownloader;
    private readonly ObservableCollection<ImageInfo> _images = [];

    private CancellationTokenSource _refreshCancellation = new();
    private Task _refreshTask;
    private bool _announceRefreshResult;
    private string? _lastRefreshError;
    private bool _bingFailureReported;
    private DateTimeOffset? _lastScan;
    private DateTimeOffset? _lastBingSuccess;
    private bool _refreshSucceeded;
    private string? _loadedFolder;
    private List<ImageInfo> _allImages = [];
    private List<ImageInfo> _results = [];
    private string _searchText = "";
    private PhotoSource _selectedSource;
    private string? _selectionBeforeSearch;
    private int _visibleRows;
    private ImageInfo? _selectedImage;
    private int _selectionVersion;
    private Task _filePoll = Task.CompletedTask;
    private bool _selectedFileExists;
    private bool _previewReady;
    private bool _restoringSelection;

    public ReadOnlyObservableCollection<ImageInfo> Images { get; }
    public int TotalImageCount => _allImages.Count;
    public int ResultCount => _results.Count;
    public DateTime Today { get; private set; } = DateTime.Today;

    /// <summary>
    /// Refreshes relative photo date labels when the calendar day changes.
    /// </summary>
    internal void UpdateToday(DateTime today)
    {
        if (Today != today)
        {
            Today = today;
            RaisePropertyChanged(nameof(Today));
        }
    }

    public enum PhotoSource { All, Bing, Local }
    public IReadOnlyList<PhotoSource> PhotoSources { get; } = Enum.GetValues<PhotoSource>();

    public PhotoSource SelectedSource
    {
        get => _selectedSource;
        set
        {
            if (_selectedSource == value)
            {
                return;
            }

            _selectedSource = value;
            RaisePropertyChanged(nameof(SelectedSource));
            ApplyFilters(SelectedImage?.Path, keepPage: false);
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (_searchText == value)
            {
                return;
            }

            if (_searchText.Length == 0)
            {
                _selectionBeforeSearch = SelectedImage?.Path;
            }
            _searchText = value;
            RaisePropertyChanged(nameof(SearchText));
            var selection = SelectedImage?.Path;
            if (value.Length == 0)
            {
                if (_allImages.Exists(image => image.Path == _selectionBeforeSearch && MatchesSource(image)))
                {
                    selection = _selectionBeforeSearch;
                }
                _selectionBeforeSearch = null;
            }
            ApplyFilters(selection, keepPage: false);
        }
    }
    public RelayCommand SetWallpaperCommand { get; }
    public RelayCommand ShowInFolderCommand { get; }
    public bool AutomaticBingDownloads => _settings.AutomaticBingDownloads;
    public RelayCommand RetryRefreshCommand { get; }
    public RelayCommand ChooseFolderCommand { get; }
    public RelayCommand OpenBingLinkCommand { get; }
    public RelayCommand CopyBingCopyrightCommand { get; }

    public string RefreshHistory =>
        (_lastScan is { } scan ? $"Folder scanned {scan.LocalDateTime:g}" : "Folder not scanned yet") +
        Environment.NewLine +
        (_lastBingSuccess is { } check ? $"Last successful Bing check {check.LocalDateTime:g}"
            : "No successful Bing check recorded");

    public string RefreshStatus { get; private set; } = "Scanning the wallpaper folder…";
    public string? GalleryRefreshStatus => UnavailableFolder is not null && TotalImageCount > 0 ? "Folder unavailable."
        : CanRetryRefresh || IsBingPaused || !_refreshSucceeded ? RefreshStatus
        : TotalImageCount == 0 ? "No photos in this folder" : null;
    public string? FolderHint
    {
        get
        {
            if (UnavailableFolder is not null)
            {
                return TotalImageCount == 0
                    ? $"Reconnect the folder and select {RetryLabel}, or choose another folder.\n{UnavailableFolder}"
                    : UnavailableFolder;
            }

            if (!CanChooseFolder)
            {
                return null;
            }

            var instruction = !CanRetryRefresh ? "Add photos and refresh."
                : RetryMode == RefreshMode.CheckBing ? $"Select {RetryLabel}, or add photos and refresh."
                : $"Add photos and select {RetryLabel}. Select Refresh to check Bing once.";
            return "The gallery shows only JPEG, PNG, or BMP files directly in this folder. " +
                $"Changing folders leaves existing photos in place. {instruction}\n{_loadedFolder}";
        }
    }

    public string? UnavailableFolder { get; private set; }
    public bool CanRetryRefresh { get; private set; }
    private RefreshMode RetryMode => _lastRefreshError == "Bing" && AutomaticBingDownloads
        ? RefreshMode.CheckBing : RefreshMode.FolderOnly;
    public string RetryLabel => RetryMode == RefreshMode.CheckBing ? "Retry Bing" : "Retry folder scan";
    public bool IsBingPaused { get; private set; }
    public bool CanChooseFolder => UnavailableFolder is not null || _refreshSucceeded && _allImages.Count == 0;
    public string? PhotoStatus { get; private set; }
    public ImageInfo? PreviewPhoto => _selectedFileExists ? SelectedImage : null;

    internal Task FileAction { get; private set; } = Task.CompletedTask;
    internal Func<string, bool> FileExists { get; set; } = File.Exists;

    public Task Initialization { get; }
    public bool IsRefreshing { get; private set; }

    internal event Action<GalleryFeedback>? AnnounceFeedback;
    internal event Action<string>? NotificationRequested;
    internal event Action<string, bool>? BackgroundRefreshNotification;

    public ImageInfo? SelectedImage
    {
        get => _selectedImage;
        set
        {
            if (_selectedImage == value || _restoringSelection)
            {
                return;
            }

            if (_selectedImage?.Path != value?.Path || _selectedImage?.ModifiedUtc != value?.ModifiedUtc)
            {
                _previewReady = false;
            }
            _selectedImage = value;
            _selectionVersion++;
            // Start the background preview immediately. A failed decode and the timer verify availability.
            UpdateSelection(value is not null, selectionChanged: true);
        }
    }

    internal event Action? ChooseFolderRequested;
    internal Func<bool> AllowManualBingCheck { get; set; } = () => false;

    /// <summary>
    /// Connects the photo library and download service to gallery actions.
    /// </summary>
    internal MainViewModel(ApplicationSettings settings, WallpaperLibrary library, ILogger<MainViewModel> logger,
        Action<string, NativeMethods.WallpaperStyle?> setWallpaper,
        Func<string, Task>? showInFolder = null,
        IBingDownloaderService? bingDownloader = null, Action<string>? copyText = null)
    {
        _settings = settings;
        _library = library;
        _logger = logger;
        _bingDownloader = bingDownloader;

        Images = new ReadOnlyObservableCollection<ImageInfo>(_images);
        SetWallpaperCommand = new(async () =>
        {
            if (_previewReady)
            {
                FileAction = RunFileActionAsync(path =>
                {
                    setWallpaper(path, null);
                    _logger.LogInformation("Set the desktop wallpaper.");
                    return Task.CompletedTask;
                }, "Could not set the wallpaper. Try another photo.", "Wallpaper set.");
                await FileAction;
            }
        }, () => _previewReady);
        showInFolder ??= path => Task.Run(() => NativeMethods.ShowInFolder(path));
        ShowInFolderCommand = new(async () =>
        {
            FileAction = RunFileActionAsync(showInFolder, "Could not show the photo in File Explorer. Try again.");
            await FileAction;
        }, () => _selectedFileExists);
        RetryRefreshCommand = new(async () => await RefreshAsync(RetryMode), () => CanRetryRefresh);
        ChooseFolderCommand = new(() => ChooseFolderRequested?.Invoke(), () => CanChooseFolder);
        OpenBingLinkCommand = new(parameter =>
        {
            if (parameter is Uri uri)
            {
                RunBingAction(() =>
                {
                    WindowsShell.Open(uri.AbsoluteUri);
                }, "Could not open the Bing link. Check your default browser and try again.");
            }
        }, parameter => parameter is Uri);
        copyText ??= System.Windows.Forms.Clipboard.SetText;
        CopyBingCopyrightCommand = new(() =>
        {
            if (SelectedImage?.BingDetails?.Copyright is { } copyright)
            {
                RunBingAction(() =>
                {
                    copyText(copyright);
                    NotificationRequested?.Invoke("Copyright text copied.");
                }, "Could not copy the copyright text. Try again.");
            }
        }, () => SelectedImage?.BingDetails?.Copyright is not null);

        Initialization = _refreshTask = RunRefreshAsync(_refreshCancellation.Token, initialize: true);
    }

    // Await each worker on the UI context before changing bound state or starting another database operation.
    /// <summary>
    /// Skips the scheduled refresh while Windows energy saver is active.
    /// </summary>
    internal Task ScheduledRefreshAsync(bool energySaverEnabled) =>
        energySaverEnabled ? Task.CompletedTask : RefreshAsync();

    /// <summary>
    /// Requests an automatic refresh or an explicit Bing check.
    /// </summary>
    internal Task RefreshAsync(bool manual = false) =>
        RefreshAsync(manual ? RefreshMode.CheckBing : RefreshMode.Automatic);

    /// <summary>
    /// Starts a refresh when allowed and shares any refresh already in progress.
    /// </summary>
    private Task RefreshAsync(RefreshMode mode)
    {
        if (_refreshCancellation.IsCancellationRequested)
        {
            return _refreshTask;
        }

        RaisePropertyChanged(nameof(AutomaticBingDownloads));

        // A request can join a running scan for feedback, but cannot change its Bing permissions.
        var manual = mode != RefreshMode.Automatic;
        _announceRefreshResult |= manual;
        if (manual)
        {
            _logger.LogInformation("Requested a gallery refresh. Already running: {Refreshing}.",
                !_refreshTask.IsCompleted);
        }
        if (_refreshTask.IsCompleted)
        {
            _refreshTask = RunRefreshAsync(_refreshCancellation.Token, mode: mode);
        }

        return _refreshTask;
    }

    /// <summary>
    /// Cancels active refresh work and blocks new scans until resumed.
    /// </summary>
    internal Task StopRefreshAsync()
    {
        InvalidateFileCheck();
        _refreshCancellation.Cancel();
        return _refreshTask;
    }

    /// <summary>
    /// Enables scans again and requests a fresh view of the folder.
    /// </summary>
    internal Task ResumeRefreshAsync()
    {
        _refreshCancellation.Dispose();
        _refreshCancellation = new CancellationTokenSource();
        return RefreshAsync();
    }

    /// <summary>
    /// Updates wallpaper availability only for the current preview.
    /// </summary>
    internal void SetPreviewReady(ImageInfo photo, bool ready)
    {
        if (photo != PreviewPhoto)
        {
            return;
        }

        _previewReady = ready;
        SetWallpaperCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Discards the effect of any outstanding file check.
    /// </summary>
    internal void InvalidateFileCheck() => _selectionVersion++;

    /// <summary>
    /// Polls the selected file without starting overlapping checks.
    /// </summary>
    internal Task CheckSelectedFileAsync()
    {
        if (_filePoll.IsCompleted && FileAction.IsCompleted && SelectedImage is { } image
            && !_refreshCancellation.IsCancellationRequested)
        {
            _filePoll = VerifyFileAsync(image, _selectionVersion);
        }
        return _filePoll;
    }

    /// <summary>
    /// Checks file availability off the UI thread and ignores stale selection results.
    /// </summary>
    private async Task<bool> VerifyFileAsync(ImageInfo image, int version)
    {
        var exists = await Task.Run(() => FileExists(image.Path));
        if (version != _selectionVersion || _refreshCancellation.IsCancellationRequested)
        {
            return false;
        }
        if (exists != _selectedFileExists)
        {
            UpdateSelection(exists, selectionChanged: false);
        }
        return exists;
    }

    /// <summary>
    /// Synchronizes the preview and photo actions with the selection and file availability.
    /// </summary>
    private void UpdateSelection(bool exists, bool selectionChanged)
    {
        _selectedFileExists = exists;
        if (!exists)
        {
            _previewReady = false;
        }
        if (selectionChanged)
        {
            RaisePropertyChanged(nameof(SelectedImage));
        }
        RaisePropertyChanged(nameof(PreviewPhoto));
        UpdatePhotoStatus(GetMissingFileStatus(), announce: !exists);
        SetWallpaperCommand.NotifyCanExecuteChanged();
        ShowInFolderCommand.NotifyCanExecuteChanged();
        CopyBingCopyrightCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Coordinates initial cache loading and refresh work while maintaining the busy state.
    /// </summary>
    private async Task RunRefreshAsync(CancellationToken cancellationToken, bool initialize = false,
        RefreshMode mode = RefreshMode.Automatic)
    {
        IsRefreshing = true;
        RaisePropertyChanged(nameof(IsRefreshing));
        try
        {
            if (initialize)
            {
                await LoadCacheAsync(cancellationToken);
            }
            await RefreshCoreAsync(cancellationToken, mode);
        }
        finally
        {
            IsRefreshing = false;
            RaisePropertyChanged(nameof(IsRefreshing));
        }
    }

    /// <summary>
    /// Shows indexed photos and the last successful Bing check before the scan completes.
    /// </summary>
    private async Task LoadCacheAsync(CancellationToken cancellationToken)
    {
        var folder = _settings.BasePath;
        _logger.LogInformation("Loading the wallpaper gallery.");
        if (Path.IsPathFullyQualified(folder))
        {
            try
            {
                _lastBingSuccess = await Task.Run(() => _bingDownloader?.LastSuccessfulCheck, cancellationToken);
                var cached = await Task.Run(() => _library.ReadCachedAsync(folder, cancellationToken), cancellationToken);
                if (folder == _settings.BasePath && !cancellationToken.IsCancellationRequested)
                {
                    ApplyImages(folder, cached);
                    _logger.LogDebug("Loaded {PhotoCount} cached photos.", cached.Count);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read the cached wallpaper index. {FailureReason}",
                    ex.GetBaseException().Message);
            }
        }
    }

    /// <summary>
    /// Scans the folder and incorporates new photos and credits even when Bing partly fails.
    /// </summary>
    private async Task RefreshCoreAsync(CancellationToken cancellationToken, RefreshMode mode)
    {
        using var activity = new Activity("gallery.refresh").Start();
        var started = Stopwatch.GetTimestamp();
        // A one-time Bing check only applies to the original folder. Local scans stay local.
        var nextMode = mode == RefreshMode.CheckBing ? RefreshMode.Automatic : mode;
        for (; !cancellationToken.IsCancellationRequested; mode = nextMode)
        {
            var folder = _settings.BasePath;
            if (_loadedFolder != folder)
            {
                _lastScan = null;
            }
            var reportRefresh = !_refreshSucceeded || _loadedFolder != folder;
            _logger.LogDebug(new EventId(200, "gallery.scan.started"), "Scanning folder in {Mode} mode.", mode);
            UpdateRefreshStatus("Scanning the wallpaper folder…");

            try
            {
                var images = await Task.Run(async () =>
                {
                    if (!Path.IsPathFullyQualified(folder))
                    {
                        throw new IOException("The wallpaper folder must be a full path.");
                    }

                    Directory.CreateDirectory(folder);
                    return await _library.RefreshAsync(folder, cancellationToken);
                }, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();

                if (folder != _settings.BasePath)
                {
                    continue;
                }

                _lastScan = DateTimeOffset.Now;
                ApplyImages(folder, images);
                var bingResult = BingDownloadResult.Current;
                var manualCheck = mode == RefreshMode.CheckBing && _bingDownloader is not null && AllowManualBingCheck();
                var automaticCheck = mode == RefreshMode.Automatic && AutomaticBingDownloads;
                var bingOutcome = "Skipped";
                if (_bingDownloader is not null && (manualCheck || automaticCheck))
                {
                    UpdateRefreshStatus("Checking Bing for wallpapers…");
                    bingResult = await Task.Run(() => _bingDownloader.CheckAsync(folder, manualCheck, cancellationToken),
                        cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    bingOutcome = bingResult.ToString();
                    if (!bingResult.HasFlag(BingDownloadResult.Paused))
                    {
                        _lastBingSuccess = _bingDownloader.LastSuccessfulCheck;
                        if (!bingResult.HasFlag(BingDownloadResult.Failed))
                        {
                            _bingFailureReported = false;
                        }
                    }
                }

                if (folder != _settings.BasePath)
                {
                    continue;
                }

                if ((bingResult & (BingDownloadResult.Downloaded | BingDownloadResult.MetadataUpdated)) != 0)
                {
                    UpdateRefreshStatus("Scanning the wallpaper folder…");
                    var updated = await Task.Run(() => _library.RefreshAsync(folder, cancellationToken), cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (folder != _settings.BasePath)
                    {
                        continue;
                    }

                    _lastScan = DateTimeOffset.Now;
                    ApplyImages(folder, updated);
                }

                var bingFailed = bingResult.HasFlag(BingDownloadResult.Failed);
                var paused = !bingFailed && bingResult.HasFlag(BingDownloadResult.Paused);
                var level = reportRefresh || _announceRefreshResult ? LogLevel.Information : LogLevel.Debug;
                _logger.Log(level, new EventId(201, "gallery.refresh.completed"),
                    "Gallery refreshed in {ElapsedMs} ms with {PhotoCount} photos. Mode {Mode}, Bing {BingResult}.",
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds, TotalImageCount, mode, bingOutcome);
                FinishRefresh(bingFailed ? GetBingFailureStatus(bingResult)
                    : paused ? "Windows network or power settings paused Bing downloads. " +
                        "Downloads resume on the next scan after restrictions clear."
                    : bingResult.HasFlag(BingDownloadResult.Downloaded) ? DownloadedMessage
                    : manualCheck ? "Bing checked. No new wallpapers."
                    : $"Folder refreshed at {_lastScan:t}", error: bingFailed ? "Bing" : null, succeeded: true,
                    checkedBing: manualCheck,
                    downloaded: bingResult.HasFlag(BingDownloadResult.Downloaded), paused: paused);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _logger.LogDebug(new EventId(202, "gallery.refresh.canceled"),
                    "Gallery refresh canceled after {ElapsedMs} ms.", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                _announceRefreshResult = false;
                UpdateRefreshStatus("Refresh stopped.");
            }
            catch (Exception ex)
            {
                _logger.LogError(new EventId(203, "gallery.refresh.failed"), ex,
                    "Gallery refresh failed in {Mode} mode after {ElapsedMs} ms.", mode,
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                if (folder != _settings.BasePath)
                {
                    continue;
                }

                var unavailable = ex is IOException or UnauthorizedAccessException or ArgumentException
                    or NotSupportedException or SecurityException ? folder : null;
                if (_loadedFolder != folder)
                {
                    ApplyImages(folder, []);
                }

                FinishRefresh(unavailable is null ? "Could not refresh wallpapers."
                    : "Wallpaper folder unavailable.", error: unavailable ?? "Gallery", unavailableFolder: unavailable);
            }

            return;
        }
    }

    /// <summary>
    /// Replaces the folder contents and reapplies filters while retaining a valid selection.
    /// </summary>
    private void ApplyImages(string folder, List<ImageInfo> images)
    {
        var sameFolder = _loadedFolder == folder;
        if (!sameFolder)
        {
            _bingFailureReported = false;
            _lastRefreshError = null;
        }
        _loadedFolder = folder;
        var previousCount = TotalImageCount;
        _allImages = images;
        if (previousCount != TotalImageCount)
        {
            RaisePropertyChanged(nameof(TotalImageCount));
        }
        if (!sameFolder || images.Count == 0)
        {
            _selectionBeforeSearch = null;
            _searchText = "";
            _selectedSource = PhotoSource.All;
            RaisePropertyChanged(nameof(SearchText));
            RaisePropertyChanged(nameof(SelectedSource));
        }
        ApplyFilters(sameFolder ? SelectedImage?.Path : null, keepPage: sameFolder);
    }

    /// <summary>
    /// Checks whether a photo belongs to the selected source filter.
    /// </summary>
    private bool MatchesSource(ImageInfo image) => SelectedSource switch
    {
        PhotoSource.Bing => image.BingDetails is not null,
        PhotoSource.Local => image.BingDetails is null,
        _ => true
    };

    /// <summary>
    /// Filters the full library and restores the visible page and selection when possible.
    /// </summary>
    private void ApplyFilters(string? selection, bool keepPage)
    {
        var previousCount = ResultCount;
        _results = SelectedSource == PhotoSource.All && SearchText.Length == 0
            ? _allImages
            : _allImages.FindAll(image => MatchesSource(image) &&
                (SearchText.Length == 0 || image.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                 image.BingDetails?.Title?.Contains(SearchText, StringComparison.OrdinalIgnoreCase) == true));
        if (previousCount != ResultCount)
        {
            RaisePropertyChanged(nameof(ResultCount));
        }

        var count = _settings.InitialLoadingImageCount > 0
            ? Math.Min(_settings.InitialLoadingImageCount, MaxFirstPageSize)
            : ApplicationSettings.DefaultInitialLoadingImageCount;
        // Keep the list scrollable even if a folder change doesn't raise ScrollChanged.
        count = Math.Max(count, _visibleRows + 1);
        if (keepPage)
        {
            count = Math.Max(count, _images.Count);
        }
        if (selection is not null)
        {
            count = Math.Max(count, _results.FindIndex(image => image.Path == selection) + 1);
        }

        var visible = _results.Take(count).ToList();
        if (!_images.Select(image => (image.Path, image.ModifiedUtc, image.BingDetails))
            .SequenceEqual(visible.Select(image => (image.Path, image.ModifiedUtc, image.BingDetails))))
        {
            var selectedIndex = keepPage && SelectedImage is not null ? _images.IndexOf(SelectedImage) : 0;
            var retained = visible.FirstOrDefault(image => image.Path == selection);
            // Filters preserve library order. Keep shared rows and their decoded thumbnails in place.
            if (retained is not null && retained == SelectedImage)
            {
                var matching = visible.ToHashSet();
                for (var i = _images.Count - 1; i >= 0; i--)
                {
                    if (!matching.Contains(_images[i]))
                    {
                        _images.RemoveAt(i);
                    }
                }
                for (var i = 0; i < visible.Count; i++)
                {
                    if (i >= _images.Count || _images[i] != visible[i])
                    {
                        _images.Insert(i, visible[i]);
                    }
                }
                return;
            }

            // Clearing the bound list temporarily sets SelectedItem to null, even for a retained photo.
            _restoringSelection = retained is not null;
            try
            {
                _images.Clear();
                foreach (var image in visible)
                {
                    _images.Add(image);
                }
            }
            finally
            {
                _restoringSelection = false;
            }

            // If a file disappeared, stay at the same row or move to the new last row.
            SelectedImage = retained ?? _images.ElementAtOrDefault(selectedIndex) ?? _images.LastOrDefault();
        }
        else if (selection != SelectedImage?.Path && selection is not null)
        {
            SelectedImage = _images.FirstOrDefault(image => image.Path == selection) ?? SelectedImage;
        }
    }

    /// <summary>
    /// Requests more results as the visible rows approach the end of the list.
    /// </summary>
    internal void UpdateViewport(int firstRow, int visibleRows)
    {
        _visibleRows = visibleRows;
        if (firstRow + visibleRows + 1 < _images.Count || _images.Count == ResultCount)
        {
            return;
        }

        AppendPage();
    }

    /// <summary>
    /// Adds the next batch of matching photos to the bound collection.
    /// </summary>
    private void AppendPage()
    {
        foreach (var image in _results.Skip(_images.Count).Take(ApplicationSettings.DefaultInitialLoadingImageCount))
        {
            _images.Add(image);
        }
    }

    /// <summary>
    /// Verifies the selected file before acting and reports failures in the gallery.
    /// </summary>
    private async Task RunFileActionAsync(Func<string, Task> action, string failureMessage,
        string? successMessage = null)
    {
        // An older poll must not overwrite the result of this fresh check.
        var version = ++_selectionVersion;
        if (SelectedImage is not { } image || !await VerifyFileAsync(image, version))
        {
            return;
        }

        try
        {
            await action(image.Path);
            if (version == _selectionVersion)
            {
                UpdatePhotoStatus(GetMissingFileStatus());
                if (successMessage is not null)
                {
                    NotificationRequested?.Invoke(successMessage);
                }
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException
            or SecurityException or ArgumentException or NotSupportedException or COMException)
        {
            _logger.LogWarning(ex, "{WallpaperActionFailure} {WallpaperPath}. {FailureReason}",
                failureMessage, image.Path, ex.Message);
            if (version == _selectionVersion && await VerifyFileAsync(image, version))
            {
                UpdatePhotoStatus(failureMessage, announce: true);
            }
        }
    }

    /// <summary>
    /// Returns a warning when the selected photo is no longer available.
    /// </summary>
    private string? GetMissingFileStatus() => SelectedImage is { } image && !_selectedFileExists
        ? $"Wallpaper file unavailable.\nSelect another photo or refresh.\n{image.Path}"
        : null;

    /// <summary>
    /// Runs a Bing link or credit action and reports any failure to the user.
    /// </summary>
    private void RunBingAction(Action action, string failureMessage)
    {
        try
        {
            action();
            UpdatePhotoStatus(GetMissingFileStatus());
        }
        catch (Exception ex) when (ex is InvalidOperationException or ExternalException)
        {
            _logger.LogWarning(ex, "{BingActionFailure} {FailureReason}", failureMessage, ex.Message);
            UpdatePhotoStatus(failureMessage, announce: true);
        }
    }

    /// <summary>
    /// Describes a failed Bing check while acknowledging any photos or credits received.
    /// </summary>
    private static string GetBingFailureStatus(BingDownloadResult result)
    {
        if (result.HasFlag(BingDownloadResult.Downloaded))
        {
            return "Downloaded new Bing wallpapers. Some updates failed.";
        }

        return result.HasFlag(BingDownloadResult.MetadataUpdated)
            ? "Updated Bing photo details. Some updates failed."
            : "Could not update Bing wallpapers.";
    }

    /// <summary>
    /// Publishes the refresh outcome and decides whether to notify the user.
    /// </summary>
    private void FinishRefresh(string status, string? error, string? unavailableFolder = null,
        bool succeeded = false, bool downloaded = false, bool paused = false, bool checkedBing = false)
    {
        var canRetry = error is not null;
        var manual = _announceRefreshResult;
        _announceRefreshResult = false;
        // Local scans and pauses change the retry action without resolving a Bing failure.
        var newError = error == "Bing" ? !_bingFailureReported : canRetry && error != _lastRefreshError;
        if (error == "Bing")
        {
            _bingFailureReported = true;
        }
        _lastRefreshError = error;
        var previousStatus = GalleryRefreshStatus;
        UpdateRefreshStatus(status, canRetry, unavailableFolder, succeeded, paused);
        if (!manual && !downloaded && !newError)
        {
            return;
        }

        var message = unavailableFolder is not null ? "Wallpaper folder unavailable. Choose a folder in Settings."
            : downloaded && !canRetry ? DownloadedMessage
            : succeeded && !checkedBing && !canRetry && !paused && TotalImageCount == 0 ? "No photos in this folder."
            : status;
        if (manual && (GalleryRefreshStatus is null || checkedBing && !canRetry))
        {
            NotificationRequested?.Invoke(message);
            return;
        }

        // The view already announces changed text through its live region.
        if (manual && previousStatus == GalleryRefreshStatus && previousStatus is not null)
        {
            AnnounceFeedback?.Invoke(GalleryFeedback.Refresh);
        }
        BackgroundRefreshNotification?.Invoke(message, canRetry);
    }

    /// <summary>
    /// Updates refresh feedback and the available recovery actions.
    /// </summary>
    private void UpdateRefreshStatus(string status, bool canRetry = false, string? unavailableFolder = null,
        bool succeeded = false, bool paused = false)
    {
        _refreshSucceeded = succeeded;
        RefreshStatus = status;
        CanRetryRefresh = canRetry;
        IsBingPaused = paused;
        UnavailableFolder = unavailableFolder;
        RaisePropertyChanged(nameof(RefreshHistory));
        RaisePropertyChanged(nameof(RefreshStatus));
        RaisePropertyChanged(nameof(GalleryRefreshStatus));
        RaisePropertyChanged(nameof(FolderHint));
        RaisePropertyChanged(nameof(CanRetryRefresh));
        RaisePropertyChanged(nameof(RetryLabel));
        RaisePropertyChanged(nameof(IsBingPaused));
        RaisePropertyChanged(nameof(CanChooseFolder));
        RaisePropertyChanged(nameof(UnavailableFolder));
        RetryRefreshCommand.NotifyCanExecuteChanged();
        ChooseFolderCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Updates the selected photo's status and optionally requests a screen reader announcement.
    /// </summary>
    private void UpdatePhotoStatus(string? status, bool announce = false)
    {
        var repeated = PhotoStatus == status;
        PhotoStatus = status;
        RaisePropertyChanged(nameof(PhotoStatus));
        if (announce && repeated && status is not null)
        {
            AnnounceFeedback?.Invoke(GalleryFeedback.Photo);
        }
    }
}
