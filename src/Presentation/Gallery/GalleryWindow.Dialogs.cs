using DaywardGallery.Presentation.About;
using DaywardGallery.Presentation.Settings;
using Windows.System;
using Controls = Microsoft.UI.Xaml.Controls;
using Forms = System.Windows.Forms;
using Xaml = Microsoft.UI.Xaml;

namespace DaywardGallery.Presentation.Gallery;

internal sealed partial class GalleryWindow
{
    private Xaml.Window? _settings;
    private bool _settingsActive;
    private Xaml.Window? _about;
    private WindowPlacement? _settingsPlacement;
    private WindowPlacement? _aboutPlacement;
    private WallpaperSetupViewModel? _draft;
    private SettingsSession? _session;
    private Controls.TextBox? _path;

    private sealed class PickerOwner(IntPtr handle) : Forms.IWin32Window
    {
        public IntPtr Handle => handle;
    }

    private void OpenSettings(bool focusFolder = false)
    {
        if (!_commands.CanOpenSettings)
        {
            return;
        }
        if (_settings is null)
        {
            var window = new Xaml.Window { Title = $"{WindowsInstallation.DisplayName} settings" };
            _settings = window;
            window.Activated += (_, e) => _settingsActive = e.WindowActivationState != Xaml.WindowActivationState.Deactivated;
            _settingsPlacement = new(window, _layout, "WallpaperSetupWindow");
            _settingsPlacement.Prepare(_appIcon);
            var draft = new WallpaperSetupViewModel(services.GetRequiredService<ISettingService>(),
                services.GetRequiredService<ApplicationSettings>(),
                services.GetRequiredService<ILogger<WallpaperSetupViewModel>>(),
                ApplicationSettingsExtensions.ApplyStartup, Forms.Clipboard.SetText, WindowsShell.Open,
                () => _ = _gallery.RefreshAsync(), _commands.SetAutomaticUpdates);
            _draft = draft;
            _session = new(draft);
            draft.CloseRequested += window.Close;
            window.Content = CreateSettings(draft, _session, _settingsPlacement.Handle);
            window.Closed += (_, _) =>
            {
                _settingsPlacement.StopTracking();
                _settingsPlacement.Save();
                _session.Close();
                _settings = null;
                _settingsActive = false;
                _session = null;
                _draft = null;
                _path = null;
                _settingsPlacement = null;
            };
        }
        _settingsPlacement!.Show();
        if (focusFolder)
        {
            _path!.Focus(Xaml.FocusState.Keyboard);
            _path.SelectAll();
        }
    }

    private static Controls.Grid Section(string title, params Xaml.UIElement[] items)
    {
        var card = Card();
        var content = new Controls.StackPanel { Padding = new Xaml.Thickness(14), Spacing = 8 };
        content.Children.Add(Heading(title));
        foreach (var item in items)
        {
            content.Children.Add(item);
        }
        card.Children.Add(content);
        return card;
    }

    private Controls.Grid CreateSettings(WallpaperSetupViewModel draft, SettingsSession session, IntPtr owner)
    {
        var path = new Controls.TextBox { Header = "Wallpaper folder", Text = draft.WallpaperFolder, AccessKey = "W" };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(path, "Wallpaper folder");
        _path = path;
        path.TextChanged += (_, _) => draft.WallpaperFolder = path.Text;
        var browse = new Controls.Button { Content = "Browse…", AccessKey = "B" };
        var browseLabel = AddIcon(browse, "\uE8B7");
        Controls.ToolTipService.SetToolTip(browse, "Browse for a wallpaper folder");
        browse.VerticalAlignment = Xaml.VerticalAlignment.Bottom;
        var location = new Controls.Grid { ColumnSpacing = 8, Children = { path, browse } };
        location.ColumnDefinitions.Add(new());
        location.ColumnDefinitions.Add(new() { Width = Xaml.GridLength.Auto });
        Controls.Grid.SetColumn(browse, 1);
        location.SizeChanged += (_, e) => browseLabel.Visibility = Visible(e.NewSize.Width >= 380);
        browse.Click += async (_, _) =>
        {
            await session.BrowseAsync(Directory.Exists, initial =>
            {
                using var picker = new Forms.FolderBrowserDialog
                {
                    Description = "Choose a wallpaper folder",
                    UseDescriptionForTitle = true,
                    InitialDirectory = initial ?? ""
                };
                return picker.ShowDialog(new PickerOwner(owner)) == Forms.DialogResult.OK ? picker.SelectedPath : null;
            });
            if (_session == session)
            {
                path.Focus(Xaml.FocusState.Keyboard);
                path.SelectAll();
            }
        };
        var error = Label();
        var status = Label();
        var fullPath = Label();
        var downloads = new Controls.CheckBox { Content = "Download Bing wallpapers automatically" };
        var startup = new Controls.CheckBox { Content = "Start when I sign in", IsEnabled = _commands.IsInstalled };
        var updates = new Controls.CheckBox
        {
            Content = "Install updates automatically",
            IsEnabled = _commands.IsInstalled
        };
        downloads.Click += (_, _) => draft.AutomaticBingDownloads = downloads.IsChecked == true;
        startup.Click += (_, _) => draft.RunOnStartup = startup.IsChecked == true;
        updates.Click += (_, _) => draft.AutomaticUpdates = updates.IsChecked == true;
        void SyncDraft()
        {
            if (path.Text != draft.WallpaperFolder)
            {
                path.Text = draft.WallpaperFolder;
            }
            fullPath.Text = draft.FullFolderPath ?? "Enter a full wallpaper folder path.";
            downloads.IsChecked = draft.AutomaticBingDownloads;
            startup.IsChecked = draft.RunOnStartup;
            updates.IsChecked = draft.AutomaticUpdates;
            Feedback(error, draft.FolderError);
            Feedback(status, draft.Status);
        }
        SyncDraft();
        draft.PropertyChanged += (_, args) =>
        {
            SyncDraft();
            if (args.PropertyName == nameof(draft.IsCheckingFolder))
            {
                path.IsEnabled = browse.IsEnabled = downloads.IsEnabled = !draft.IsCheckingFolder;
                startup.IsEnabled = updates.IsEnabled = !draft.IsCheckingFolder && _commands.IsInstalled;
            }
            if (args.PropertyName == nameof(draft.FolderError) && draft.FolderError is not null)
            {
                path.Focus(Xaml.FocusState.Keyboard);
                error.StartBringIntoView();
            }
        };

        var updateStatus = Label();
        Feedback(updateStatus, _commands.UpdateStatus);
        void UpdateChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(_commands.UpdateStatus))
            {
                Feedback(updateStatus, _commands.UpdateStatus);
                if (_commands.ManualUpdateInProgress && updateStatus.Visibility == Xaml.Visibility.Visible)
                {
                    updateStatus.StartBringIntoView();
                }
            }
        }
        _commands.PropertyChanged += UpdateChanged;
        _settings!.Closed += (_, _) => _commands.PropertyChanged -= UpdateChanged;
        var open = Button("Open folder", draft.OpenFolderCommand, "F");
        var copy = Button("Copy folder path", draft.CopyPathCommand, "C");
        var background = Button("Open Background settings", draft.OpenBackgroundSettingsCommand);
        var update = Button("Check for and install updates", _commands.Update, "K");
        var reset = Button("Reset to defaults", draft.ResetCommand, "R");
        AddIcon(open, "\uE8DA");
        AddIcon(copy, "\uE8C8");
        AddIcon(background, "\uE771");
        AddIcon(update, "\uE895");
        AddIcon(reset, "\uE7A7");
        open.Style = reset.Style = Style("SubtleButtonStyle");
        var version = Secondary($"Version {_commands.InstalledVersion}");
        version.VerticalAlignment = Xaml.VerticalAlignment.Center;
        var content = new Controls.StackPanel
        {
            Padding = new Xaml.Thickness(16),
            Spacing = 12,
            Children =
            {
                Section("Photos", location, error, open,
                    downloads, Secondary("Refresh checks Bing even when automatic downloads are off. " +
                        "Bing receives your Windows market. The first check can save up to 15 files.")),
                Section("Windows slideshow",
                    Label("Copy the folder path. Open Background settings, choose Slideshow and browse to this folder."),
                    fullPath, copy, background),
                Section("Startup and updates", startup, updates,
                    Secondary(_commands.IsInstalled
                        ? "Update checks contact GitHub. A manual check installs available updates and restarts the app."
                        : "Only the installed app can start at sign-in and check for updates."),
                    update, updateStatus, Row(Button("About", OpenAbout), version)),
                reset
            }
        };
        var save = Button("Save", draft.SaveCommand, "S");
        save.Style = Style("AccentButtonStyle");
        var cancel = Button("Cancel", draft.CancelCommand, "N");
        save.MinWidth = cancel.MinWidth = 112;
        save.MinHeight = cancel.MinHeight = 36;
        var actions = Row(save, cancel);
        actions.HorizontalAlignment = Xaml.HorizontalAlignment.Right;
        var footer = new Controls.StackPanel
        {
            Padding = new Xaml.Thickness(16, 8, 16, 12),
            Spacing = 8,
            Children = { status, actions }
        };
        var grid = new Controls.Grid();
        grid.RowDefinitions.Add(new());
        grid.RowDefinitions.Add(new() { Height = Xaml.GridLength.Auto });
        Controls.Grid.SetRow(footer, 1);
        grid.Children.Add(new Controls.ScrollViewer { Content = content });
        grid.Children.Add(footer);
        Shortcut(grid, VirtualKey.Escape, () => draft.CancelCommand.Execute(null), VirtualKeyModifiers.None);
        return grid;
    }

    private void OpenAbout()
    {
        if (_aboutPlacement is not null)
        {
            _aboutPlacement.Show();
            return;
        }
        var window = new Xaml.Window { Title = $"About {WindowsInstallation.ProductName}" };
        _about = window;
        _aboutPlacement = new(window, _layout, "AboutWindow");
        _aboutPlacement.Prepare(_appIcon);
        var notice = Label();
        notice.IsTextSelectionEnabled = true;
        var scroll = Card();
        var reader = new Controls.ScrollViewer { Content = notice, Padding = new Xaml.Thickness(16) };
        scroll.Children.Add(reader);
        void ShowNotice(string file)
        {
            notice.Text = AboutInfo.ReadNotice(file);
            reader.ChangeView(null, 0, null, true);
        }
        var header = new Controls.StackPanel
        {
            Spacing = 6,
            Children =
            {
                Heading(WindowsInstallation.ProductName), Secondary(AboutInfo.VersionText),
                Row(Button("App license", () => ShowNotice("LICENSE.txt"), "A"),
                    Button("Third-party notices", () => ShowNotice("THIRD-PARTY-NOTICES.txt"), "T"))
            }
        };
        var grid = new Controls.Grid { Padding = new Xaml.Thickness(16), RowSpacing = 12 };
        grid.RowDefinitions.Add(new() { Height = Xaml.GridLength.Auto });
        grid.RowDefinitions.Add(new());
        grid.RowDefinitions.Add(new() { Height = Xaml.GridLength.Auto });
        var close = Button("Close", window.Close);
        close.MinWidth = 112;
        close.MinHeight = 36;
        close.HorizontalAlignment = Xaml.HorizontalAlignment.Right;
        Controls.Grid.SetRow(scroll, 1);
        Controls.Grid.SetRow(close, 2);
        grid.Children.Add(header);
        grid.Children.Add(scroll);
        grid.Children.Add(close);
        Shortcut(grid, VirtualKey.Escape, window.Close, VirtualKeyModifiers.None);
        window.Content = grid;
        ShowNotice("LICENSE.txt");
        window.Closed += (_, _) =>
        {
            _aboutPlacement.StopTracking();
            _aboutPlacement.Save();
            _aboutPlacement = null;
            _about = null;
        };
        _aboutPlacement.Show();
    }
}
