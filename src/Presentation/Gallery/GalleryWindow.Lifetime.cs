using DaywardGallery.Data.Models;
using DaywardGallery.Presentation.Common;
using DaywardGallery.Services.Wallpapers;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Automation;
using Microsoft.Win32;
using Controls = Microsoft.UI.Xaml.Controls;
using Forms = System.Windows.Forms;
using Xaml = Microsoft.UI.Xaml;

namespace DaywardGallery.Presentation.Gallery;

/// <summary>
/// Owns the WinUI windows, tray icon, and timers for one application lifetime.
/// Closing the gallery hides it until the exit command completes.
/// </summary>
internal sealed partial class GalleryWindow(IServiceProvider services)
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Xaml.Window _window = new() { Title = WindowsInstallation.DisplayName };
    private readonly System.Drawing.Icon _appIcon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)
        ?? throw new InvalidOperationException("The application icon is missing.");
    private readonly Controls.ListView _list = new();
    private readonly WallpaperImage _preview = new(new Controls.Image());
    private readonly Controls.TextBlock _title = Heading("");
    private readonly Controls.TextBlock _credit = Label();
    private readonly Controls.TextBlock _details = Secondary();
    private readonly Controls.Button _retry = new()
    {
        Content = "Retry preview",
        Visibility = Xaml.Visibility.Collapsed
    };
    private readonly ILogger _logger = services.GetRequiredService<ILogger<GalleryWindow>>();
    private readonly Controls.TextBlock _status = new() { TextWrapping = Xaml.TextWrapping.Wrap };
    private readonly Controls.Grid _toast = CreateToast();
    private readonly Controls.TextBlock _toastMessage = Label();
    private readonly Controls.InfoBar _warning = new() { Severity = Controls.InfoBarSeverity.Warning };
    private readonly DispatcherQueue _queue = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private readonly DispatcherQueueTimer _toastTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private readonly DispatcherQueueTimer _fileTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private WindowLayout _layout = null!;
    private TrayMenu? _trayMenu;
    private WindowCommands _commands = null!;
    private NotificationService _notifications = null!;
    private MainViewModel _gallery = null!;
    private WindowPlacement _placement = null!;
    private bool _active;
    private bool _closing;
    private Task _listener = Task.CompletedTask;

    private bool Shown => _window.Visible && !_placement.Minimized;

    private sealed class WindowCommands(GalleryWindow owner, WindowsInstallation installation, Func<ReleaseUpdates> updater,
        NotificationService notifications)
        : GalleryCommands(owner._gallery, installation, owner._logger, updater, notifications)
    {
        protected override bool GalleryShown => owner.Shown;
        protected override bool SettingsActive => owner._settingsActive;
        internal bool CanOpenSettings => !Exiting;
        protected override IntPtr DialogHandle => owner._settingsPlacement?.Handle ??
            (GalleryShown ? owner._placement.Handle : IntPtr.Zero);
        protected override bool HasUnsavedChanges => owner._draft?.HasChanges == true;
        protected override void ReturnToSettings() => owner._settingsPlacement?.Show();
        protected override void CloseSettings() => owner._settings?.Close();
        protected override Task? WaitForSettingsAsync(CancellationToken token) =>
            owner._session is { NeedsAttention: true } session ? session.WaitForCloseAsync(token) : null;
        protected override Task ExitApplicationAsync(Action? prepareExit) => owner.ExitAsync(prepareExit);
    }

    internal void Open()
    {
        var settings = services.GetRequiredService<ApplicationSettings>();
        var installation = services.GetRequiredService<WindowsInstallation>();
        _gallery = new MainViewModel(settings, services.GetRequiredService<WallpaperLibrary>(),
            services.GetRequiredService<ILogger<MainViewModel>>(), NativeMethods.SetDesktopWallpaper,
            bingDownloader: services.GetRequiredService<IBingDownloaderService>());
        _layout = new WindowLayout(Path.Combine(WindowsInstallation.DataDirectory, "window-layout.json"), _logger);
        _placement = new WindowPlacement(_window, _layout);
        _placement.Prepare(_appIcon);
        _window.Activated += (_, e) => _active = e.WindowActivationState != Xaml.WindowActivationState.Deactivated;
        SystemEvents.DisplaySettingsChanged += DisplaySettingsChanged;

        var tray = new Forms.NotifyIcon { Icon = _appIcon, Text = _window.Title };
        var windows = new WindowsNotifications(_logger);
        _notifications = new NotificationService(() => Shown && _active, ShowToast, (message, warning) =>
        {
            if (!windows.TryShow(message))
            {
                tray.ShowBalloonTip(0, WindowsInstallation.DisplayName, message,
                    warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
            }
        });
        _commands = new WindowCommands(this, installation, services.GetRequiredService<ReleaseUpdates>, _notifications);
        _window.Content = CreateGallery();
        _gallery.ChooseFolderRequested += () => OpenSettings(true);
        _fileTimer.Interval = TimeSpan.FromSeconds(1);
        _fileTimer.Tick += (_, _) =>
        {
            _gallery.UpdateToday(DateTime.Today);
            _ = _gallery.CheckSelectedFileAsync();
        };
        ConnectTray(tray, settings);
        _window.Closed += (_, e) =>
        {
            if (!_closing)
            {
                e.Handled = true;
                HideGallery();
                return;
            }

            _placement.StopTracking();
            SystemEvents.DisplaySettingsChanged -= DisplaySettingsChanged;
            _trayMenu?.Close();
            tray.Dispose();
            _appIcon.Dispose();
            windows.Dispose();
            _stop.Dispose();
            Xaml.Application.Current.Exit();
        };

        _listener = GalleryActivation.ForCurrentProcess().ListenAsync(
            () => _queue.TryEnqueue(ShowGallery), _logger, _stop.Token,
            () => _queue.TryEnqueue(async () => await _commands.UninstallAsync()));
        _toastTimer.Interval = TimeSpan.FromSeconds(4);
        _toastTimer.IsRepeating = false;
        _toastTimer.Tick += (_, _) => _toast.Visibility = Xaml.Visibility.Collapsed;
        _notifications.ConnectGallery(_gallery, () => _timer.IsRunning);
        _timer.Interval = TimeSpan.FromMinutes(5);
        _timer.Tick += (_, _) =>
        {
            _ = _gallery.ScheduledRefreshAsync(WindowsBackgroundActivity.EnergySaverEnabled());
            _commands.CheckAutomatically();
        };
        _timer.Start();
        if (!Environment.GetCommandLineArgs().Contains(NativeMethods.SignInArgument))
        {
            ShowGallery();
        }
        var updated = installation.IsStartingUpdate;
        installation.ConfirmStartup();
        if (updated)
        {
            _notifications.Show($"Dayward Gallery updated to {WindowsInstallation.CurrentVersion}.");
        }
        if (installation.UpdateFailure is { } failure)
        {
            _logger.LogWarning(failure, "Could not apply the staged update.");
            _notifications.Show($"Update failed. Version {WindowsInstallation.CurrentVersion} is running.", true);
        }
        _commands.SetAutomaticUpdates(settings.AutomaticUpdates);
        _logger.LogInformation(new EventId(100, "gallery.ready"), "Gallery ready. Visible {Visible}.", Shown);
    }

    private void ConnectTray(Forms.NotifyIcon tray, ApplicationSettings settings)
    {
        tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Right)
            {
                _trayMenu ??= new TrayMenu(this, settings);
                _trayMenu.Show(Forms.Cursor.Position);
            }
        };
        tray.BalloonTipClicked += (_, _) => ShowGallery();
        tray.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                _trayMenu?.Hide();
                ToggleGallery();
            }
        };
        tray.Text = TrayIcon.Tooltip(_commands.Status);
        _commands.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(GalleryCommands.Status))
            {
                tray.Text = TrayIcon.Tooltip(_commands.Status);
            }
        };
        tray.Visible = true;
    }

    private async Task ExitAsync(Action? prepareExit)
    {
        _timer.Stop();
        try
        {
            await _gallery.StopRefreshAsync();
            if (prepareExit is not null)
            {
                await Task.Run(prepareExit);
            }
        }
        catch
        {
            _ = _gallery.ResumeRefreshAsync();
            _timer.Start();
            throw;
        }

        _stop.Cancel();
        await _listener;
        _settings?.Close();
        _about?.Close();
        HideGallery();
        _closing = true;
        _window.Close();
    }

    private void DisplaySettingsChanged(object? sender, EventArgs args) =>
        _queue.TryEnqueue(() =>
        {
            _settingsPlacement?.EnsureVisible();
            _aboutPlacement?.EnsureVisible();
            if (!_closing && Shown)
            {
                _placement.EnsureVisible();
            }
        });

    private void ShowToast(string message, bool warning)
    {
        _toastTimer.Stop();
        if (warning)
        {
            _toast.Visibility = Xaml.Visibility.Collapsed;
            _warning.Message = message;
            _warning.IsOpen = true;
            return;
        }

        _toast.Visibility = Xaml.Visibility.Visible;
        _toastMessage.Text = "";
        Feedback(_toastMessage, message);
        FadeIn(_toast);
        _toastTimer.Start();
    }

    private void ToggleGallery()
    {
        if (Shown)
        {
            HideGallery();
        }
        else
        {
            ShowGallery();
        }
    }

    private void HideGallery()
    {
        if (!_window.Visible)
        {
            return;
        }
        _fileTimer.Stop();
        _gallery.InvalidateFileCheck();
        _placement.Save();
        _toastTimer.Stop();
        _toast.Visibility = Xaml.Visibility.Collapsed;
        _warning.IsOpen = false;
        _window.AppWindow.Hide();
        _logger.LogDebug(new EventId(101, "gallery.hidden"), "Gallery hidden.");
        ShowSelection();
        if (_timer.IsRunning)
        {
            _notifications.ShowTrayHint(_logger);
        }
    }

    private void ShowGallery()
    {
        if (!_timer.IsRunning)
        {
            return;
        }
        var restorePreview = !Shown;
        _placement.Show();
        _logger.LogDebug(new EventId(102, "gallery.shown"), "Gallery shown.");
        _gallery.UpdateToday(DateTime.Today);
        _fileTimer.Start();
        if (restorePreview)
        {
            ShowSelection();
        }
    }

    private void ConfigureList()
    {
        _list.ItemTemplate = (Xaml.DataTemplate)Xaml.Markup.XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel Orientation="Horizontal" Spacing="12" Margin="0,6">
                    <Grid Width="80" Height="52" CornerRadius="5">
                        <Image Stretch="UniformToFill" />
                    </Grid>
                    <StackPanel Width="156" VerticalAlignment="Center" Spacing="3">
                        <TextBlock Text="{Binding DisplayName}" TextTrimming="CharacterEllipsis" />
                        <TextBlock Style="{StaticResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                    </StackPanel>
                </StackPanel>
            </DataTemplate>
            """);
        void SetDate(Controls.StackPanel row, ImageInfo photo)
        {
            var labels = (Controls.StackPanel)row.Children[1];
            ((Controls.TextBlock)labels.Children[1]).Text = DisplayFormatter.FormatRelativeDate(
                photo.DisplayDate, _gallery.Today, System.Globalization.CultureInfo.CurrentCulture);
        }

        _gallery.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.Today))
            {
                foreach (var photo in _gallery.Images)
                {
                    if (_list.ContainerFromItem(photo) is Controls.ListViewItem { ContentTemplateRoot: Controls.StackPanel row })
                    {
                        SetDate(row, photo);
                    }
                }
            }
        };
        _list.ContainerContentChanging += (sender, e) =>
        {
            var photo = e.InRecycleQueue ? null : (ImageInfo)e.Item;
            AutomationProperties.SetName(e.ItemContainer, photo is null ? "" : $"{photo.DisplayName}, {photo.DisplayDate:D}");
            if (e.ItemContainer.ContentTemplateRoot is Controls.StackPanel row)
            {
                var image = (Controls.Image)((Controls.Grid)row.Children[0]).Children[0];
                var thumbnail = (WallpaperImage)(row.Tag ??= new WallpaperImage(image, 160));
                if (photo is not null)
                {
                    SetDate(row, photo);
                }
                if (!e.InRecycleQueue && e.ItemIndex == _gallery.Images.Count - 1)
                {
                    var index = e.ItemIndex;
                    _queue.TryEnqueue(() => _gallery.UpdateViewport(index, 1));
                }
                _ = thumbnail.LoadAsync(photo);
            }
        };
        _list.ItemsSource = _gallery.Images;
        _list.SelectedItem = _gallery.SelectedImage;
        _list.SelectionChanged += (_, _) => _gallery.SelectedImage = _list.SelectedItem as ImageInfo;
    }
}
