using System.Windows.Interop;
using DaywardGallery.Presentation.About;
using DaywardGallery.Presentation.Common;
using DaywardGallery.Presentation.Gallery;
using DaywardGallery.Presentation.Settings;
using Forms = System.Windows.Forms;

namespace DaywardGallery.Presentation;

internal sealed class AppMenuCommands : BaseViewModel
{
    private readonly App _app;
    private readonly INotificationService _notifications;
    private readonly MainWindow _window;
    private readonly WindowsInstallation _installation;
    private readonly ILogger<AppMenuCommands> _logger;
    private readonly Func<ReleaseUpdates> _createUpdater;
    private readonly MainViewModel _gallery;
    private MaintenanceStage? _maintenanceStage;
    private DateTimeOffset _nextCheck;
    private bool _automaticUpdates;
    private bool _backgroundCheck;
    private CancellationTokenSource? _download;
    private Task _checkTask = Task.CompletedTask;
    private readonly ExitPrompt _exitPrompt = new();
    private bool _exiting;

    public RelayCommand ToggleGallery { get; }
    public RelayCommand Refresh { get; }
    public string RefreshDetails => $"Refresh folder and check Bing\n{_gallery.RefreshStatus}\n{_gallery.RefreshHistory}";
    public RelayCommand OpenFolder { get; }
    public RelayCommand WallpaperSetup { get; }
    private bool GalleryShown => _window.IsVisible && _window.WindowState != WindowState.Minimized;
    public string GalleryMenuText => GalleryShown ? "_Hide to tray" : "_Open gallery";
    public RelayCommand Exit { get; }
    public RelayCommand About { get; }
    public RelayCommand Update { get; }
    public bool IsInstalled => WindowsInstallation.IsInstalled;
    public Version InstalledVersion => WindowsInstallation.CurrentVersion;
    public string UpdateMenuText => "Chec_k for and install updates";
    public string? UpdateStatus
    {
        get => _maintenanceStage switch
        {
            MaintenanceStage.Checking => "Checking for app updates…",
            MaintenanceStage.Downloading => "Downloading the update. Dayward Gallery will restart automatically.",
            MaintenanceStage.Verifying => "Verifying the downloaded update…",
            MaintenanceStage.Restarting => "Preparing to restart…",
            _ => field
        }; private set;
    }
    public string Status => _exitPrompt.Status ?? _maintenanceStage switch
    {
        MaintenanceStage.Uninstalling => "Preparing to uninstall…",
        null => _gallery.RefreshStatus,
        _ => UpdateStatus ?? _gallery.RefreshStatus
    };

    /// <summary>
    /// Connects gallery, settings, update, and exit commands to the application windows.
    /// </summary>
    public AppMenuCommands(App app, MainWindow window, MainViewModel gallery, WindowsInstallation installation,
        ILogger<AppMenuCommands> logger, Func<ReleaseUpdates> createUpdater, INotificationService notifications)
    {
        _app = app;
        _notifications = notifications;
        _installation = installation;
        if (installation.UpdateFailure is not null)
        {
            _nextCheck = DateTimeOffset.UtcNow.AddHours(1);
        }
        _logger = logger;
        _createUpdater = createUpdater;
        _window = window;
        _gallery = gallery;
        gallery.AllowManualBingCheck = () => AllowManualBingCheck(
            WindowsBackgroundActivity.ReadNetworkCost().Metered, DialogOwner,
            (handle, page) => Forms.TaskDialog.ShowDialog(handle, page));
        ToggleGallery = new(() =>
        {
            if (GalleryShown)
            {
                app.HideGallery();
            }
            else
            {
                app.ShowWindow(window);
            }
        });
        Refresh = new(async () =>
        {
            if (!_exiting)
            {
                await gallery.RefreshAsync(manual: true);
            }
        }, () => !_exiting && !gallery.IsRefreshing);
        OpenFolder = new(app.OpenWallpapersFolder);
        WallpaperSetup = new(() => app.ShowWallpaperSetup(), () => !_exiting);
        window.IsVisibleChanged += (_, _) => RaisePropertyChanged(nameof(GalleryMenuText));
        window.StateChanged += (_, _) => RaisePropertyChanged(nameof(GalleryMenuText));
        Exit = new(async () => await ExitAsync(), () => CanExit);
        About = new(() => app.ShowWindow(app.Windows.OfType<AboutWindow>().FirstOrDefault() ?? new AboutWindow()));
        Update = new(async () => await UpdateAsync(automatic: false), CanManage);
        gallery.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(MainViewModel.RefreshStatus) or nameof(MainViewModel.IsRefreshing))
            {
                RaisePropertyChanged(nameof(Status));
                RaisePropertyChanged(nameof(RefreshDetails));
            }
        };
    }

    /// <summary>
    /// Checks whether an installed copy can start a maintenance operation.
    /// </summary>
    private bool CanManage() => IsInstalled && _maintenanceStage is null && CanExit;

    private bool CanExit => !_exiting && !_exitPrompt.IsOpen && (_maintenanceStage is null || _download is not null);

    /// <summary>
    /// Applies the update preference and cancels an active automatic check when disabled.
    /// </summary>
    internal void SetAutomaticUpdates(bool enabled)
    {
        _automaticUpdates = enabled;
        if (enabled)
        {
            CheckAutomatically();
        }
        else
        {
            _nextCheck = DateTimeOffset.MinValue;
            if (_backgroundCheck)
            {
                _download?.Cancel();
            }
        }
    }

    /// <summary>
    /// Starts a background update check when enabled and due.
    /// </summary>
    internal void CheckAutomatically()
    {
        if (_automaticUpdates && DateTimeOffset.UtcNow >= _nextCheck)
        {
            _ = UpdateAsync(automatic: true);
        }
    }

    /// <summary>
    /// Coordinates the release check and restart while respecting maintenance state.
    /// </summary>
    private async Task UpdateAsync(bool automatic)
    {
        if (!CanManage())
        {
            return;
        }
        // Exit waits for the download. Keep the restart outside that task.
        var check = RunCheckAsync(automatic);
        _checkTask = check;
        if (await check is { } update && CanManage())
        {
            await RestartAsync(update);
        }
    }

    /// <summary>
    /// Confirms removal and prepares the uninstall helper before shutdown.
    /// </summary>
    internal async Task UninstallAsync()
    {
        if (!IsInstalled || !CanExit)
        {
            return;
        }
        try
        {
            if (_exitPrompt.Show("Confirm uninstall", ConfirmUninstall, () => _download?.Cancel()))
            {
                SetMaintenanceStage(MaintenanceStage.Uninstalling);
                _logger.LogInformation("Uninstall confirmed. Preparing to exit.");
                await ExitAsync(WindowsInstallation.StartUninstall);
            }
        }
        catch (Exception ex)
        {
            LogFailure(ex);
            _notifications.Show("Could not start uninstall. Try again from Windows Settings.", warning: true);
        }
        finally
        {
            SetMaintenanceStage(_maintenanceStage == MaintenanceStage.Uninstalling ? null : _maintenanceStage);
        }
    }

    /// <summary>
    /// Updates the maintenance state and refreshes the available commands.
    /// </summary>
    private void SetMaintenanceStage(MaintenanceStage? stage)
    {
        _maintenanceStage = stage;
        _logger.LogDebug("Maintenance stage changed to {Stage}.", stage);
        RaisePropertyChanged(nameof(Status));
        RaisePropertyChanged(nameof(UpdateStatus));
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>
    /// Resolves pending edits and stops active work before leaving the application.
    /// </summary>
    private async Task ExitAsync(Action? prepareExit = null)
    {
        if (_exiting || (prepareExit is null && !CanExit))
        {
            return;
        }

        if (prepareExit is null)
        {
            var setup = _app.Windows.OfType<WallpaperSetupWindow>().FirstOrDefault();
            if (!_exitPrompt.ShowTrayExit(setup, _app.ShowWindow,
                (handle, page) => Forms.TaskDialog.ShowDialog(handle, page), () => _download?.Cancel()))
            {
                RaisePropertyChanged(nameof(Status));
                CommandManager.InvalidateRequerySuggested();
                return;
            }
        }

        _exiting = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            await _checkTask;
            await _app.ExitAsync(prepareExit);
        }
        catch
        {
            _exiting = false;
            CommandManager.InvalidateRequerySuggested();
            throw;
        }
    }

    /// <summary>
    /// Records the exception that interrupted maintenance.
    /// </summary>
    private void LogFailure(Exception ex) =>
        _logger.LogError(ex,
            "DaywardGallery maintenance failed during {Stage}. {FailureReason}", _maintenanceStage, ex.Message);

    /// <summary>
    /// Starts the update on exit and restores normal operation if the handoff fails.
    /// </summary>
    private async Task RestartAsync(ReleaseUpdate update)
    {
        SetMaintenanceStage(MaintenanceStage.Restarting);
        try
        {
            _app.Windows.OfType<WallpaperSetupWindow>().FirstOrDefault()?.Close();
            var startHidden = !GalleryShown;
            _logger.LogInformation("Restarting to install version {Version}. Start hidden: {StartHidden}.",
                update.Version, startHidden);
            ReportUpdate($"Restarting Dayward Gallery to install {update.Version}.");
            await ExitAsync(() => _installation.ApplyUpdate(update, startHidden));
        }
        catch (Exception ex)
        {
            LogFailure(ex);
            _nextCheck = DateTimeOffset.UtcNow.AddHours(1);
            ReportUpdate("Could not restart to apply the update. Try again.", warning: true);
        }
        finally
        {
            SetMaintenanceStage(null);
        }
    }

    /// <summary>
    /// Runs the update workflow and handles cancellation and verification failures.
    /// </summary>
    private async Task<ReleaseUpdate?> RunCheckAsync(bool automatic)
    {
        using var download = new CancellationTokenSource();
        _download = download;
        _backgroundCheck = automatic;
        UpdateStatus = null;
        SetMaintenanceStage(MaintenanceStage.Checking);
        _logger.LogInformation("Checking for app updates. Automatic: {Automatic}.", automatic);
        try
        {
            var update = await CheckForUpdatesAsync(automatic, download.Token);
            if (update is not null)
            {
                await PrepareRestartAsync(update, download.Token);
            }
            _nextCheck = DateTimeOffset.UtcNow.AddHours(12);
            return update;
        }
        catch (OperationCanceledException) when (download.IsCancellationRequested)
        {
            UpdateStatus = "Update canceled.";
            _logger.LogInformation("Update canceled during {Stage}.", _maintenanceStage);
            if (automatic && !_automaticUpdates)
            {
                WindowsInstallation.ClearStagedUpdate();
            }
        }
        catch (Exception ex)
        {
            LogFailure(ex);
            _nextCheck = DateTimeOffset.UtcNow.AddHours(1);
            var message = _maintenanceStage == MaintenanceStage.Checking
                ? "Could not check for app updates." : "Could not download or verify the update.";
            if (_maintenanceStage == MaintenanceStage.Verifying)
            {
                WindowsInstallation.ClearStagedUpdate();
                ReportUpdate("Could not verify the download. Check for updates again.", warning: true);
            }
            else if (automatic && _maintenanceStage == MaintenanceStage.Checking)
            {
                UpdateStatus = message + " Dayward Gallery will try again later.";
            }
            else
            {
                ReportUpdate(message + " Try again.", warning: true);
            }
        }
        finally
        {
            _download = null;
            _backgroundCheck = false;
            SetMaintenanceStage(null);
        }
        return null;
    }

    /// <summary>
    /// Waits for prompts and pending settings edits to clear before restarting.
    /// </summary>
    private async Task PrepareRestartAsync(ReleaseUpdate update, CancellationToken cancellationToken)
    {
        while (true)
        {
            SetMaintenanceStage(MaintenanceStage.Verifying);
            await ReleaseUpdates.VerifyForRestartAsync(WindowsInstallation.PendingExecutable, InstalledVersion, update);
            cancellationToken.ThrowIfCancellationRequested();
            if (_exitPrompt.IsOpen)
            {
                await _exitPrompt.Closed;
                cancellationToken.ThrowIfCancellationRequested();
                continue;
            }
            if (_app.Windows.OfType<WallpaperSetupWindow>().FirstOrDefault() is not { NeedsAttention: true } setup)
            {
                return;
            }

            ReportUpdate($"Update {update.Version} is ready. Dayward Gallery will restart when you close Settings.");
            SetMaintenanceStage(MaintenanceStage.WaitingForSettings);
            _logger.LogInformation("Verified update {Version}. Waiting for Settings to close.", update.Version);
            await setup.WaitForCloseAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Checks the latest release and stages an eligible update.
    /// </summary>
    private async Task<ReleaseUpdate?> CheckForUpdatesAsync(bool automatic, CancellationToken cancellationToken)
    {
        var updater = _createUpdater();
        var check = await updater.CheckAsync(InstalledVersion, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        _logger.LogInformation("Checked releases. Installed: {InstalledVersion}, latest: {LatestVersion}.",
            InstalledVersion, check.LatestVersion);
        if (check.LatestVersion > InstalledVersion && check.Update is null)
        {
            _logger.LogWarning("No installer available for version {Version}.", check.LatestVersion);
        }
        if (automatic && check.Update is null)
        {
            return null;
        }
        if (check.LatestVersion is not { } latest)
        {
            ReportUpdate("No published release is available to check.");
            return null;
        }
        if (latest <= InstalledVersion)
        {
            ReportUpdate($"Dayward Gallery {InstalledVersion} is up to date.");
            return null;
        }
        if (check.Update is not { } update)
        {
            ReportUpdate($"Version {latest} is available, but its installer is missing.", warning: true);
            return null;
        }

        if (automatic && WindowsInstallation.FailedPreviously(update))
        {
            _logger.LogWarning("Skipping update {Version} because it failed previously.", update.Version);
            return null;
        }

        SetMaintenanceStage(MaintenanceStage.Downloading);
        _logger.LogInformation("Downloading version {Version}.", update.Version);
        ReportUpdate($"Downloading Dayward Gallery {update.Version}. The app will restart automatically.");
        await updater.DownloadAsync(update, WindowsInstallation.PendingExecutable, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return update;
    }

    /// <summary>
    /// Displays update feedback in Settings or through the active notification target.
    /// </summary>
    private void ReportUpdate(string message, bool warning = false)
    {
        UpdateStatus = message;
        // Settings brings the result into view when the update button is on screen.
        if (!_app.Windows.OfType<WallpaperSetupWindow>().Any(window => window.IsActive && window.IsUpdateButtonInView))
        {
            _notifications.Show(message, warning);
        }
    }

    private Window? DialogOwner => _app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
        ?? (GalleryShown ? _window : null);

    /// <summary>
    /// Requests permission before a manual Bing check on a metered connection.
    /// </summary>
    internal static bool AllowManualBingCheck(bool metered, Window? owner,
        Func<IntPtr, Forms.TaskDialogPage, Forms.TaskDialogButton> show)
    {
        if (!metered)
        {
            return true;
        }

        var local = new Forms.TaskDialogButton("&Refresh folder only");
        var check = new Forms.TaskDialogButton("&Check Bing");
        var page = new Forms.TaskDialogPage
        {
            Caption = WindowsInstallation.ProductName,
            Heading = "Check Bing on a metered connection?",
            Text = "Downloading wallpapers can use mobile data and may cost extra. " +
                "You can refresh your folder without downloading wallpapers.",
            AllowCancel = true,
            DefaultButton = local
        };
        page.Buttons.Add(local);
        page.Buttons.Add(check);
        var handle = owner is null ? IntPtr.Zero : new WindowInteropHelper(owner).Handle;
        return show(handle, page) == check;
    }

    /// <summary>
    /// Confirms removal and lets the user return to unsaved settings.
    /// </summary>
    private bool ConfirmUninstall()
    {
        RaisePropertyChanged(nameof(Status));
        CommandManager.InvalidateRequerySuggested();
        var setup = _app.Windows.OfType<WallpaperSetupWindow>().FirstOrDefault();
        var remove = new Forms.TaskDialogButton("&Uninstall");
        var edit = new Forms.TaskDialogButton("&Return to Settings");
        var cancel = Forms.TaskDialogButton.Cancel;
        var page = new Forms.TaskDialogPage
        {
            Caption = WindowsInstallation.ProductName,
            Heading = $"Uninstall {WindowsInstallation.ProductName}?",
            Text = "Your wallpapers, settings, and image history will stay on this PC.",
            AllowCancel = true,
            DefaultButton = cancel
        };
        page.Buttons.Add(remove);
        if (setup?.ViewModel.HasChanges == true)
        {
            page.Text += "\n\nYou have unsaved changes in Settings. Uninstalling will discard them.";
            page.Buttons.Add(edit);
        }
        page.Buttons.Add(cancel);

        var handle = new WindowInteropHelper(DialogOwner ?? (Window?)setup ?? _window).Handle;
        var choice = Forms.TaskDialog.ShowDialog(handle, page);
        if (choice == edit && setup is not null)
        {
            _app.ShowWindow(setup);
        }
        return choice == remove;
    }

    private enum MaintenanceStage
    {
        Uninstalling,
        Checking,
        Downloading,
        WaitingForSettings,
        Verifying,
        Restarting
    }
}
