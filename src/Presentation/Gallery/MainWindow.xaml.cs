using System.Windows.Automation;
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
    private UIElement? _previousFocus;
    private bool _singlePane;
    private bool _showList;
    private const double ZoomStep = 1.25;
    private const double MaxZoom = 8;
    private double _zoom = 1;
    private Vector _pan;
    private Point _dragPosition;
    private bool IsExpanded => BackButton.Visibility == Visibility.Visible;

    public MainWindow(MainViewModel gallery)
    {
        _gallery = gallery;
        _selectedFileTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _selectedFileTimer.Tick += (_, _) => _ = _gallery.CheckSelectedFileAsync();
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

    private void WindowContentSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var (width, height) = (e.NewSize.Width, e.NewSize.Height);
        var grid = (Grid)sender;
        var compact = width + grid.Margin.Left * 2 < 520 || height + grid.Margin.Top * 2 < 320;
        grid.Margin = new Thickness(compact ? 8 : 16);
        TextElement.SetFontSize(RefreshFooter, width < 400 ? 12 : 14);
    }

    private void GallerySizeChanged(object sender, SizeChangedEventArgs e)
    {
        var (width, height) = (e.NewSize.Width, e.NewSize.Height);
        // Reserve room for a 16:9 wallpaper and its caption and actions.
        const double detailsHeight = 120;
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

    private void ShowRefreshStatus(object sender, RoutedEventArgs e) =>
        MessageBox.Show(this, AutomationProperties.GetHelpText(StatusButton), "Refresh status",
            MessageBoxButton.OK, MessageBoxImage.Information);

    private void LibrarySizeChanged(object sender, SizeChangedEventArgs e) => UpdateHeading();

    private void SwitchView(object sender, RoutedEventArgs e)
    {
        _showList = !_showList;
        PositionPreview();
    }

    private void PositionPreview()
    {
        var canSwitch = _singlePane && !IsExpanded && PhotoList.SelectedItem is not null;
        var restoreFocus = SwitchViewButton.IsKeyboardFocused && !canSwitch;
        SwitchViewButton.Visibility = canSwitch ? Visibility.Visible : Visibility.Collapsed;
        SwitchViewButton.Content = _showList ? "Show photo" : "Show list";
        var top = canSwitch ? new Thickness(0, 36, 0, 0) : new Thickness(0);
        // Keep the virtualized list arranged at its current scroll position.
        Library.Margin = top;
        Library.Visibility = IsExpanded || (canSwitch && !_showList) ? Visibility.Hidden : Visibility.Visible;
        Preview.Visibility = PhotoList.SelectedItem is null || (canSwitch && _showList)
            ? Visibility.Collapsed : Visibility.Visible;
        var stacked = !LibraryRow.Height.IsStar;
        Grid.SetColumn(Preview, IsExpanded || stacked || _singlePane ? 0 : 1);
        Grid.SetRow(Preview, !IsExpanded && stacked ? 1 : 0);
        Grid.SetColumnSpan(Preview, IsExpanded ? 2 : 1);
        Grid.SetRowSpan(Preview, IsExpanded ? 2 : 1);
        Preview.Margin = IsExpanded || _singlePane ? top
            : stacked ? new Thickness(0, 8, 0, 0) : new Thickness(16, 0, 0, 0);
        ToastPanel.Margin = canSwitch ? new Thickness(112, 0, 0, 0)
            : stacked || _singlePane ? new Thickness(0, 0, 136, 0) : new Thickness(8);
        UpdateHeading();
        if (restoreFocus && (_showList || !ExpandButton.Focus()))
        {
            PhotoList.Focus();
        }
    }

    private void PhotoMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (IsExpanded && PanLimit.LengthSquared > 0)
        {
            _dragPosition = e.GetPosition(PhotoViewport);
            e.Handled = PhotoViewport.CaptureMouse();
        }
        else if (e.ClickCount == 2 && _zoom == 1)
        {
            if (IsExpanded)
            {
                BackToGallery(sender, e);
            }
            else
            {
                ExpandPhoto(sender, e);
            }
        }
    }

    private void ExpandPhoto(object sender, RoutedEventArgs e)
    {
        if (IsExpanded || PreviewImage.Source is null)
        {
            return;
        }

        _previousFocus = Keyboard.FocusedElement as UIElement;
        BackButton.Visibility = Visibility.Visible;
        BackButton.Focus();
        FitPhoto(sender, e);
        PhotoDetails.Visibility = Actions.Visibility = Visibility.Collapsed;
        PositionPreview();
        AnnounceStatus(PhotoPosition);
    }

    private void PhotoPositionUpdated(object sender, DataTransferEventArgs e)
    {
        if (IsExpanded)
        {
            AnnounceStatus(PhotoPosition);
        }
    }

    private void NavigationEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is Button { IsEnabled: false, IsKeyboardFocused: true })
        {
            BackButton.Focus();
        }
    }

    private void ResultCountUpdated(object sender, DataTransferEventArgs e)
    {
        if (!_gallery.IsRefreshing || _gallery.SearchText.Length > 0 ||
            _gallery.SelectedSource != MainViewModel.PhotoSource.All)
        {
            AnnounceStatus((TextBlock)sender);
        }
    }

    private void ClearSearch(object sender, RoutedEventArgs e)
    {
        PhotoSearch.Clear();
        PhotoSearch.Focus();
    }

    private void GalleryPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && _gallery.TotalImageCount > 0)
        {
            if (IsExpanded)
            {
                BackToGallery(sender, e);
            }
            _showList = true;
            PositionPreview();
            PhotoSearch.Focus();
            PhotoSearch.SelectAll();
            e.Handled = true;
            return;
        }

        if (!IsExpanded)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            BackToGallery(sender, e);
            return;
        }

        if (Preview.IsKeyboardFocusWithin && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = HandleViewerKey(e.Key);
        }
    }

    internal bool HandleViewerKey(Key key)
    {
        if (_zoom == 1 && key is Key.Left or Key.Right)
        {
            var command = key == Key.Left ? _gallery.PreviousPhotoCommand : _gallery.NextPhotoCommand;
            if (command.CanExecute(null))
            {
                command.Execute(null);
            }
            return true;
        }

        return PanPhoto(key);
    }

    internal bool PanPhoto(Key key)
    {
        var limit = PanLimit;
        var offset = key switch
        {
            Key.Left when limit.X > 0 => new Vector(48, 0),
            Key.Right when limit.X > 0 => new Vector(-48, 0),
            Key.Up when limit.Y > 0 => new Vector(0, 48),
            Key.Down when limit.Y > 0 => new Vector(0, -48),
            _ => default
        };
        if (offset == default)
        {
            return false;
        }

        PanTo(_pan + offset);
        return true;
    }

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

    private void RetryPreview(object sender, RoutedEventArgs e)
    {
        if (IsExpanded)
        {
            BackButton.Focus();
        }
        else if (_singlePane)
        {
            SwitchViewButton.Focus();
        }
        else
        {
            PhotoList.Focus();
        }
        PreviewImage.Reload();
    }

    private void PreviewPhotoChanged(object? sender, EventArgs e)
    {
        if (!IsExpanded)
        {
            return;
        }

        if (PreviewImage.Photo is null)
        {
            BackToGallery(this, e);
        }
        else
        {
            FitPhoto(this, e);
        }
    }

    private void BackToGallery(object sender, EventArgs e)
    {
        FitPhoto(sender, e);
        BackButton.Visibility = Visibility.Collapsed;
        PhotoDetails.Visibility = Actions.Visibility = Visibility.Visible;
        _showList = _singlePane;
        PositionPreview();
        if (PhotoList.SelectedItem is { } selected)
        {
            PhotoList.ScrollIntoView(selected);
        }
        if (_singlePane || _previousFocus is ListBoxItem || _previousFocus?.Focus() != true)
        {
            if (PhotoList.SelectedIndex >= 0)
            {
                PhotoList.UpdateLayout();
            }
            if (PhotoList.ItemContainerGenerator.ContainerFromIndex(PhotoList.SelectedIndex) is ListBoxItem row)
            {
                row.Focus();
            }
            else
            {
                PhotoList.Focus();
            }
        }
        _previousFocus = null;
    }

    private void PreviewSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Height < 260;
        PhotoTitle.FontSize = compact ? 16 : 20;
        Caption.MaxHeight = compact ? 24 : e.NewSize.Height < 360 ? 72 : 128;
        PhotoDetails.Margin = new Thickness(0, compact ? 4 : 10, 0, 0);
        PositionLabel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        Actions.Margin = new Thickness(0, compact ? 4 : 12, 0, 0);
        UpdatePhotoStatusHeight();

        // Keep access keys active even when only the icons fit.
        static void SetLabel(AccessText label, bool visible)
        {
            label.Width = visible ? double.NaN : 0;
            label.Margin = new Thickness(visible ? 8 : 0, 0, 0, 0);
        }

        SetLabel(ExpandLabel, e.NewSize.Width >= 380);
        SetLabel(FolderLabel, e.NewSize.Width >= 380);
        SetLabel(ViewerWallpaperLabel, e.NewSize.Width >= 420);
        var showSource = e.NewSize.Width >= 444;
        SourceLabel.Width = showSource ? double.NaN : 0;
        SourceChevron.Visibility = showSource ? Visibility.Visible : Visibility.Collapsed;
        MoreIcon.Visibility = showSource ? Visibility.Collapsed : Visibility.Visible;
        var sourceName = showSource ? "Photo source" : "More photo source actions";
        AutomationProperties.SetName(PhotoSourceButton, sourceName);
        PhotoSourceButton.ToolTip = $"{sourceName} (Alt+P)";
    }

    private void PreviewImageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_zoom == 1)
        {
            PreviewImage.Clip = new RectangleGeometry(new Rect(e.NewSize), 8, 8);
        }
        else
        {
            PanTo(_pan);
        }
    }

    private void ViewportSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_zoom > 1)
        {
            PanTo(_pan);
        }
    }

    private void ZoomIn(object sender, RoutedEventArgs e) => ZoomBy(ZoomStep, default);

    private void ZoomOut(object sender, RoutedEventArgs e) => ZoomBy(1 / ZoomStep, default);

    private void FitPhoto(object sender, EventArgs e)
    {
        SetZoom(1, default);
    }

    private void PhotoMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (IsExpanded && Keyboard.Modifiers == ModifierKeys.Control)
        {
            var center = new Point(PhotoViewport.ActualWidth / 2, PhotoViewport.ActualHeight / 2);
            ZoomBy(Math.Pow(ZoomStep, e.Delta / 120.0), e.GetPosition(PhotoViewport) - center);
            e.Handled = true;
        }
    }

    private void ZoomBy(double factor, Vector anchor)
    {
        // Reverse wheel steps can leave a small rounding error at Fit.
        var zoom = _zoom * factor;
        SetZoom(zoom < 1.000001 ? 1 : Math.Min(zoom, MaxZoom), anchor);
    }

    private void SetZoom(double zoom, Vector anchor)
    {
        var previous = _zoom;
        _zoom = zoom;
        if (zoom == MaxZoom && ZoomInButton.IsKeyboardFocused)
        {
            ZoomOutButton.Focus();
        }
        ZoomInButton.IsEnabled = zoom < MaxZoom;
        if (zoom == 1 && (ZoomOutButton.IsKeyboardFocused || FitButton.IsKeyboardFocused))
        {
            ZoomInButton.Focus();
        }
        ZoomOutButton.IsEnabled = FitButton.IsEnabled = zoom > 1;
        ZoomLevel.Text = $"{zoom:0.##}× Fit";
        if (previous != zoom)
        {
            AnnounceStatus(ZoomLevel);
        }
        // A scaled corner clip would hide photo details even at maximum zoom.
        PreviewImage.Clip = zoom == 1 ? new RectangleGeometry(new Rect(PreviewImage.RenderSize), 8, 8) : null;
        // Keep the image point under the pointer stationary until an edge is reached.
        PanTo(anchor + (_pan - anchor) * (_zoom / previous));
    }

    private Vector PanLimit => _zoom == 1 ? default : new(
        Math.Max(0, (PreviewImage.ActualWidth * _zoom - PhotoViewport.ActualWidth) / 2),
        Math.Max(0, (PreviewImage.ActualHeight * _zoom - PhotoViewport.ActualHeight) / 2));

    private void PanTo(Vector offset)
    {
        var limit = PanLimit;
        _pan = new Vector(Math.Clamp(offset.X, -limit.X, limit.X), Math.Clamp(offset.Y, -limit.Y, limit.Y));
        PreviewImage.RenderTransform = new MatrixTransform(_zoom, 0, 0, _zoom, _pan.X, _pan.Y);
        var canPan = limit.LengthSquared > 0;
        PhotoViewport.Cursor = canPan ? Cursors.Hand : null;
        if (!canPan && PhotoViewport.IsMouseCaptured)
        {
            PhotoViewport.ReleaseMouseCapture();
        }
    }

    private void PhotoMouseMove(object sender, MouseEventArgs e)
    {
        if (PhotoViewport.IsMouseCaptured)
        {
            var position = e.GetPosition(PhotoViewport);
            PanTo(_pan + (position - _dragPosition));
            _dragPosition = position;
        }
    }

    private void PhotoMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (PhotoViewport.IsMouseCaptured)
        {
            PhotoViewport.ReleaseMouseCapture();
        }
    }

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

    private void PhotoSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        PositionPreview();
        if (PhotoList.SelectedItem is { } selected)
        {
            PhotoList.ScrollIntoView(selected);
        }
    }

    private async void GalleryVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        _selectedFileTimer.IsEnabled = IsVisible;
        if (IsVisible)
        {
            await _gallery.CheckSelectedFileAsync();
        }
        else
        {
            _gallery.InvalidateFileCheck();
            HideToast();
        }
    }

    internal bool CanShowToast => IsActive && IsVisible && WindowState != WindowState.Minimized;

    private void Announce(GalleryFeedback feedback)
    {
        if (feedback == GalleryFeedback.Refresh && !CanShowToast)
        {
            return;
        }

        HideToast();
        AnnounceStatus(feedback == GalleryFeedback.Photo ? PhotoFeedback : RefreshFeedback);
    }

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

    private void HideToast()
    {
        _toastTimer.Stop();
        GalleryFade.Stop(ToastPanel);
        ToastPanel.Visibility = Visibility.Collapsed;
        UpdateHeading();
    }

    private void UpdateHeading()
    {
        var width = Library.ActualWidth;
        var toastInHeading = (!LibraryRow.Height.IsStar || (_singlePane && PhotoList.SelectedItem is null))
            && ToastPanel.Visibility == Visibility.Visible;
        LibraryHeading.Visibility = toastInHeading ? Visibility.Hidden : Visibility.Visible;
        var labels = width >= 320 && !toastInHeading;
        RefreshLabel.Visibility = SettingsLabel.Visibility = StatusLabel.Visibility =
            labels ? Visibility.Visible : Visibility.Collapsed;
        LibraryLabel.Visibility = labels && width < 440 ? Visibility.Collapsed : Visibility.Visible;
        LibraryLabel.FontSize = width < 300 ? 16 : 20;
    }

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

    private void CaptionImageChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        ((ScrollViewer)sender).ScrollToTop();
    }

    private void PhotoStatusChanged(object sender, DataTransferEventArgs e)
    {
        UpdatePhotoStatusHeight();
        PhotoStatusScroll.ScrollToTop();
    }

    private void UpdatePhotoStatusHeight() =>
        PhotoStatusScroll.MaxHeight = _gallery.PreviewPhoto is null ? 160 : Preview.ActualHeight < 260 ? 20 : 48;

    private void OpenPhotoSource(object sender, RoutedEventArgs e)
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
