using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using DaywardGallery.Infrastructure.Windows;
using DaywardGallery.Settings;
using DaywardGallery.Wallpapers;
using Forms = System.Windows.Forms;

namespace DaywardGallery.Presentation;

internal sealed class AppMenuCommands : BaseViewModel
{
    private readonly App _app;
    private readonly MainWindow _window;
    private readonly MainViewModel _gallery;
    private MaintenanceStage? _maintenanceStage;
    private ReleaseUpdate? _pendingUpdate;
    private DateTimeOffset _nextCheck;
    private bool _automaticUpdates;
    private bool _backgroundCheck;
    private string? _updateResult;
    private CancellationTokenSource? _download;
    private Task _checkTask = Task.CompletedTask;
    private bool _exiting;

    public RelayCommand Open { get; }
    public RelayCommand Refresh { get; }
    public RelayCommand OpenFolder { get; }
    public RelayCommand WallpaperSetup { get; }
    public RelayCommand Hide { get; }
    public RelayCommand Exit { get; }
    public RelayCommand About { get; }
    public RelayCommand Update { get; }
    public RelayCommand Uninstall { get; }
    public bool IsInstalled => WindowsInstallation.IsInstalled;
    public Version InstalledVersion => WindowsInstallation.CurrentVersion;
    public string UpdateMenuText => _pendingUpdate is null ? "Check for app updates" : "Restart to update";
    public string? UpdateStatus => _maintenanceStage switch
    {
        MaintenanceStage.Checking => "Checking for app updates…",
        MaintenanceStage.Downloading => "Downloading app update…",
        MaintenanceStage.Verifying => "Verifying the downloaded update…",
        MaintenanceStage.Restarting => "Preparing to restart…",
        _ => _updateResult
    };
    public string Status => _maintenanceStage switch
    {
        MaintenanceStage.ConfirmUninstall => "Confirm uninstall",
        MaintenanceStage.Uninstalling => "Preparing to uninstall…",
        null => _pendingUpdate is { } update ? $"Update {update.Version} ready to apply" : _gallery.RefreshStatus,
        _ => UpdateStatus ?? _gallery.RefreshStatus
    };

    public AppMenuCommands(App app, MainWindow window, MainViewModel gallery)
    {
        _app = app;
        _window = window;
        _gallery = gallery;
        Open = new(_ => App.ShowWindow(window));
        Refresh = new(async _ =>
        {
            if (!_exiting)
            {
                await gallery.RefreshAsync(announceResult: true);
            }
        }, _ => !_exiting);
        OpenFolder = new(_ => app.OpenWallpapersFolder());
        WallpaperSetup = new(_ => App.ShowWallpaperSetup());
        Hide = new(_ => app.HideGallery(), _ => window.IsVisible);
        window.IsVisibleChanged += (_, _) => CommandManager.InvalidateRequerySuggested();
        Exit = new(async _ => await ExitAsync(), _ => CanExit);
        About = new(_ => App.ShowWindow(app.Windows.OfType<AboutWindow>().FirstOrDefault() ?? new AboutWindow()));
        Update = new(async _ => await UpdateAsync(automatic: false), CanManage);
        Uninstall = new(async _ => await UninstallAsync(), _ => IsInstalled && CanExit);
        gallery.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.RefreshStatus))
            {
                RaisePropertyChanged(nameof(Status));
            }
        };
    }

    private bool CanManage(object? parameter) => IsInstalled && _maintenanceStage is null && !_exiting;

    private bool CanExit => !_exiting && (_maintenanceStage is null || _download is not null);

    internal void SetAutomaticUpdates(bool enabled)
    {
        _automaticUpdates = enabled;
        if (enabled)
        {
            _nextCheck = DateTimeOffset.MinValue;
            CheckAutomatically();
        }
        else if (_backgroundCheck)
        {
            _download?.Cancel();
        }
        if (_pendingUpdate is not null)
        {
            _updateResult = ReadyMessage(_pendingUpdate);
            RaisePropertyChanged(nameof(UpdateStatus));
        }
    }

    internal void CheckAutomatically()
    {
        if (_automaticUpdates && _pendingUpdate is null && DateTimeOffset.UtcNow >= _nextCheck)
        {
            _ = UpdateAsync(automatic: true);
        }
    }

    private Task UpdateAsync(bool automatic)
    {
        if (!CanManage(null))
        {
            return Task.CompletedTask;
        }
        if (_pendingUpdate is { } pending)
        {
            return RestartAsync(pending);
        }
        _checkTask = RunCheckAsync(automatic);
        return _checkTask;
    }

    private async Task UninstallAsync()
    {
        if (!IsInstalled || !CanExit)
        {
            return;
        }
        _download?.Cancel();
        await _checkTask;
        if (!CanManage(null))
        {
            return;
        }
        SetMaintenanceStage(MaintenanceStage.ConfirmUninstall);
        try
        {
            if (ConfirmUninstall())
            {
                SetMaintenanceStage(MaintenanceStage.Uninstalling);
                await ExitAsync(WindowsInstallation.StartUninstall);
            }
        }
        catch (Exception ex)
        {
            LogFailure(ex);
            _app.ShowNotification("Could not start uninstall. Try again from Manage app.", warning: true);
        }
        finally
        {
            SetMaintenanceStage(null);
        }
    }

    private void SetMaintenanceStage(MaintenanceStage? stage)
    {
        _maintenanceStage = stage;
        RaisePropertyChanged(nameof(Status));
        RaisePropertyChanged(nameof(UpdateStatus));
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task ExitAsync(Action? prepareExit = null)
    {
        if (_exiting || (prepareExit is null && !CanExit))
        {
            return;
        }

        _exiting = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            _download?.Cancel();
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

    private void LogFailure(Exception ex) =>
        App.ServiceProvider.GetRequiredService<ILogger<AppMenuCommands>>().LogError(ex,
            "DaywardGallery maintenance failed during {Stage}. {FailureReason}", _maintenanceStage, ex.Message);

    private async Task RestartAsync(ReleaseUpdate update)
    {
        SetMaintenanceStage(MaintenanceStage.Verifying);
        try
        {
            await ReleaseUpdates.VerifyStagedUpdateAsync(WindowsInstallation.PendingExecutable, update);
            var setup = _app.Windows.OfType<WallpaperSetupWindow>().FirstOrDefault();
            if (setup?.DataContext is WallpaperSetupViewModel { HasChanges: true })
            {
                App.ShowWindow(setup);
                MessageBox.Show(setup, "Save or cancel your changes in Settings before restarting.",
                    WindowsInstallation.ProductName, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SetMaintenanceStage(MaintenanceStage.Restarting);
            var installation = App.ServiceProvider.GetRequiredService<WindowsInstallation>();
            await ExitAsync(() => installation.ApplyUpdate(update));
        }
        catch (Exception ex)
        {
            LogFailure(ex);
            if (_maintenanceStage == MaintenanceStage.Verifying)
            {
                WindowsInstallation.ClearStagedUpdate();
                _pendingUpdate = null;
                RaisePropertyChanged(nameof(UpdateMenuText));
                ReportUpdate("Could not verify the download. Check for updates again.", warning: true);
            }
            else
            {
                ReportUpdate("Could not restart to apply the update. Try again.", warning: true);
            }
        }
        finally
        {
            SetMaintenanceStage(null);
        }
    }

    private async Task RunCheckAsync(bool automatic)
    {
        using var download = new CancellationTokenSource();
        _download = download;
        _backgroundCheck = automatic;
        _updateResult = null;
        SetMaintenanceStage(MaintenanceStage.Checking);
        try
        {
            await CheckForUpdatesAsync(automatic, download.Token);
            _nextCheck = DateTimeOffset.UtcNow.AddHours(12);
        }
        catch (OperationCanceledException) when (download.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            LogFailure(ex);
            _nextCheck = DateTimeOffset.UtcNow.AddHours(1);
            var message = _maintenanceStage == MaintenanceStage.Checking
                ? "Could not check for app updates." : "Could not download or verify the update.";
            if (automatic)
            {
                _updateResult = message + " Dayward Gallery will try again later.";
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
    }

    private async Task CheckForUpdatesAsync(bool automatic, CancellationToken cancellationToken)
    {
        var updater = App.ServiceProvider.GetRequiredService<ReleaseUpdates>();
        var check = await updater.CheckAsync(InstalledVersion, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (automatic && check.Update is null)
        {
            return;
        }
        if (check.LatestVersion is not { } latest)
        {
            ReportUpdate("No published release is available to check.");
            return;
        }
        if (latest <= InstalledVersion)
        {
            ReportUpdate($"Dayward Gallery {InstalledVersion} is up to date.");
            return;
        }
        if (check.Update is not { } update)
        {
            ReportUpdate($"Version {latest} is available, but its installer is missing.", warning: true);
            return;
        }

        if (automatic ? WindowsInstallation.FailedPreviously(update) : !ConfirmDownload(update.Version))
        {
            return;
        }

        SetMaintenanceStage(MaintenanceStage.Downloading);
        await updater.DownloadAsync(update, WindowsInstallation.PendingExecutable, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        _pendingUpdate = update;
        RaisePropertyChanged(nameof(UpdateMenuText));
        ReportUpdate(ReadyMessage(update));
    }

    private string ReadyMessage(ReleaseUpdate update) => _automaticUpdates
        ? $"Update {update.Version} will install the next time Dayward Gallery starts."
        : $"Update {update.Version} is ready. Choose Restart to update before you exit.";

    private void ReportUpdate(string message, bool warning = false)
    {
        _updateResult = message;
        if (DialogOwner is not WallpaperSetupWindow { IsActive: true })
        {
            _app.ShowNotification(message, warning);
        }
    }

    private Window? DialogOwner => _app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
        ?? (_window.IsVisible && _window.WindowState != WindowState.Minimized ? _window : null);

    private bool ConfirmDownload(Version version)
    {
        var product = WindowsInstallation.ProductName;
        var text = $"Download {product} {version}? You can restart to apply it when ready.";
        var result = DialogOwner is { } owner
            ? MessageBox.Show(owner, text, product, MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No)
            : MessageBox.Show(text, product, MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }

    private bool ConfirmUninstall()
    {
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
        if (setup?.DataContext is WallpaperSetupViewModel { HasChanges: true })
        {
            page.Text += "\n\nYou have unsaved changes in Settings. Uninstalling will discard them.";
            page.Buttons.Add(edit);
        }
        page.Buttons.Add(cancel);

        var handle = new WindowInteropHelper(DialogOwner ?? (Window?)setup ?? _window).Handle;
        var choice = Forms.TaskDialog.ShowDialog(handle, page);
        if (choice == edit && setup is not null)
        {
            App.ShowWindow(setup);
        }
        return choice == remove;
    }

    private enum MaintenanceStage
    {
        ConfirmUninstall,
        Uninstalling,
        Checking,
        Downloading,
        Verifying,
        Restarting
    }
}
