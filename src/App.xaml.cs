using System.Diagnostics;
using System.Globalization;
using System.Windows.Markup;
using System.Windows.Threading;
using DaywardGallery.Presentation;
using DaywardGallery.Presentation.Gallery;
using DaywardGallery.Presentation.Settings;
using DaywardGallery.Services.Wallpapers;
using Microsoft.Win32;

namespace DaywardGallery;

public partial class App : Application
{
    private readonly IServiceProvider _services;
    private readonly ILogger<App> _logger;
    private readonly ApplicationSettings _settings;
    private readonly WindowLayout _layout;
    private readonly NotificationService _notifications;
    private TrayIcon? _trayIcon;
    private AppMenuCommands? _commands;
    private DispatcherTimer? _wallpaperRefreshTimer;
    private MainViewModel? _mainViewModel;
    private CancellationTokenSource? _activationStop;
    private bool _showedTrayHint;
    private bool _isShuttingDown;

    /// <summary>
    /// Connects the WPF application to its services and notification targets.
    /// </summary>
    internal App(IServiceProvider services)
    {
        _services = services;
        _logger = services.GetRequiredService<ILogger<App>>();
        _settings = services.GetRequiredService<ApplicationSettings>();
        _notifications = new NotificationService(
            () => MainWindow is MainWindow { CanShowToast: true },
            message => ((MainWindow)MainWindow).ShowToast(message),
            (message, warning) => _trayIcon?.ShowNotification(message, warning));
        _layout = new WindowLayout(Path.Combine(WindowsInstallation.DataDirectory, "window-layout.json"),
            _logger);
    }

    /// <summary>
    /// Creates the gallery and tray controls and starts listening for activation and refresh requests.
    /// </summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        var language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(language));
        base.OnStartup(e);
        SystemEvents.DisplaySettingsChanged += DisplaySettingsChanged;

        var viewModel = new MainViewModel(_settings, _services.GetRequiredService<WallpaperLibrary>(),
            _services.GetRequiredService<ILogger<MainViewModel>>(), action => Dispatcher.Invoke(action),
            NativeMethods.SetDesktopWallpaper,
            bingDownloader: _services.GetRequiredService<IBingDownloaderService>());
        _mainViewModel = viewModel;
        viewModel.ChooseFolderRequested += () => ShowWallpaperSetup(focusFolder: true);
        var window = new MainWindow(viewModel);
        MainWindow = window;
        window.Closing += (_, args) =>
        {
            if (!_isShuttingDown)
            {
                args.Cancel = true;
                HideGallery();
            }
        };
        var installation = _services.GetRequiredService<WindowsInstallation>();
        var commands = new AppMenuCommands(this, window, viewModel, installation,
            _services.GetRequiredService<ILogger<AppMenuCommands>>(), _services.GetRequiredService<ReleaseUpdates>,
            _notifications);
        _commands = commands;
        window.WallpaperSetupButton.Command = commands.WallpaperSetup;
        window.RefreshButton.Command = commands.Refresh;
        window.InputBindings.Add(new KeyBinding(commands.WallpaperSetup, Key.E, ModifierKeys.Alt));
        window.InputBindings.Add(new KeyBinding(commands.Refresh, Key.F5, ModifierKeys.None));
        window.InputBindings.Add(new KeyBinding(commands.Refresh, Key.R, ModifierKeys.Alt));
        _trayIcon = new TrayIcon(commands, () => ShowWindow(window), _logger);
        _activationStop = new CancellationTokenSource();
        _ = GalleryActivation.ForCurrentProcess().ListenAsync(
            () => Dispatcher.BeginInvoke(() => ShowWindow(window)),
            _logger, _activationStop.Token,
            () => Dispatcher.BeginInvoke(async () => await commands.UninstallAsync()));
        viewModel.NotificationRequested += message =>
        {
            if (_wallpaperRefreshTimer is { IsEnabled: true })
            {
                _notifications.Show(message);
            }
        };
        viewModel.BackgroundRefreshNotification += (message, warning) =>
        {
            if (_wallpaperRefreshTimer is { IsEnabled: true })
            {
                _notifications.ShowBackgroundRefresh(message, warning);
            }
        };
        _wallpaperRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _wallpaperRefreshTimer.Tick += (_, _) =>
        {
            _ = viewModel.ScheduledRefreshAsync(WindowsBackgroundActivity.EnergySaverEnabled());
            commands.CheckAutomatically();
        };
        _wallpaperRefreshTimer.Start();
        if (!e.Args.Contains(NativeMethods.SignInArgument))
        {
            ShowWindow(window);
        }
        var updated = installation.IsStartingUpdate;
        installation.ConfirmStartup();
        _logger.LogInformation("Startup complete. Gallery visible: {GalleryVisible}, updated: {Updated}.",
            window.IsVisible, updated);
        if (updated)
        {
            _notifications.Show($"Dayward Gallery updated to {WindowsInstallation.CurrentVersion}.");
        }
        if (installation.UpdateFailure is { } failure)
        {
            _logger.LogWarning(failure, "Could not apply the staged update.");
            _notifications.Show($"Update failed. Version {WindowsInstallation.CurrentVersion} is running. "
                + "Try again from More in the tray menu.", warning: true);
        }
        SetAutomaticUpdates(_settings.AutomaticUpdates);
    }

    /// <summary>
    /// Passes the saved update preference to the menu commands.
    /// </summary>
    internal void SetAutomaticUpdates(bool enabled) => _commands?.SetAutomaticUpdates(enabled);

    /// <summary>
    /// Stops wallpaper work and runs any pending maintenance action before shutdown.
    /// </summary>
    internal async Task ExitAsync(Action? prepareExit = null)
    {
        if (_wallpaperRefreshTimer is not { IsEnabled: true } timer || _mainViewModel is not { } viewModel)
        {
            return;
        }

        _logger.LogDebug("Stopping wallpaper refresh before exit.");
        timer.Stop();
        try
        {
            await viewModel.StopRefreshAsync();
            if (prepareExit is not null)
            {
                await Task.Run(prepareExit);
            }
            _isShuttingDown = true;
            Shutdown();
        }
        catch
        {
            _ = viewModel.ResumeRefreshAsync();
            timer.Start();
            throw;
        }
    }

    /// <summary>
    /// Marks the application for shutdown unless Windows session termination was canceled.
    /// </summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        _isShuttingDown = !e.Cancel;
    }

    /// <summary>
    /// Releases tray and application resources as WPF exits.
    /// </summary>
    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= DisplaySettingsChanged;
        _activationStop?.Cancel();
        _activationStop?.Dispose();
        _wallpaperRefreshTimer?.Stop();
        _ = _mainViewModel?.StopRefreshAsync();
        _trayIcon?.Dispose();
        _logger.LogInformation("Exiting Dayward Gallery with code {ExitCode}.", e.ApplicationExitCode);
        base.OnExit(e);
    }

    /// <summary>
    /// Hides the gallery and explains how to restore it on the first dismissal.
    /// </summary>
    internal void HideGallery()
    {
        if (MainWindow is not { IsVisible: true } window)
        {
            return;
        }

        _layout.Save(window);
        window.Hide();
        _logger.LogDebug("Hid the gallery in the system tray.");
        if (_showedTrayHint)
        {
            return;
        }
        _showedTrayHint = true;

        var hintPath = Path.Combine(WindowsInstallation.DataDirectory, "tray-hint-shown");
        try
        {
            if (File.Exists(hintPath))
            {
                return;
            }
            using var marker = File.Create(hintPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save the tray hint state.");
        }
        const string trayHint = "Dayward Gallery is still running. Double-click its system tray icon to reopen the gallery.";
        _notifications.Show(WindowsInstallation.IsInstalled
            ? $"{trayHint} You can also open it from Start." : trayHint, warning: false);
    }

    /// <summary>
    /// Opens or activates Settings and optionally focuses the photo folder.
    /// </summary>
    internal void ShowWallpaperSetup(bool focusFolder = false)
    {
        if (_wallpaperRefreshTimer is not { IsEnabled: true })
        {
            return;
        }
        var window = Windows.OfType<WallpaperSetupWindow>().FirstOrDefault();
        if (window is null)
        {
            var viewModel = new WallpaperSetupViewModel(_services.GetRequiredService<ISettingService>(), _settings,
                _services.GetRequiredService<ILogger<WallpaperSetupViewModel>>(),
                ApplicationSettingsExtensions.ApplyStartup, Clipboard.SetText, OpenShellTarget,
                () => _ = _mainViewModel?.RefreshAsync(), SetAutomaticUpdates);
            window = new WallpaperSetupWindow(viewModel);
            window.UpdateControls.DataContext = _commands;
        }
        ShowWindow(window);
        if (focusFolder)
        {
            window.FocusFolder();
        }
    }

    /// <summary>
    /// Asks the Windows shell to open the specified target.
    /// </summary>
    private static void OpenShellTarget(string target)
    {
        using var process = Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
    }

    /// <summary>
    /// Restores and activates the requested window.
    /// </summary>
    internal void ShowWindow(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        _layout.Prepare(window);
        window.Show();
        window.Activate();
        _logger.LogDebug("Showed {WindowType}.", window.GetType().Name);
    }

    /// <summary>
    /// Brings windows back into reach after a display change.
    /// </summary>
    private void DisplaySettingsChanged(object? sender, EventArgs e)
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            foreach (Window window in Windows)
            {
                if (window.IsVisible)
                {
                    WindowLayout.EnsureVisible(window);
                }
            }
        });
    }

    /// <summary>
    /// Opens the configured photo folder in Explorer.
    /// </summary>
    internal void OpenWallpapersFolder()
    {
        var path = _settings.BasePath;
        if (!Directory.Exists(path))
        {
            _logger.LogWarning("Cannot open the unavailable wallpaper folder {WallpaperPath}.", path);
            _notifications.Show("Wallpaper folder unavailable. Choose a folder in Settings.",
                warning: true);
            return;
        }

        try
        {
            OpenShellTarget(path);
        }
        catch (Win32Exception ex)
        {
            _logger.LogWarning(ex,
                "Could not open the wallpaper folder {WallpaperPath}. {FailureReason}", path, ex.Message);
            _notifications.Show("Could not open the wallpaper folder. Try again from the tray menu.", warning: true);
        }
    }
}
