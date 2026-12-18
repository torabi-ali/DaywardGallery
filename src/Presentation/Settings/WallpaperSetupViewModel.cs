using System.Runtime.InteropServices;
using System.Security;
using DaywardGallery.Presentation.Common;

namespace DaywardGallery.Presentation.Settings;

public class WallpaperSetupViewModel : BaseViewModel
{
    private const string BackgroundSettingsUri = "ms-settings:personalization-background";
    private const string StartupRetryMessage = "Windows could not change the sign-in setting. Select Save to try again.";
    private const string ResetMessage = "Select Save to apply the default folder, sign-in choice, automatic Bing "
        + "downloads and automatic updates. Cancel keeps your saved settings.";

    private readonly ISettingService _settingService;
    private readonly ApplicationSettings _savedSettings;
    private readonly ApplicationSettings _defaults;
    private readonly ILogger<WallpaperSetupViewModel> _logger;
    private readonly Action<ApplicationSettings> _applyStartup;
    private readonly Action<string> _copyPath;
    private readonly Action<string> _openShellTarget;
    private readonly Action? _gallerySettingsChanged;
    private readonly Action<bool>? _updatesChanged;
    private string _wallpaperFolder;
    private bool _startupNeedsRetry;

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
            RaisePropertyChanged(nameof(FullFolderPath));
            ShowFeedback(folderError: HasFolder() ? null : "Enter a folder path or select Browse.");
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool RunOnStartup
    {
        get;
        set => SetPreference(ref field, value, nameof(RunOnStartup));
    }

    public bool AutomaticUpdates
    {
        get;
        set => SetPreference(ref field, value, nameof(AutomaticUpdates));
    }

    public bool AutomaticBingDownloads
    {
        get;
        set => SetPreference(ref field, value, nameof(AutomaticBingDownloads));
    }

    public string? FolderError { get; private set; }

    public string? Status { get; private set; }

    public RelayCommand OpenFolderCommand { get; }
    public RelayCommand CopyPathCommand { get; }
    public RelayCommand OpenBackgroundSettingsCommand { get; }
    public RelayCommand ResetCommand { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand CancelCommand { get; }

    internal event Action? CloseRequested;

    /// <summary>
    /// Creates an editable copy of the preferences and connects the Settings commands.
    /// </summary>
    internal WallpaperSetupViewModel(ISettingService settingService, ApplicationSettings savedSettings,
        ILogger<WallpaperSetupViewModel> logger, Action<ApplicationSettings> applyStartup, Action<string> copyPath,
        Action<string> openShellTarget, Action? gallerySettingsChanged = null, Action<bool>? updatesChanged = null)
    {
        _settingService = settingService;
        _savedSettings = savedSettings;
        _defaults = settingService.GetDefaults();
        _logger = logger;
        _applyStartup = applyStartup;
        _copyPath = copyPath;
        _openShellTarget = openShellTarget;
        _gallerySettingsChanged = gallerySettingsChanged;
        _updatesChanged = updatesChanged;
        _wallpaperFolder = savedSettings.BasePath;
        RunOnStartup = savedSettings.RunOnStartup;
        AutomaticUpdates = savedSettings.AutomaticUpdates;
        AutomaticBingDownloads = savedSettings.AutomaticBingDownloads;

        OpenFolderCommand = new(OpenFolder, HasFolder);
        CopyPathCommand = new(CopyPath, HasFolder);
        OpenBackgroundSettingsCommand = new(OpenBackgroundSettings, HasFolder);
        ResetCommand = new(ResetToDefaults, () => DiffersFrom(_defaults));
        SaveCommand = new(Save, () => HasFolder() && (HasChanges || _startupNeedsRetry));
        CancelCommand = new(() => CloseRequested?.Invoke());
    }

    /// <summary>
    /// Updates a draft option and refreshes the state of the editing commands.
    /// </summary>
    private void SetPreference(ref bool preference, bool value, string property)
    {
        if (preference != value)
        {
            preference = value;
            RaisePropertyChanged(property);
            if (Status == ResetMessage)
            {
                ShowFeedback();
            }
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>
    /// Checks whether the draft contains a nonblank folder path.
    /// </summary>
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

    public string? FullFolderPath
    {
        get
        {
            var folder = FolderSetting;
            // Windows stops expanding a path at the first embedded null.
            if (folder.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                return null;
            }

            try
            {
                var path = Environment.ExpandEnvironmentVariables(folder);
                return Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : null;
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or SecurityException)
            {
                // The path can be incomplete while the user types.
                return null;
            }
        }
    }

    internal bool HasChanges => DiffersFrom(_savedSettings);

    /// <summary>
    /// Compares the editable preferences with a saved or default settings snapshot.
    /// </summary>
    private bool DiffersFrom(ApplicationSettings settings) =>
        FolderSetting != settings.BasePath || RunOnStartup != settings.RunOnStartup
        || AutomaticUpdates != settings.AutomaticUpdates || AutomaticBingDownloads != settings.AutomaticBingDownloads;

    /// <summary>
    /// Reports a folder picker error without changing the draft.
    /// </summary>
    internal void ReportFolderPickerFailure(Exception ex)
    {
        _logger.LogWarning(ex, "Could not open the wallpaper folder picker. {FailureReason}", ex.Message);
        ShowFeedback(folderError: "Could not open the folder picker. Enter the folder path directly.");
    }

    /// <summary>
    /// Applies a folder selection and clears any previous browsing error.
    /// </summary>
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

    /// <summary>
    /// Restores the visible preferences to their defaults without saving.
    /// </summary>
    private void ResetToDefaults()
    {
        WallpaperFolder = _defaults.BasePath;
        RunOnStartup = _defaults.RunOnStartup;
        AutomaticUpdates = _defaults.AutomaticUpdates;
        AutomaticBingDownloads = _defaults.AutomaticBingDownloads;
        ShowFeedback(HasChanges ? ResetMessage : _startupNeedsRetry ? StartupRetryMessage : null);
    }

    /// <summary>
    /// Validates and saves the draft before applying changes and closing Settings.
    /// </summary>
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

    /// <summary>
    /// Opens the draft directory in Explorer without saving it.
    /// </summary>
    private void OpenFolder()
    {
        if (GetFolderPath(create: false) is not { } path)
        {
            return;
        }

        if (!Directory.Exists(path))
        {
            ShowFeedback(folderError: "Folder unavailable. Check the drive or select Save to create a new folder.");
            return;
        }

        try
        {
            _openShellTarget(path);
            ShowFeedback(_startupNeedsRetry ? StartupRetryMessage : null);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Could not open the wallpaper folder.");
            ShowFeedback("Could not open the folder. Copy the folder path and paste it into File Explorer.");
        }
    }

    /// <summary>
    /// Copies the expanded folder path without creating the directory.
    /// </summary>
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

    /// <summary>
    /// Opens the Windows desktop background settings.
    /// </summary>
    private void OpenBackgroundSettings()
    {
        string? status = null;
        try
        {
            _openShellTarget(BackgroundSettingsUri);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Could not open Windows Background settings. {FailureReason}", ex.Message);
            status = "Could not open Background settings. In Windows Settings, go to Personalization > Background.";
        }

        if (_startupNeedsRetry)
        {
            status = status is null ? StartupRetryMessage : $"{status} {StartupRetryMessage}";
        }
        ShowFeedback(status, FolderError);
    }

    /// <summary>
    /// Validates the draft path and optionally creates the destination folder.
    /// </summary>
    private string? GetFolderPath(bool create)
    {
        if (!HasFolder())
        {
            ShowFeedback(folderError: "Enter a folder path or select Browse.");
            return null;
        }

        if (FullFolderPath is not { } path)
        {
            ShowFeedback(folderError: "Enter a full folder path or select Browse.");
            return null;
        }

        try
        {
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

    /// <summary>
    /// Persists the preferences and reports any startup change that needs a retry.
    /// </summary>
    private bool TrySave(string folderPath)
    {
        if (HasChanges)
        {
            var settings = _savedSettings with
            {
                BasePath = FolderSetting,
                RunOnStartup = RunOnStartup,
                AutomaticUpdates = AutomaticUpdates,
                AutomaticBingDownloads = AutomaticBingDownloads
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
            var downloadsChanged = _savedSettings.AutomaticBingDownloads != settings.AutomaticBingDownloads;
            _savedSettings.AutomaticBingDownloads = settings.AutomaticBingDownloads;
            _savedSettings.BasePath = folderPath;
            _savedSettings.RunOnStartup = settings.RunOnStartup;
            if (_savedSettings.AutomaticUpdates != settings.AutomaticUpdates)
            {
                _savedSettings.AutomaticUpdates = settings.AutomaticUpdates;
                _updatesChanged?.Invoke(settings.AutomaticUpdates);
            }
            WallpaperFolder = folderPath;
            if (folderChanged || downloadsChanged)
            {
                _gallerySettingsChanged?.Invoke();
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
            ShowFeedback($"Settings saved. {StartupRetryMessage}");
            return false;
        }
    }

    /// <summary>
    /// Updates general settings feedback and folder validation messages.
    /// </summary>
    private void ShowFeedback(string? status = null, string? folderError = null)
    {
        FolderError = folderError;
        Status = status;
        RaisePropertyChanged(nameof(FolderError));
        RaisePropertyChanged(nameof(Status));
    }
}
