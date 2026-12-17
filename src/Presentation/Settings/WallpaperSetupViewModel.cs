using System.Runtime.InteropServices;
using System.Security;
using DaywardGallery.Presentation.Common;

namespace DaywardGallery.Presentation.Settings;

public class WallpaperSetupViewModel : BaseViewModel
{
    private const string BackgroundSettingsUri = "ms-settings:personalization-background";

    private readonly ISettingService _settingService;
    private readonly ApplicationSettings _savedSettings;
    private readonly ILogger<WallpaperSetupViewModel> _logger;
    private readonly Action<ApplicationSettings> _applyStartup;
    private readonly Action<string> _copyPath;
    private readonly Action<string> _openSettings;
    private readonly Action? _folderChanged;
    private readonly Action<bool>? _updatesChanged;
    private string _wallpaperFolder;
    private bool _startupNeedsRetry;
    private bool _resetPending;

    public string WallpaperFolder
    {
        get => _wallpaperFolder;
        set
        {
            if (_wallpaperFolder == value)
            {
                return;
            }

            _wallpaperFolder = value;
            RaisePropertyChanged(nameof(WallpaperFolder));
            ShowFeedback(folderError: HasFolder() ? null : "Enter a folder path or select Browse.");
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool RunOnStartup { get; set; }

    public bool AutomaticUpdates { get; set; }

    public string? FolderError { get; private set; }

    public string? Status { get; private set; }

    public RelayCommand CopyPathCommand { get; }
    public RelayCommand OpenBackgroundSettingsCommand { get; }
    public RelayCommand ResetCommand { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand CancelCommand { get; }

    internal event Action? CloseRequested;

    internal WallpaperSetupViewModel(ISettingService settingService, ApplicationSettings savedSettings,
        ILogger<WallpaperSetupViewModel> logger, Action<ApplicationSettings> applyStartup, Action<string> copyPath,
        Action<string> openSettings, Action? folderChanged = null, Action<bool>? updatesChanged = null)
    {
        _settingService = settingService;
        _savedSettings = savedSettings;
        _logger = logger;
        _applyStartup = applyStartup;
        _copyPath = copyPath;
        _openSettings = openSettings;
        _folderChanged = folderChanged;
        _updatesChanged = updatesChanged;
        _wallpaperFolder = savedSettings.BasePath;
        RunOnStartup = savedSettings.RunOnStartup;
        AutomaticUpdates = savedSettings.AutomaticUpdates;

        CopyPathCommand = new(CopyPath, HasFolder);
        OpenBackgroundSettingsCommand = new(OpenBackgroundSettings, HasFolder);
        ResetCommand = new(ResetToDefaults);
        SaveCommand = new(Save, HasFolder);
        CancelCommand = new(() => CloseRequested?.Invoke());
    }

    private bool HasFolder() => !string.IsNullOrWhiteSpace(FolderSetting);

    internal string FolderSetting
    {
        get
        {
            if (WallpaperFolder == _savedSettings.BasePath)
            {
                return WallpaperFolder;
            }

            // File Explorer's Copy as path command adds double quotes.
            var path = WallpaperFolder.Trim();
            return path is ['"', .., '"'] ? path[1..^1] : path;
        }
    }

    internal bool HasChanges => _resetPending || FolderSetting != _savedSettings.BasePath
        || RunOnStartup != _savedSettings.RunOnStartup || AutomaticUpdates != _savedSettings.AutomaticUpdates;

    internal void ReportFolderPickerFailure(Exception ex)
    {
        _logger.LogWarning(ex, "Could not open the wallpaper folder picker. {FailureReason}", ex.Message);
        ShowFeedback(folderError: "Could not open the folder picker. Enter the folder path directly.");
    }

    internal void SelectBrowsedFolder(string path)
    {
        if (WallpaperFolder == path)
        {
            ShowFeedback();
        }
        else
        {
            WallpaperFolder = path;
        }
    }

    private void ResetToDefaults()
    {
        var defaults = _settingService.GetDefaults();
        _resetPending = true;
        WallpaperFolder = defaults.BasePath;
        RunOnStartup = defaults.RunOnStartup;
        AutomaticUpdates = defaults.AutomaticUpdates;
        RaisePropertyChanged(nameof(RunOnStartup));
        RaisePropertyChanged(nameof(AutomaticUpdates));
        ShowFeedback("Defaults selected. Save to apply them or cancel to keep your settings.");
    }

    private void Save()
    {
        // A disconnected photo drive must not prevent changes to app preferences.
        var folderPath = FolderSetting == _savedSettings.BasePath && Path.IsPathFullyQualified(FolderSetting)
            ? _savedSettings.BasePath : GetFolderPath(create: true);
        if (folderPath is not null && TrySave(folderPath))
        {
            CloseRequested?.Invoke();
        }
    }

    private void CopyPath()
    {
        if (GetFolderPath(create: false) is not { } folderPath)
        {
            return;
        }

        try
        {
            _copyPath(folderPath);
            ShowFeedback("Wallpaper folder path copied.");
        }
        catch (ExternalException ex)
        {
            _logger.LogWarning(ex, "Could not copy the wallpaper folder path. {FailureReason}", ex.Message);
            ShowFeedback("Could not copy the path. Select and copy the path from the wallpaper folder field.");
        }
    }

    private void OpenBackgroundSettings()
    {
        if (GetFolderPath(create: true) is not { } folderPath)
        {
            return;
        }

        var saveChanges = HasChanges || _startupNeedsRetry;
        if (saveChanges && !TrySave(folderPath))
        {
            return;
        }

        try
        {
            _openSettings(BackgroundSettingsUri);
            ShowFeedback(saveChanges ? "Settings saved." : null);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Could not open Windows Background settings. {FailureReason}", ex.Message);
            ShowFeedback((saveChanges ? "Settings saved. " : string.Empty)
                + "Could not open Background settings. "
                + "In Windows Settings, go to Personalization > Background.");
        }
    }

    private string? GetFolderPath(bool create)
    {
        if (!HasFolder())
        {
            ShowFeedback(folderError: "Enter a folder path or select Browse.");
            return null;
        }

        var folderSetting = FolderSetting;
        var path = Environment.ExpandEnvironmentVariables(folderSetting);
        if (!Path.IsPathFullyQualified(path))
        {
            ShowFeedback(folderError: "Enter a full folder path or select Browse.");
            return null;
        }

        try
        {
            path = Path.GetFullPath(path);
            if (File.Exists(path))
            {
                ShowFeedback(folderError: "A file already uses this path. Choose a folder instead.");
                return null;
            }

            if (create)
            {
                Directory.CreateDirectory(path);
            }

            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or SecurityException)
        {
            _logger.LogWarning(ex, "Could not use the wallpaper folder. {FailureReason}", ex.Message);
            ShowFeedback(folderError: "Check the folder path and permissions or choose another folder.");
            return null;
        }
    }

    private bool TrySave(string folderPath)
    {
        if (HasChanges)
        {
            var folderSetting = FolderSetting;
            var settings = (_resetPending ? _settingService.GetDefaults() : _savedSettings) with
            {
                BasePath = folderSetting,
                RunOnStartup = RunOnStartup,
                AutomaticUpdates = AutomaticUpdates
            };
            try
            {
                _settingService.SaveData(settings);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                or ArgumentException or SecurityException)
            {
                _logger.LogError(ex, "Could not save appsettings.json. {FailureReason}",
                    ex.GetBaseException().Message);
                ShowFeedback(ex is JsonException
                    ? "Could not save settings. Check appsettings.json for errors and try again."
                    : "Could not save settings. Check that you can write to appsettings.json and try again.");
                return false;
            }

            var folderChanged = _savedSettings.BasePath != folderPath;
            _logger.LogInformation(
                "Saved settings. Folder changed: {FolderChanged}, startup: {RunOnStartup}, updates: {AutomaticUpdates}.",
                folderChanged, settings.RunOnStartup, settings.AutomaticUpdates);
            _resetPending = false;
            _savedSettings.InitialLoadingImageCount = settings.InitialLoadingImageCount;
            _savedSettings.BasePath = folderPath;
            _savedSettings.RunOnStartup = settings.RunOnStartup;
            if (_savedSettings.AutomaticUpdates != settings.AutomaticUpdates)
            {
                _savedSettings.AutomaticUpdates = settings.AutomaticUpdates;
                _updatesChanged?.Invoke(settings.AutomaticUpdates);
            }
            WallpaperFolder = folderPath;
            if (folderChanged)
            {
                _folderChanged?.Invoke();
            }
        }

        try
        {
            _applyStartup(_savedSettings);
            _logger.LogDebug("Applied the Windows startup choice.");
            _startupNeedsRetry = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            _logger.LogWarning(ex, "Could not apply the Windows startup choice. {FailureReason}", ex.Message);
            _startupNeedsRetry = true;
            ShowFeedback("Settings saved. Windows could not change the sign-in setting. Select Save to try again.");
            return false;
        }
    }

    private void ShowFeedback(string? status = null, string? folderError = null)
    {
        FolderError = folderError;
        Status = status;
        RaisePropertyChanged(nameof(FolderError));
        RaisePropertyChanged(nameof(Status));
    }
}
