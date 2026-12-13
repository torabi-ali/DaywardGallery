using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using DaywardGallery.Infrastructure.Windows;

namespace DaywardGallery.Wallpapers;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _selectedFileTimer;
    private readonly DispatcherTimer _toastTimer;

    public MainWindow()
    {
        _selectedFileTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _selectedFileTimer.Tick += (_, _) => (DataContext as MainViewModel)?.CheckSelectedFile();
        _toastTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(8)
        };
        _toastTimer.Tick += (_, _) => HideToast();
        InitializeComponent();
        Title = WindowsInstallation.DisplayName;
    }

    private void WindowContentSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var (width, height) = (e.NewSize.Width, e.NewSize.Height);
        var grid = (Grid)sender;
        var compact = width + grid.Margin.Left * 2 < 520 || height + grid.Margin.Top * 2 < 320;
        grid.Margin = new Thickness(compact ? 8 : 16);
        TextElement.SetFontSize(RefreshFooter, width < 400 ? 12 : 14);
        RefreshStatusScroll.MaxHeight = height < 320 ? 38 : 60;

        // Reserve room for a 16:9 wallpaper and its caption and actions.
        const double detailsHeight = 120;
        const double aspectRatio = 16.0 / 9;
        var previewHeight = width / aspectRatio + detailsHeight;
        var stacked = width < 680 || height >= previewHeight;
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
    }

    private void PreviewSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Height < 220;
        PhotoTitle.FontSize = compact ? 16 : 20;
        Caption.MaxHeight = compact ? 24 : e.NewSize.Height < 360 ? 68 : 128;
        Caption.Margin = new Thickness(0, compact ? 4 : 10, 0, 0);
        Actions.Margin = new Thickness(0, compact ? 4 : 12, 0, 0);
        PhotoStatusScroll.MaxHeight = compact ? 20 : 48;
        var iconsOnly = e.NewSize.Width < 460;
        FolderLabel.Visibility = SourceLabel.Visibility = iconsOnly ? Visibility.Collapsed : Visibility.Visible;
        SourceIcon.Visibility = iconsOnly ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PreviewImageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        PreviewImage.Clip = new RectangleGeometry(new Rect(e.NewSize), 8, 8);
    }

    private void PhotoListScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ViewportHeight > 0 && DataContext is MainViewModel gallery)
        {
            gallery.UpdateViewport((int)e.VerticalOffset, (int)e.ViewportHeight);
        }
    }

    private void GalleryVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        _selectedFileTimer.IsEnabled = IsVisible;
        if (IsVisible)
        {
            (DataContext as MainViewModel)?.CheckSelectedFile();
        }
        else
        {
            HideToast();
        }
    }

    private void GalleryDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is MainViewModel previous)
        {
            previous.AnnounceFeedback -= Announce;
        }

        if (e.NewValue is MainViewModel current)
        {
            current.AnnounceFeedback += Announce;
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

            if (DataContext is MainViewModel { GalleryRefreshStatus: null })
            {
                ShowToast("Wallpapers checked.");
                return;
            }
        }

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
        _toastTimer.Start();
        AnnounceStatus(ToastText);
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        ToastPanel.Visibility = Visibility.Collapsed;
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

    private void OpenPhotoSource(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        }
    }
}
