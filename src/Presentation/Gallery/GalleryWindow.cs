using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;
using Controls = Microsoft.UI.Xaml.Controls;
using Xaml = Microsoft.UI.Xaml;

namespace DaywardGallery.Presentation.Gallery;

internal sealed partial class GalleryWindow
{
    private readonly Controls.Button _source = new() { Content = "Photo source" };
    private readonly Controls.MenuFlyout _links = new();

    private static Controls.TextBlock Label(string text = "") =>
        new() { Text = text, TextWrapping = Xaml.TextWrapping.Wrap };

    private static Xaml.Style Style(string key) => (Xaml.Style)Xaml.Application.Current.Resources[key];

    private static Controls.TextBlock Heading(string text) =>
        new() { Text = text, Style = Style("SubtitleTextBlockStyle"), TextWrapping = Xaml.TextWrapping.Wrap };

    private static Controls.TextBlock Secondary(string text = "")
    {
        var label = (Controls.TextBlock)Xaml.Markup.XamlReader.Load("""
            <TextBlock xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                       Style="{StaticResource CaptionTextBlockStyle}" TextWrapping="Wrap"
                       Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
            """);
        label.Text = text;
        return label;
    }

    private static Controls.Grid Card() => (Controls.Grid)Xaml.Markup.XamlReader.Load("""
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              Background="{ThemeResource CardBackgroundFillColorDefaultBrush}"
              BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}"
              BorderThickness="1" CornerRadius="8" />
        """);

    private static Controls.Grid CreateToast() => (Controls.Grid)Xaml.Markup.XamlReader.Load("""
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              Visibility="Collapsed" IsHitTestVisible="False"
              HorizontalAlignment="Center" VerticalAlignment="Top"
              MaxWidth="440" Margin="8,12,8,0" Padding="16,10" ColumnSpacing="10"
              Background="{ThemeResource SolidBackgroundFillColorBaseBrush}"
              BorderBrush="{ThemeResource SurfaceStrokeColorFlyoutBrush}"
              BorderThickness="1" CornerRadius="8">
            <Grid.ColumnDefinitions>
                <ColumnDefinition Width="Auto" />
                <ColumnDefinition Width="*" />
            </Grid.ColumnDefinitions>
            <FontIcon Glyph="&#xE946;" FontSize="16" IsTextScaleFactorEnabled="False"
                      Foreground="{ThemeResource AccentTextFillColorPrimaryBrush}" />
        </Grid>
        """);

    private static Controls.FontIcon Icon(string glyph) =>
        new() { Glyph = glyph, FontSize = 16, IsTextScaleFactorEnabled = false };

    private static Controls.TextBlock AddIcon(Controls.Button button, string glyph)
    {
        var text = (string)button.Content;
        AutomationProperties.SetName(button, text);
        var label = Label(text);
        label.VerticalAlignment = Xaml.VerticalAlignment.Center;
        label.Margin = new Xaml.Thickness(8, 0, 0, 0);
        var content = new Controls.Grid { Children = { Icon(glyph), label } };
        content.ColumnDefinitions.Add(new() { Width = Xaml.GridLength.Auto });
        content.ColumnDefinitions.Add(new());
        Controls.Grid.SetColumn(label, 1);
        button.Content = content;
        button.MinHeight = 36;
        button.MinWidth = 36;
        button.Padding = new Xaml.Thickness(10, 6, 10, 6);
        return label;
    }

    private static void Feedback(Controls.TextBlock label, string? text)
    {
        label.Visibility = Visible(!string.IsNullOrEmpty(text));
        if (label.Text == (text ?? ""))
        {
            return;
        }
        label.Text = text ?? "";
        if (!string.IsNullOrEmpty(text))
        {
            Announce(label);
        }
    }

    private static void Announce(Controls.TextBlock label)
    {
        AutomationProperties.SetLiveSetting(label, AutomationLiveSetting.Polite);
        FrameworkElementAutomationPeer.FromElement(label)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static void FadeIn(Xaml.UIElement element)
    {
        if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
        {
            return;
        }

        var fade = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = new Xaml.Duration(TimeSpan.FromMilliseconds(150))
        };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, "Opacity");
        new Storyboard { Children = { fade } }.Begin();
    }

    private static void Shortcut(Xaml.UIElement target, VirtualKey key, Action action,
        VirtualKeyModifiers modifiers = VirtualKeyModifiers.Menu)
    {
        var shortcut = new Xaml.Input.KeyboardAccelerator { Key = key, Modifiers = modifiers };
        shortcut.Invoked += (_, e) =>
        {
            e.Handled = true;
            action();
        };
        target.KeyboardAccelerators.Add(shortcut);
    }

    private static Controls.Button Button(string text, ICommand command, string accessKey = "") =>
        new() { Content = text, Command = command, AccessKey = accessKey };

    private static Controls.Button Button(string text, Action action, string accessKey = "")
    {
        var button = new Controls.Button { Content = text, AccessKey = accessKey };
        button.Click += (_, _) => action();
        return button;
    }

    private static Controls.StackPanel Row(params Xaml.UIElement[] items)
    {
        var row = new Controls.StackPanel { Orientation = Controls.Orientation.Horizontal, Spacing = 8 };
        foreach (var item in items)
        {
            row.Children.Add(item);
        }
        return row;
    }

    private static Xaml.Visibility Visible(bool value) => value ? Xaml.Visibility.Visible : Xaml.Visibility.Collapsed;

    private Controls.Grid CreateGallery()
    {
        ConfigureList();
        AutomationProperties.SetName(_list, "Wallpapers");
        var prefix = "";
        long lastTyped = 0;
        _list.CharacterReceived += (_, e) =>
        {
            if (char.IsControl(e.Character) || char.IsWhiteSpace(e.Character) && prefix.Length == 0)
            {
                return;
            }
            var now = Environment.TickCount64;
            prefix = now - lastTyped > 1000 ? e.Character.ToString() : prefix + e.Character;
            lastTyped = now;
            var match = _gallery.Images.FirstOrDefault(item =>
                item.DisplayName.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase));
            if (match is not null)
            {
                _list.SelectedItem = match;
                _list.ScrollIntoView(match);
                e.Handled = true;
            }
        };
        var search = new Controls.TextBox { PlaceholderText = "Search wallpapers" };
        AutomationProperties.SetName(search, "Search wallpapers");
        search.TextChanged += (_, _) => _gallery.SearchText = search.Text;
        var filter = new Controls.ComboBox
        {
            ItemsSource = _gallery.PhotoSources.Select(source => source.ToString()).ToArray(),
            SelectedIndex = 0,
            MinWidth = 84,
            VerticalAlignment = Xaml.VerticalAlignment.Center
        };
        AutomationProperties.SetName(filter, "Filter by photo source");
        Controls.ToolTipService.SetToolTip(filter, "Filter by photo source");
        filter.SelectionChanged += (_, _) =>
        {
            if (filter.SelectedIndex >= 0)
            {
                _gallery.SelectedSource = _gallery.PhotoSources[filter.SelectedIndex];
            }
        };
        var clear = Button("Clear search", () =>
        {
            search.Text = "";
            search.Focus(Xaml.FocusState.Keyboard);
        });
        var count = new Controls.TextBlock
        {
            Style = Style("BodyStrongTextBlockStyle"),
            TextWrapping = Xaml.TextWrapping.Wrap,
            VerticalAlignment = Xaml.VerticalAlignment.Center
        };
        var noMatches = Secondary("No matching photos");
        AutomationProperties.SetName(clear, "Clear search");
        Controls.ToolTipService.SetToolTip(clear, "Clear search");
        clear.Content = Icon("\uE711");
        clear.Width = clear.Height = 32;
        clear.Padding = new Xaml.Thickness(0);
        clear.Style = Style("SubtleButtonStyle");
        clear.Margin = new Xaml.Thickness(6, 0, 0, 0);
        var searchRow = new Controls.Grid { Children = { search, clear } };
        searchRow.ColumnDefinitions.Add(new());
        searchRow.ColumnDefinitions.Add(new() { Width = Xaml.GridLength.Auto });
        Controls.Grid.SetColumn(clear, 1);
        var library = new Controls.Grid { RowSpacing = 8 };
        library.RowDefinitions.Add(new() { Height = Xaml.GridLength.Auto });
        library.RowDefinitions.Add(new());
        library.Children.Add(new Controls.StackPanel { Spacing = 8, Children = { searchRow, noMatches } });
        Controls.Grid.SetRow(_list, 1);
        library.Children.Add(_list);

        var refresh = Button("Refresh", _commands.Refresh, "R");
        var settings = Button("Settings", () => OpenSettings(), "E");
        var toggle = new Controls.Button { Content = "List" };
        AddIcon(refresh, "\uE72C").Visibility = Xaml.Visibility.Collapsed;
        AddIcon(settings, "\uE713").Visibility = Xaml.Visibility.Collapsed;
        refresh.Style = settings.Style = Style("SubtleButtonStyle");
        var tools = Row(refresh, settings);
        tools.HorizontalAlignment = Xaml.HorizontalAlignment.Right;
        var summary = new Controls.Grid { ColumnSpacing = 8, Children = { count, filter } };
        summary.ColumnDefinitions.Add(new());
        summary.ColumnDefinitions.Add(new() { Width = Xaml.GridLength.Auto });
        Controls.Grid.SetColumn(filter, 1);
        var toolbar = new Controls.Grid
        {
            Margin = new Xaml.Thickness(0, 0, 0, 8),
            ColumnSpacing = 8,
            Children = { toggle, summary, tools }
        };
        toolbar.RowDefinitions.Add(new() { Height = Xaml.GridLength.Auto });
        toolbar.RowDefinitions.Add(new() { Height = Xaml.GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new());
        toolbar.ColumnDefinitions.Add(new() { Width = Xaml.GridLength.Auto });
        Controls.Grid.SetColumn(tools, 1);
        var retry = Button(_gallery.RetryLabel, _gallery.RetryRefreshCommand);
        var retryLabel = AddIcon(retry, "\uE72C");
        var choose = Button("Choose folder", _gallery.ChooseFolderCommand);
        AddIcon(choose, "\uE8B7");
        AddIcon(_retry, "\uE72C");
        var photoStatus = Label();
        _gallery.AnnounceFeedback += target => Announce(target == GalleryFeedback.Photo ? photoStatus : _status);
        photoStatus.Visibility = Xaml.Visibility.Collapsed;
        var hint = Secondary();
        var libraryStatus = new Controls.ScrollViewer
        {
            Margin = new Xaml.Thickness(0, 8, 0, 0),
            Content = new Controls.StackPanel { Spacing = 6, Children = { _status, hint, retry, choose } }
        };
        _retry.Click += (_, _) => ShowSelection();
        _source.Flyout = _links;
        _source.AccessKey = "P";
        var wallpaper = Button("Set as wallpaper", _gallery.SetWallpaperCommand, "S");
        var folder = Button("Show in folder", _gallery.ShowInFolderCommand, "D");
        wallpaper.Style = Style("AccentButtonStyle");
        var primary = AddIcon(wallpaper, "\uE91B");
        primary.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        wallpaper.Padding = new Xaml.Thickness(16, 8, 16, 8);
        var folderLabel = AddIcon(folder, "\uE8B7");
        var sourceLabel = AddIcon(_source, "\uE71B");
        wallpaper.MinHeight = folder.MinHeight = _source.MinHeight = 40;
        Controls.ToolTipService.SetToolTip(folder, "Show in folder (Alt+D)");
        Controls.ToolTipService.SetToolTip(_source, "Photo source (Alt+P)");
        _source.Style = Style("SubtleButtonStyle");
        var secondary = Row(folder, _source);
        var description = new Controls.StackPanel { Spacing = 6, Children = { _title, _credit } };
        var info = new Controls.Grid { Children = { description, _details } };
        info.ColumnDefinitions.Add(new());
        info.ColumnDefinitions.Add(new() { Width = Xaml.GridLength.Auto });
        info.RowDefinitions.Add(new() { Height = Xaml.GridLength.Auto });
        info.RowDefinitions.Add(new() { Height = Xaml.GridLength.Auto });
        _details.VerticalAlignment = Xaml.VerticalAlignment.Center;
        var actions = new Controls.Grid { ColumnSpacing = 8, Children = { wallpaper, secondary } };
        actions.ColumnDefinitions.Add(new());
        actions.ColumnDefinitions.Add(new() { Width = Xaml.GridLength.Auto });
        Controls.Grid.SetColumn(secondary, 1);
        var uiSettings = new Windows.UI.ViewManagement.UISettings();
        actions.SizeChanged += (_, e) =>
        {
            // Reserve room for both tools so selecting a Bing photo doesn't shift the primary action.
            var compact = e.NewSize.Width < 520 * uiSettings.TextScaleFactor;
            folderLabel.Visibility = sourceLabel.Visibility = Visible(!compact);
            info.ColumnSpacing = compact ? 0 : 16;
            info.RowSpacing = compact ? 6 : 0;
            Controls.Grid.SetColumn(_details, compact ? 0 : 1);
            Controls.Grid.SetRow(_details, compact ? 1 : 0);
            _details.MaxWidth = compact ? double.PositiveInfinity : e.NewSize.Width * 0.4;
            _details.TextAlignment = compact ? Xaml.TextAlignment.Left : Xaml.TextAlignment.Right;
        };
        var caption = new Controls.StackPanel
        {
            Padding = new Xaml.Thickness(12, 12, 12, 8),
            Spacing = 6,
            Children =
            {
                info, photoStatus, _retry
            }
        };
        var panel = Card();
        panel.RowDefinitions.Add(new());
        panel.RowDefinitions.Add(new() { Height = Xaml.GridLength.Auto });
        var scroll = new Controls.ScrollViewer { Content = caption };
        var preview = new Controls.Grid { Children = { _preview.Image, scroll } };
        preview.RowDefinitions.Add(new());
        preview.RowDefinitions.Add(new() { Height = Xaml.GridLength.Auto });
        void SizeCaption() => scroll.MaxHeight = preview.ActualHeight * (_gallery.PreviewPhoto is null ? 1 : 0.6);
        preview.SizeChanged += (_, _) => SizeCaption();
        Controls.Grid.SetRow(scroll, 1);
        _preview.Image.Stretch = Xaml.Media.Stretch.UniformToFill;
        panel.Children.Add(preview);
        actions.Margin = new Xaml.Thickness(12, 4, 12, 12);
        Controls.Grid.SetRow(actions, 1);
        panel.Children.Add(actions);

        var grid = new Controls.Grid();
        grid.RowDefinitions.Add(new() { Height = Xaml.GridLength.Auto });
        grid.RowDefinitions.Add(new());
        grid.RowDefinitions.Add(new() { Height = Xaml.GridLength.Auto });
        grid.RowDefinitions.Add(new() { Height = Xaml.GridLength.Auto });
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new());
        Controls.Grid.SetRow(library, 1);
        Controls.Grid.SetRow(libraryStatus, 2);
        _warning.Margin = new Xaml.Thickness(0, 12, 0, 0);
        Controls.Grid.SetColumnSpan(_warning, 2);
        Controls.Grid.SetRow(_warning, 3);
        Controls.Grid.SetColumn(_toastMessage, 1);
        _toastMessage.VerticalAlignment = Xaml.VerticalAlignment.Center;
        _toast.Children.Add(_toastMessage);
        Controls.Grid.SetColumnSpan(_toast, 2);
        Controls.Grid.SetRow(_toast, 1);
        grid.Children.Add(toolbar);
        grid.Children.Add(library);
        grid.Children.Add(libraryStatus);
        grid.Children.Add(panel);
        grid.Children.Add(_warning);
        grid.Children.Add(_toast);

        Controls.ToolTipService.SetToolTip(settings, "Settings");
        var showList = false;
        void Arrange()
        {
            var narrow = grid.ActualWidth < 680;
            grid.Padding = new Xaml.Thickness(narrow ? 8 : 16);
            toggle.Visibility = Visible(narrow);
            library.Visibility = Visible(!narrow || showList);
            summary.Visibility = library.Visibility;
            // Leave room for the ComboBox focus border at the compact pane edge.
            filter.Margin = new Xaml.Thickness(0, 0, narrow ? 4 : 0, 0);
            Controls.Grid.SetRow(summary, narrow ? 1 : 0);
            Controls.Grid.SetColumnSpan(summary, narrow ? 2 : 1);
            toolbar.RowSpacing = narrow && showList ? 8 : 0;
            panel.Visibility = Visible(!narrow || !showList);
            var fill = new Xaml.GridLength(1, Xaml.GridUnitType.Star);
            grid.ColumnDefinitions[0].Width = narrow ? fill : new Xaml.GridLength(300);
            grid.ColumnDefinitions[1].Width = narrow ? new Xaml.GridLength(0) : fill;
            grid.ColumnSpacing = narrow ? 0 : 16;
            libraryStatus.MaxHeight = grid.ActualHeight * (narrow ? 0.22 : 0.35);
            Controls.Grid.SetColumn(panel, narrow ? 0 : 1);
            Controls.Grid.SetRow(panel, narrow ? 1 : 0);
            Controls.Grid.SetRowSpan(panel, narrow ? 1 : 3);
        }
        void UpdateToggle()
        {
            toggle.Content = showList ? "Preview" : "List";
            AddIcon(toggle, showList ? "\uE91B" : "\uE8FD");
        }
        UpdateToggle();
        grid.SizeChanged += (_, _) => Arrange();
        toggle.Click += (_, _) =>
        {
            showList = !showList;
            UpdateToggle();
            Arrange();
            if (showList)
            {
                _list.Focus(Xaml.FocusState.Keyboard);
            }
        };
        _list.DoubleTapped += (_, _) =>
        {
            showList = false;
            UpdateToggle();
            Arrange();
        };
        Shortcut(grid, VirtualKey.F, () =>
        {
            showList = true;
            UpdateToggle();
            Arrange();
            search.Focus(Xaml.FocusState.Keyboard);
            search.SelectAll();
        }, VirtualKeyModifiers.Control);
        Shortcut(grid, VirtualKey.F5, () =>
        {
            if (_commands.Refresh.CanExecute(null))
            {
                _commands.Refresh.Execute(null);
            }
        }, VirtualKeyModifiers.None);

        void UpdateCount()
        {
            var results = _gallery.ResultCount;
            Feedback(count, results == 1 ? "1 wallpaper" : $"{results:N0} wallpapers");
            noMatches.Visibility = Visible(results == 0 && _gallery.TotalImageCount > 0);
        }
        void UpdateStatus()
        {
            Feedback(_status, _gallery.GalleryRefreshStatus);
            hint.Text = _gallery.FolderHint ?? "";
            hint.Visibility = Visible(hint.Text.Length > 0);
            retryLabel.Text = _gallery.RetryLabel;
            AutomationProperties.SetName(retry, retryLabel.Text);
            retry.Visibility = Visible(_gallery.CanRetryRefresh);
            choose.Visibility = Visible(_gallery.CanChooseFolder);
            libraryStatus.Visibility = Visible(_gallery.GalleryRefreshStatus is not null || _gallery.CanChooseFolder);
            Controls.ToolTipService.SetToolTip(refresh, _commands.RefreshDetails);
            AutomationProperties.SetHelpText(refresh, _commands.RefreshDetails);
        }
        clear.Visibility = Xaml.Visibility.Collapsed;
        UpdateCount();
        UpdateStatus();
        _gallery.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(MainViewModel.SelectedImage):
                    _list.SelectedItem = _gallery.SelectedImage;
                    if (_gallery.SelectedImage is { } selected)
                    {
                        _list.ScrollIntoView(selected);
                    }
                    break;
                case nameof(MainViewModel.PreviewPhoto):
                    SizeCaption();
                    ShowSelection();
                    break;
                case nameof(MainViewModel.SearchText):
                    clear.Visibility = Visible(_gallery.SearchText.Length > 0);
                    if (search.Text != _gallery.SearchText)
                    {
                        search.Text = _gallery.SearchText;
                    }
                    break;
                case nameof(MainViewModel.SelectedSource):
                    filter.SelectedIndex = (int)_gallery.SelectedSource;
                    break;
                case nameof(MainViewModel.ResultCount):
                case nameof(MainViewModel.TotalImageCount):
                    UpdateCount();
                    break;
                case nameof(MainViewModel.PhotoStatus):
                    Feedback(photoStatus, _gallery.PhotoStatus);
                    break;
                case nameof(MainViewModel.RefreshStatus):
                    UpdateStatus();
                    break;
            }
        };
        return grid;
    }

    private async void ShowSelection()
    {
        // A minimized window can still receive a new selection during a scheduled scan.
        var selected = _window.Visible ? _gallery.SelectedImage : null;
        var photo = _window.Visible ? _gallery.PreviewPhoto : null;
        var bing = selected?.BingDetails;
        _title.Text = selected?.DisplayName ?? "";
        _credit.Text = bing?.DisplayCredit ?? "";
        AutomationProperties.SetName(_preview.Image, selected?.DisplayName ?? "");
        _title.Visibility = Visible(selected is not null);
        _credit.Visibility = Visible(_credit.Text.Length > 0);
        _details.Visibility = Visible(photo is not null);
        _links.Items.Clear();
        if (bing?.AboutUrl is { } about)
        {
            _links.Items.Add(new Controls.MenuFlyoutItem
            { Text = "About this photo", Command = _gallery.OpenBingLinkCommand, CommandParameter = about });
        }
        if (bing?.ImageUrl is { } image)
        {
            _links.Items.Add(new Controls.MenuFlyoutItem
            { Text = "Open image on Bing", Command = _gallery.OpenBingLinkCommand, CommandParameter = image });
        }
        if (bing?.Copyright is not null)
        {
            _links.Items.Add(new Controls.MenuFlyoutItem
            { Text = "Copy copyright text", Command = _gallery.CopyBingCopyrightCommand });
        }
        _source.Visibility = Visible(_links.Items.Count > 0);
        _retry.Visibility = Xaml.Visibility.Collapsed;
        var date = selected is null ? "" : $"{selected.DisplayDate:D}\n";
        _details.Text = photo is null ? "" : date + "Loading preview…";
        if (photo is not null)
        {
            _gallery.SetPreviewReady(photo, false);
        }
        var thumbnail = photo is not null && _list.ContainerFromItem(photo) is Controls.ListViewItem
        { ContentTemplateRoot: Controls.StackPanel { Tag: WallpaperImage row } }
            ? row.ThumbnailFor(photo) : null;
        if (await _preview.LoadAsync(photo, thumbnail) && photo is not null)
        {
            var ready = _preview.Image.Source is not null;
            _gallery.SetPreviewReady(photo, ready);
            if (ready && thumbnail is null)
            {
                FadeIn(_preview.Image);
            }
            Feedback(_details, date + (_preview.Details ?? "Could not read this photo."));
            _retry.Visibility = Visible(!ready);
            if (!ready)
            {
                await _gallery.CheckSelectedFileAsync();
            }
        }
    }
}
