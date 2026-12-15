using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using DaywardGallery.Infrastructure.Windows;

namespace DaywardGallery.Wallpapers;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _selectedFileTimer;
    private readonly DispatcherTimer _toastTimer;
    private readonly MainViewModel _gallery;

    public MainWindow(MainViewModel gallery)
    {
        _gallery = gallery;
        _selectedFileTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _selectedFileTimer.Tick += (_, _) => _gallery.CheckSelectedFile();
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
        var maxLibraryWidth = Math.Clamp(width * 0.36, 260, 360);
        var libraryWidth = Math.Clamp(width - (height - detailsHeight) * aspectRatio - 16, 260, maxLibraryWidth);
        var fill = new GridLength(1, GridUnitType.Star);
        LibraryColumn.Width = stacked ? fill : new GridLength(libraryWidth);
        PreviewColumn.Width = stacked ? new GridLength(0) : fill;
        var minimumLibraryHeight = height < 420 ? 100 : 160;
        LibraryRow.Height = stacked ? new GridLength(Math.Max(minimumLibraryHeight, height - previewHeight - 8)) : fill;
        PreviewRow.Height = stacked ? fill : new GridLength(0);
        Grid.SetColumn(Preview, stacked ? 0 : 1);
        Grid.SetRow(Preview, stacked ? 1 : 0);
        Preview.Margin = stacked ? new Thickness(0, 8, 0, 0) : new Thickness(16, 0, 0, 0);

        // In a single column, use the heading space and leave both toolbar buttons uncovered.
        ToastPanel.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        ToastPanel.Margin = stacked ? new Thickness(0, 0, 76, 0) : new Thickness(8);
        ToastPanel.Padding = stacked ? new Thickness(8, 4, 8, 4) : new Thickness(12, 8, 12, 8);
        UpdateHeading();
    }

    private void PreviewSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Height < 220;
        PhotoTitle.FontSize = compact ? 16 : 20;
        Caption.MaxHeight = compact ? 24 : e.NewSize.Height < 360 ? 72 : 128;
        Caption.Margin = new Thickness(0, compact ? 4 : 10, 0, 0);
        Actions.Margin = new Thickness(0, compact ? 4 : 12, 0, 0);
        UpdatePhotoStatusHeight();

        // Keep AccessText active for Alt+D and Alt+P even when only the icons fit.
        var showFolder = e.NewSize.Width >= 380;
        var showSource = e.NewSize.Width >= 444;
        FolderLabel.Width = showFolder ? double.NaN : 0;
        FolderLabel.Margin = new Thickness(showFolder ? 8 : 0, 0, 0, 0);
        SourceLabel.Width = showSource ? double.NaN : 0;
        SourceIcon.Visibility = showSource ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PreviewImageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        PreviewImage.Clip = new RectangleGeometry(new Rect(e.NewSize), 8, 8);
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
        if (PhotoList.SelectedItem is { } selected)
        {
            PhotoList.ScrollIntoView(selected);
        }
    }

    private void GalleryVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        _selectedFileTimer.IsEnabled = IsVisible;
        if (IsVisible)
        {
            _gallery.CheckSelectedFile();
        }
        else
        {
            HideToast();
        }
    }

    private void Announce(GalleryFeedback feedback)
    {
        if (feedback == GalleryFeedback.WallpaperSet)
        {
            ShowToast("Wallpaper set.");
            return;
        }

        if (feedback == GalleryFeedback.BingCopyrightCopied)
        {
            ShowToast("Copyright text copied.");
            return;
        }

        if (feedback == GalleryFeedback.Refresh)
        {
            if (!IsActive)
            {
                return;
            }

            if (_gallery.GalleryRefreshStatus is null)
            {
                ShowToast("Wallpapers checked.");
                return;
            }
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
        UpdateHeading();
        _toastTimer.Start();
        AnnounceStatus(ToastText);
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        ToastPanel.Visibility = Visibility.Collapsed;
        UpdateHeading();
    }

    private void UpdateHeading() =>
        LibraryHeading.Visibility = Grid.GetColumn(Preview) == 0 && ToastPanel.Visibility == Visibility.Visible
            ? Visibility.Hidden : Visibility.Visible;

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
        PhotoStatusScroll.MaxHeight = _gallery.PreviewPhoto is null ? 160 : Preview.ActualHeight < 220 ? 20 : 48;

    private void OpenPhotoSource(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        }
    }
}
