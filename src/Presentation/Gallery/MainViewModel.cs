using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using DaywardGallery.Data.Models;
using DaywardGallery.Presentation.Common;
using DaywardGallery.Services.Wallpapers;

namespace DaywardGallery.Presentation.Gallery;

public class MainViewModel : BaseViewModel
{
    private const int MaxFirstPageSize = 100;

    private readonly ApplicationSettings _settings;
    private readonly WallpaperLibrary _library;
    private readonly ILogger<MainViewModel> _logger;
    private readonly Action<Action> _dispatch;
    private readonly IBingDownloaderService? _bingDownloader;
    private readonly ObservableCollection<ImageInfo> _images = [];

    private CancellationTokenSource _refreshCancellation = new();
    private Task _refreshTask;
    private bool _announceRefreshResult;
    private string? _lastRefreshError;
    private bool _refreshSucceeded;
    private string? _loadedFolder;
    private IReadOnlyList<ImageInfo> _allImages = [];
    private int _visibleRows;
    private ImageInfo? _selectedImage;
    private bool _selectedFileExists;
    private bool _restoringSelection;

    public ReadOnlyObservableCollection<ImageInfo> Images { get; }
    public int TotalImageCount => _allImages.Count;
    public RelayCommand SetWallpaperCommand { get; }
    public RelayCommand ShowInFolderCommand { get; }
    public RelayCommand RetryRefreshCommand { get; }
    public RelayCommand ChooseFolderCommand { get; }
    public RelayCommand OpenBingLinkCommand { get; }
    public RelayCommand CopyBingCopyrightCommand { get; }

    public string RefreshStatus { get; private set; } = "Scanning the wallpaper folder…";
    public string? GalleryRefreshStatus => UnavailableFolder is not null && TotalImageCount > 0 ? "Folder unavailable."
        : CanRetryRefresh || !_refreshSucceeded ? RefreshStatus
        : TotalImageCount == 0 ? "No photos in this folder" : null;
    public string? FolderHint
    {
        get
        {
            if (UnavailableFolder is not null)
            {
                return TotalImageCount == 0
                    ? $"Reconnect the folder and retry, or choose another folder.\n{UnavailableFolder}"
                    : UnavailableFolder;
            }

            if (!CanChooseFolder)
            {
                return null;
            }

            var instruction = CanRetryRefresh
                ? "Select Retry to check Bing again, or add JPEG, PNG, or BMP files and refresh."
                : "Add JPEG, PNG, or BMP files here and refresh.";
            return $"{instruction}\n{_loadedFolder}";
        }
    }

    public string? UnavailableFolder { get; private set; }
    public bool CanRetryRefresh { get; private set; }
    public bool CanChooseFolder => UnavailableFolder is not null || _refreshSucceeded && _allImages.Count == 0;
    public string? PhotoStatus { get; private set; }
    public ImageInfo? PreviewPhoto => _selectedFileExists ? SelectedImage : null;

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

            _selectedImage = value;
            UpdateSelection(File.Exists(value?.Path), selectionChanged: true);
        }
    }

    internal event Action? ChooseFolderRequested;

    internal MainViewModel(ApplicationSettings settings, WallpaperLibrary library, ILogger<MainViewModel> logger,
        Action<Action> dispatch, Action<string> setWallpaper, Func<string, Task>? showInFolder = null,
        IBingDownloaderService? bingDownloader = null, Action<string>? copyText = null)
    {
        _settings = settings;
        _library = library;
        _logger = logger;
        _dispatch = dispatch;
        _bingDownloader = bingDownloader;

        Images = new ReadOnlyObservableCollection<ImageInfo>(_images);
        SetWallpaperCommand = new(async () => await RunFileActionAsync(path =>
        {
            setWallpaper(path);
            _logger.LogInformation("Set the desktop wallpaper.");
            return Task.CompletedTask;
        }, "Could not set the wallpaper. Try another photo.", "Wallpaper set."), () => _selectedFileExists);
        showInFolder ??= path => Task.Run(() => NativeMethods.ShowInFolder(path));
        ShowInFolderCommand = new(async () => await RunFileActionAsync(showInFolder,
            "Could not show the photo in File Explorer. Try again."), () => _selectedFileExists);
        RetryRefreshCommand = new(async () => await RefreshAsync(announceResult: true),
            () => CanRetryRefresh);
        ChooseFolderCommand = new(() => ChooseFolderRequested?.Invoke(), () => CanChooseFolder);
        OpenBingLinkCommand = new(parameter =>
        {
            if (parameter is Uri uri)
            {
                RunBingAction(() =>
                {
                    using var browser = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                }, "Could not open the Bing link. Check your default browser and try again.");
            }
        }, parameter => parameter is Uri);
        copyText ??= Clipboard.SetText;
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

    // The WPF dispatcher owns the task reference and the gallery state.
    internal Task ScheduledRefreshAsync(bool energySaverEnabled) =>
        energySaverEnabled ? Task.CompletedTask : RefreshAsync();

    internal Task RefreshAsync(bool announceResult = false)
    {
        if (_refreshCancellation.IsCancellationRequested)
        {
            return _refreshTask;
        }

        _announceRefreshResult |= announceResult;
        if (announceResult)
        {
            _logger.LogInformation("Requested a gallery refresh. Already running: {Refreshing}.",
                !_refreshTask.IsCompleted);
        }
        if (_refreshTask.IsCompleted)
        {
            _refreshTask = RunRefreshAsync(_refreshCancellation.Token);
        }

        return _refreshTask;
    }

    internal Task StopRefreshAsync()
    {
        _refreshCancellation.Cancel();
        return _refreshTask;
    }

    internal Task ResumeRefreshAsync()
    {
        _refreshCancellation.Dispose();
        _refreshCancellation = new CancellationTokenSource();
        return RefreshAsync();
    }

    internal void CheckSelectedFile()
    {
        var exists = File.Exists(SelectedImage?.Path);
        if (exists != _selectedFileExists)
        {
            UpdateSelection(exists, selectionChanged: false);
        }
    }

    private void UpdateSelection(bool exists, bool selectionChanged)
    {
        _selectedFileExists = exists;
        if (selectionChanged)
        {
            RaisePropertyChanged(nameof(SelectedImage));
        }
        RaisePropertyChanged(nameof(PreviewPhoto));
        UpdatePhotoStatus(GetMissingFileStatus(), announce: !exists);
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task RunRefreshAsync(CancellationToken cancellationToken, bool initialize = false)
    {
        IsRefreshing = true;
        RaisePropertyChanged(nameof(IsRefreshing));
        try
        {
            if (initialize)
            {
                await LoadCacheAsync(cancellationToken);
            }
            await RefreshCoreAsync(cancellationToken);
        }
        finally
        {
            IsRefreshing = false;
            RaisePropertyChanged(nameof(IsRefreshing));
        }
    }

    private async Task LoadCacheAsync(CancellationToken cancellationToken)
    {
        var folder = _settings.BasePath;
        _logger.LogInformation("Loading the wallpaper gallery.");
        if (Path.IsPathFullyQualified(folder))
        {
            try
            {
                var cached = await Task.Run(() => _library.ReadCachedAsync(folder, cancellationToken), cancellationToken);
                if (folder == _settings.BasePath && !cancellationToken.IsCancellationRequested)
                {
                    _dispatch(() => ApplyImages(folder, cached));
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

    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var folder = _settings.BasePath;
            var reportRefresh = !_refreshSucceeded || _loadedFolder != folder;
            _logger.LogDebug("Scanning {WallpaperFolder}.", folder);
            _dispatch(() => UpdateRefreshStatus("Scanning the wallpaper folder…"));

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

                if (folder != _settings.BasePath)
                {
                    continue;
                }

                _dispatch(() =>
                {
                    ApplyImages(folder, images);
                    if (_bingDownloader is not null)
                    {
                        UpdateRefreshStatus("Checking Bing for wallpapers…");
                    }
                });
                var checkBingNow = _announceRefreshResult;
                var bingResult = _bingDownloader is null ? BingDownloadResult.Current
                    : await Task.Run(() => _bingDownloader.CheckAsync(folder, checkBingNow, cancellationToken),
                        cancellationToken);

                if (folder != _settings.BasePath)
                {
                    continue;
                }

                if ((bingResult & (BingDownloadResult.Downloaded | BingDownloadResult.MetadataUpdated)) != 0)
                {
                    var updated = await Task.Run(() => _library.RefreshAsync(folder, cancellationToken), cancellationToken);
                    if (folder != _settings.BasePath)
                    {
                        continue;
                    }

                    _dispatch(() => ApplyImages(folder, updated));
                }

                var bingFailed = bingResult.HasFlag(BingDownloadResult.Failed);
                _dispatch(() =>
                {
                    var level = reportRefresh || _announceRefreshResult ? LogLevel.Information : LogLevel.Debug;
                    _logger.Log(level, "Gallery refreshed with {PhotoCount} photos. Bing retry needed: {CanRetry}.",
                        TotalImageCount, bingFailed);
                    FinishRefresh(bingFailed ? GetBingFailureStatus(bingResult)
                        : bingResult.HasFlag(BingDownloadResult.Paused) ? "Bing paused by Windows network or power settings."
                        : $"Gallery refreshed at {DateTime.Now:t}", error: bingFailed ? "Bing" : null, succeeded: true,
                        downloaded: bingResult.HasFlag(BingDownloadResult.Downloaded));
                });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _logger.LogDebug("Gallery refresh canceled.");
                _dispatch(() =>
                {
                    _announceRefreshResult = false;
                    UpdateRefreshStatus("Refresh stopped.");
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not refresh the gallery for {WallpaperPath}. {FailureReason}",
                    folder, ex.GetBaseException().Message);
                if (folder != _settings.BasePath)
                {
                    continue;
                }

                var unavailable = ex is IOException or UnauthorizedAccessException or ArgumentException
                    or NotSupportedException or SecurityException ? folder : null;
                _dispatch(() =>
                {
                    if (_loadedFolder != folder)
                    {
                        ApplyImages(folder, []);
                    }

                    FinishRefresh(unavailable is null ? "Could not refresh wallpapers."
                        : "Wallpaper folder unavailable.", error: unavailable ?? "Gallery", unavailableFolder: unavailable);
                });
            }

            return;
        }
    }

    private void ApplyImages(string folder, List<ImageInfo> images)
    {
        var sameFolder = _loadedFolder == folder;
        var count = _settings.InitialLoadingImageCount > 0
            ? Math.Min(_settings.InitialLoadingImageCount, MaxFirstPageSize)
            : ApplicationSettings.DefaultInitialLoadingImageCount;
        // Keep the list scrollable even if a folder change doesn't raise ScrollChanged.
        count = Math.Max(count, _visibleRows + 1);
        var selection = sameFolder ? SelectedImage?.Path : null;
        if (sameFolder)
        {
            count = Math.Max(count, _images.Count);
            if (selection is not null)
            {
                count = Math.Max(count, images.FindIndex(image => image.Path == selection) + 1);
            }
        }

        _loadedFolder = folder;
        var previousCount = TotalImageCount;
        _allImages = images;
        if (previousCount != TotalImageCount)
        {
            RaisePropertyChanged(nameof(TotalImageCount));
        }

        var visible = images.Take(count).ToList();
        if (!_images.Select(image => (image.Path, image.ModifiedUtc, image.BingDetails))
            .SequenceEqual(visible.Select(image => (image.Path, image.ModifiedUtc, image.BingDetails))))
        {
            var selectedIndex = sameFolder && SelectedImage is { } current ? _images.IndexOf(current) : 0;
            var retained = visible.FirstOrDefault(image => image.Path == selection);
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
    }

    internal void UpdateViewport(int firstRow, int visibleRows)
    {
        _visibleRows = visibleRows;
        if (firstRow + visibleRows + 1 < _images.Count || _images.Count == TotalImageCount)
        {
            return;
        }

        foreach (var image in _allImages.Skip(_images.Count).Take(ApplicationSettings.DefaultInitialLoadingImageCount))
        {
            _images.Add(image);
        }
    }

    private async Task RunFileActionAsync(Func<string, Task> action, string failureMessage,
        string? successMessage = null)
    {
        CheckSelectedFile();
        if (SelectedImage is not { } image || !_selectedFileExists)
        {
            return;
        }

        try
        {
            await action(image.Path);
            if (SelectedImage == image)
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
            if (SelectedImage == image)
            {
                CheckSelectedFile();
                if (_selectedFileExists)
                {
                    UpdatePhotoStatus(failureMessage, announce: true);
                }
            }
        }
    }

    private string? GetMissingFileStatus() => SelectedImage is { } image && !_selectedFileExists
        ? $"Wallpaper file unavailable.\nSelect another photo or refresh.\n{image.Path}"
        : null;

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

    private void FinishRefresh(string status, string? error, string? unavailableFolder = null,
        bool succeeded = false, bool downloaded = false)
    {
        var canRetry = error is not null;
        UpdateRefreshStatus(status, canRetry, unavailableFolder, succeeded);
        var manual = _announceRefreshResult;
        _announceRefreshResult = false;
        var newError = error is not null && error != _lastRefreshError;
        _lastRefreshError = error;
        if (!manual && !downloaded && !newError)
        {
            return;
        }

        var message = unavailableFolder is not null ? "Wallpaper folder unavailable. Choose a folder in Settings."
            : downloaded && !canRetry ? "Downloaded new Bing wallpapers."
            : succeeded && !canRetry && TotalImageCount == 0 ? "No photos in this folder."
            : status;
        if (manual && GalleryRefreshStatus is null)
        {
            NotificationRequested?.Invoke(message);
            return;
        }

        if (manual)
        {
            AnnounceFeedback?.Invoke(GalleryFeedback.Refresh);
        }
        BackgroundRefreshNotification?.Invoke(message, canRetry);
    }

    private void UpdateRefreshStatus(string status, bool canRetry = false, string? unavailableFolder = null,
        bool succeeded = false)
    {
        _refreshSucceeded = succeeded;
        RefreshStatus = status;
        CanRetryRefresh = canRetry;
        UnavailableFolder = unavailableFolder;
        RaisePropertyChanged(nameof(RefreshStatus));
        RaisePropertyChanged(nameof(GalleryRefreshStatus));
        RaisePropertyChanged(nameof(FolderHint));
        RaisePropertyChanged(nameof(CanRetryRefresh));
        RaisePropertyChanged(nameof(CanChooseFolder));
        RaisePropertyChanged(nameof(UnavailableFolder));
        CommandManager.InvalidateRequerySuggested();
    }

    private void UpdatePhotoStatus(string? status, bool announce = false)
    {
        PhotoStatus = status;
        RaisePropertyChanged(nameof(PhotoStatus));
        if (announce && status is not null)
        {
            AnnounceFeedback?.Invoke(GalleryFeedback.Photo);
        }
    }
}
