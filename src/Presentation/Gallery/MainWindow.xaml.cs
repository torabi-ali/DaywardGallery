using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace DaywardGallery.Presentation.Gallery;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _selectedFileTimer;
    private readonly DispatcherTimer _toastTimer;
    private readonly MainViewModel _gallery;
    private bool _singlePane;
    private bool _showList;

    /// <summary>
    /// Binds the gallery and initializes file polling and notification timers.
    /// </summary>
    public MainWindow(MainViewModel gallery)
    {
        _gallery = gallery;
        _selectedFileTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _selectedFileTimer.Tick += (_, _) => _ = CheckGalleryAsync();
        _toastTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(8)
        };
        _toastTimer.Tick += (_, _) => HideToast();
        InitializeComponent();
        DataContext = gallery;
        gallery.AnnounceFeedback += Announce;
        Title = WindowsInstallation.DisplayName;
    }

    /// <summary>
    /// Adjusts margins and footer text for small windows.
    /// </summary>
    private void WindowContentSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var (width, height) = (e.NewSize.Width, e.NewSize.Height);
        var grid = (Grid)sender;
        var compact = width + grid.Margin.Left * 2 < 520 || height + grid.Margin.Top * 2 < 320;
        grid.Margin = new Thickness(compact ? 8 : 16);
        TextElement.SetFontSize(RefreshFooter, width < 400 ? 12 : 14);
    }

    /// <summary>
    /// Chooses a side-by-side, stacked, or single-pane layout for the available space.
    /// </summary>
    private void GallerySizeChanged(object sender, SizeChangedEventArgs e)
    {
        var (width, height) = (e.NewSize.Width, e.NewSize.Height);
        // Allow for the title, two lines of credit and date, and the action row.
        const double detailsHeight = 132;
        const double aspectRatio = 16.0 / 9;
        var previewHeight = width / aspectRatio + detailsHeight;
        // Stack when two columns cannot fit, or there is room above the preview for two full rows.
        var stacked = width < 580 || height >= previewHeight + 168;
        // Allow for the library toolbar, one full row, and the preview with its actions.
        var singlePane = stacked && height < 376;
        if (singlePane && !_singlePane)
        {
            _showList = Library.IsKeyboardFocusWithin;
        }
        _singlePane = singlePane;
        var maxLibraryWidth = Math.Clamp(width * 0.36, 260, 360);
        var libraryWidth = Math.Clamp(width - (height - detailsHeight) * aspectRatio - 16, 260, maxLibraryWidth);
        var fill = new GridLength(1, GridUnitType.Star);
        LibraryColumn.Width = stacked ? fill : new GridLength(libraryWidth);
        PreviewColumn.Width = stacked ? new GridLength(0) : fill;
        var minimumLibraryHeight = height < 420 ? 180 : 196;
        // A half-pixel row can make the rounded grid alternate between two heights on resize.
        var scale = VisualTreeHelper.GetDpi((Visual)sender).DpiScaleY;
        var libraryHeight = Math.Max(minimumLibraryHeight, height - previewHeight - 8);
        LibraryRow.Height = stacked && !singlePane
            ? new GridLength(Math.Round(libraryHeight * scale) / scale) : fill;
        PreviewRow.Height = stacked && !singlePane ? fill : new GridLength(0);
        PositionPreview();

        // In a single column, use the heading space and leave both toolbar buttons uncovered.
        ToastPanel.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        ToastPanel.Padding = stacked ? new Thickness(8, 4, 8, 4) : new Thickness(12, 8, 12, 8);
    }

    /// <summary>
    /// Refits the heading when the library width changes.
    /// </summary>
    private void LibrarySizeChanged(object sender, SizeChangedEventArgs e) => UpdateHeading();

    /// <summary>
    /// Toggles between the list and photo in single-pane mode.
    /// </summary>
    private void SwitchView(object sender, RoutedEventArgs e)
    {
        _showList = !_showList;
        PositionPreview();
    }

    /// <summary>
    /// Places the preview and updates pane visibility and keyboard focus.
    /// </summary>
    private void PositionPreview()
    {
        var canSwitch = _singlePane && PhotoList.SelectedItem is not null;
        var restoreFocus = SwitchViewButton.IsKeyboardFocused && !canSwitch;
        SwitchViewButton.Visibility = canSwitch ? Visibility.Visible : Visibility.Collapsed;
        SwitchViewButton.Content = _showList ? "Show photo" : "Show list";
        var top = canSwitch ? new Thickness(0, 36, 0, 0) : new Thickness(0);
        // Keep the virtualized list arranged at its current scroll position.
        Library.Margin = top;
        Library.Visibility = canSwitch && !_showList ? Visibility.Hidden : Visibility.Visible;
        Preview.Visibility = PhotoList.SelectedItem is null || (canSwitch && _showList)
            ? Visibility.Collapsed : Visibility.Visible;
        var stacked = !LibraryRow.Height.IsStar;
        Grid.SetColumn(Preview, stacked || _singlePane ? 0 : 1);
        Grid.SetRow(Preview, stacked ? 1 : 0);
        Preview.Margin = _singlePane ? top
            : stacked ? new Thickness(0, 8, 0, 0) : new Thickness(16, 0, 0, 0);
        ToastPanel.Margin = canSwitch ? new Thickness(112, 0, 0, 0)
            : stacked || _singlePane ? new Thickness(0, 0, 136, 0) : new Thickness(8);
        UpdateHeading();
        if (restoreFocus)
        {
            PhotoList.Focus();
        }
    }

    /// <summary>
    /// Announces changes to the number of matching photos.
    /// </summary>
    private void ResultCountUpdated(object sender, DataTransferEventArgs e)
    {
        if (!_gallery.IsRefreshing || _gallery.SearchText.Length > 0 ||
            _gallery.SelectedSource != MainViewModel.PhotoSource.All)
        {
            AnnounceStatus((TextBlock)sender);
        }
    }

    /// <summary>
    /// Clears the query and returns focus to the search box.
    /// </summary>
    private void ClearSearch(object sender, RoutedEventArgs e)
    {
        PhotoSearch.Clear();
        PhotoSearch.Focus();
    }

    /// <summary>
    /// Focuses photo search when the user presses Ctrl+F.
    /// </summary>
    private void GalleryPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && _gallery.TotalImageCount > 0)
        {
            _showList = true;
            PositionPreview();
            PhotoSearch.Focus();
            PhotoSearch.SelectAll();
            e.Handled = true;
        }
    }

    /// <summary>
    /// Updates wallpaper availability after the selected preview loads or fails.
    /// </summary>
    private async void PreviewLoadChanged(object? sender, EventArgs e)
    {
        if (PreviewImage.Photo is { } photo)
        {
            _gallery.SetPreviewReady(photo, PreviewImage.Source is not null);
            if (IsVisible && PreviewImage.LoadFailed && photo == _gallery.PreviewPhoto)
            {
                await _gallery.CheckSelectedFileAsync();
                if (photo == _gallery.PreviewPhoto && PreviewImage.LoadFailed && IsVisible)
                {
                    AnnounceStatus(PreviewError);
                }
            }
        }
    }

    /// <summary>
    /// Requests another load of the selected photo.
    /// </summary>
    private void RetryPreview(object sender, RoutedEventArgs e)
    {
        if (_singlePane)
        {
            SwitchViewButton.Focus();
        }
        else
        {
            PhotoList.Focus();
        }
        PreviewImage.Reload();
    }

    /// <summary>
    /// Fits the title, caption, status, and controls to the preview height.
    /// </summary>
    private void PreviewSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Height < 260;
        PhotoTitle.FontSize = compact ? 16 : 20;
        Caption.MaxHeight = compact ? 24 : e.NewSize.Height < 360 ? 72 : 128;
        PhotoDetails.Margin = new Thickness(0, compact ? 4 : 10, 0, 0);
        ActionRow.Margin = new Thickness(0, compact ? 4 : 12, 0, 0);
        UpdatePhotoStatusHeight();
    }

    /// <summary>
    /// Shows file details only when they fit beside the photo actions.
    /// </summary>
    private void FileDetailsSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Keep measuring the text while hidden so it can reappear when it fits.
        var available = ActionRow.ActualWidth - Actions.ActualWidth - PhotoFileDetails.Margin.Left;
        PhotoFileDetails.Visibility = PhotoFileDetails.ActualWidth <= available && PhotoFileDetails.Text.Length > 0
            ? Visibility.Visible : Visibility.Hidden;
    }

    /// <summary>
    /// Resizes the rounded clipping area around the photo.
    /// </summary>
    private void ViewportSizeChanged(object sender, SizeChangedEventArgs e)
    {
        PhotoViewport.Clip = new RectangleGeometry(new Rect(e.NewSize), 8, 8);
    }

    /// <summary>
    /// Reports the visible rows so the gallery can load more results.
    /// </summary>
    private void PhotoListScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ViewportHeight > 0 && e.OriginalSource is ScrollViewer viewer)
        {
            var count = PhotoList.Items.Count;
            _gallery.UpdateViewport((int)e.VerticalOffset, (int)e.ViewportHeight);

            // Keep a visible selection on screen when the list shrinks, without undoing a scroll.
            var end = e.VerticalOffset + e.ViewportHeight;
            var previousEnd = end - e.VerticalChange - e.ViewportHeightChange;
            if (e.ViewportHeightChange < 0 && PhotoList.SelectedIndex >= end
                && PhotoList.SelectedIndex <= previousEnd)
            {
                PhotoList.ScrollIntoView(PhotoList.SelectedItem);
            }
            else if (PhotoList.Items.Count > count)
            {
                // Appending a page can move the virtualized list past the row that triggered it.
                viewer.ScrollToVerticalOffset(e.VerticalOffset);
            }
        }
    }

    /// <summary>
    /// Updates the preview layout and brings the selected row into view.
    /// </summary>
    private void PhotoSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        PositionPreview();
        if (PhotoList.SelectedItem is { } selected)
        {
            PhotoList.ScrollIntoView(selected);
        }
    }

    /// <summary>
    /// Refreshes calendar labels and checks the selected file.
    /// </summary>
    private Task CheckGalleryAsync()
    {
        _gallery.UpdateToday(DateTime.Today);
        return _gallery.CheckSelectedFileAsync();
    }

    /// <summary>
    /// Starts or stops file polling as the gallery appears or hides.
    /// </summary>
    private async void GalleryVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        _selectedFileTimer.IsEnabled = IsVisible;
        if (IsVisible)
        {
            await CheckGalleryAsync();
        }
        else
        {
            _gallery.InvalidateFileCheck();
            HideToast();
        }
    }

    internal bool CanShowToast => IsActive && IsVisible && WindowState != WindowState.Minimized;

    /// <summary>
    /// Directs screen readers to the current photo or refresh feedback.
    /// </summary>
    private void Announce(GalleryFeedback feedback)
    {
        if (feedback == GalleryFeedback.Refresh && !CanShowToast)
        {
            return;
        }

        HideToast();
        AnnounceStatus(feedback == GalleryFeedback.Photo ? PhotoFeedback : RefreshFeedback);
    }

    /// <summary>
    /// Displays a temporary gallery message and restarts its dismissal timer.
    /// </summary>
    internal void ShowToast(string message)
    {
        if (!IsVisible)
        {
            return;
        }

        _toastTimer.Stop();
        ToastText.Text = message;
        ToastPanel.Visibility = Visibility.Visible;
        GalleryFade.Start(ToastPanel);
        UpdateHeading();
        _toastTimer.Start();
        AnnounceStatus(ToastText);
    }

    /// <summary>
    /// Dismisses the message and restores the gallery heading.
    /// </summary>
    private void HideToast()
    {
        _toastTimer.Stop();
        GalleryFade.Stop(ToastPanel);
        ToastPanel.Visibility = Visibility.Collapsed;
        UpdateHeading();
    }

    /// <summary>
    /// Sizes the library label and hides it when a message occupies the heading.
    /// </summary>
    private void UpdateHeading()
    {
        var width = Library.ActualWidth;
        var toastInHeading = (!LibraryRow.Height.IsStar || (_singlePane && PhotoList.SelectedItem is null))
            && ToastPanel.Visibility == Visibility.Visible;
        LibraryHeading.Visibility = toastInHeading ? Visibility.Hidden : Visibility.Visible;
        LibraryLabel.FontSize = width < 300 ? 16 : 20;
    }

    /// <summary>
    /// Signals screen readers after the visible status text has updated.
    /// </summary>
    private void AnnounceStatus(TextBlock status)
    {
        // Wait for the text binding to update before a screen reader queries the live region.
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (status.IsVisible)
            {
                UIElementAutomationPeer.CreatePeerForElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// Scrolls to the start of the caption for a newly selected photo.
    /// </summary>
    private void CaptionImageChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        ((ScrollViewer)sender).ScrollToTop();
    }

    /// <summary>
    /// Resizes the photo status area and shows the start of the new message.
    /// </summary>
    private void PhotoStatusChanged(object sender, DataTransferEventArgs e)
    {
        UpdatePhotoStatusHeight();
        PhotoStatusScroll.ScrollToTop();
    }

    /// <summary>
    /// Limits status height according to preview space and photo availability.
    /// </summary>
    private void UpdatePhotoStatusHeight() =>
        PhotoStatusScroll.MaxHeight = _gallery.PreviewPhoto is null ? 160 : Preview.ActualHeight < 260 ? 20 : 48;

    /// <summary>
    /// Applies the selected photo source and returns focus to search.
    /// </summary>
    private void SelectSource(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is MenuItem { Header: MainViewModel.PhotoSource source })
        {
            _gallery.SelectedSource = source;
            PhotoSearch.Focus();
        }
    }

    /// <summary>
    /// Opens the button's context menu and preserves keyboard focus for dismissal.
    /// </summary>
    private void OpenMenu(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            // WPF restores the previous keyboard focus when Escape closes the menu.
            button.Focus();
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        }
    }
}
