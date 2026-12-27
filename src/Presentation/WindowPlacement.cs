using Microsoft.UI.Windowing;
using Windows.Foundation;
using Forms = System.Windows.Forms;
using Xaml = Microsoft.UI.Xaml;

namespace DaywardGallery.Presentation;

/// <summary>
/// Restores and tracks a WinUI window in monitor-relative units, preserving its normal bounds
/// while the window is maximized or minimized.
/// </summary>
internal sealed class WindowPlacement(Xaml.Window window, WindowLayout layout, string key = "MainWindow")
{
    private static readonly Size Minimum = new(320, 300);
    private readonly AppWindow _appWindow = window.AppWindow;
    private readonly OverlappedPresenter _presenter = (OverlappedPresenter)window.AppWindow.Presenter;
    private SavedWindow? _normal;
    private bool _maximized;
    private bool _tracking;
    private double _scale;

    internal IntPtr Handle { get; } = WinRT.Interop.WindowNative.GetWindowHandle(window);
    internal bool Minimized => _presenter.State == OverlappedPresenterState.Minimized;

    internal void Prepare(System.Drawing.Icon icon)
    {
        _appWindow.SetIcon(Microsoft.UI.Win32Interop.GetIconIdFromIcon(icon.Handle));
        window.SystemBackdrop = new Xaml.Media.MicaBackdrop();
        var saved = layout.Get(key) ?? new SavedWindow("", 0, 0, key == "MainWindow" ? 1060 : 640, 590, false);
        var screen = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == saved.Monitor)
            ?? Forms.Screen.FromPoint(Forms.Cursor.Position);
        WindowLayout.Place(Handle, screen, saved, Minimum);
        Capture();
        _maximized = saved.Maximized;
        _tracking = true;
        _appWindow.Changed += OnAppWindowChanged;
    }

    internal void StopTracking()
    {
        _tracking = false;
        _appWindow.Changed -= OnAppWindowChanged;
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs e)
    {
        // A pending change can arrive after the XAML window has closed.
        if (_tracking && (e.DidPositionChange || e.DidSizeChange || e.DidPresenterChange) && sender.IsVisible)
        {
            Capture();
        }
    }

    private void Capture()
    {
        var scale = WindowLayout.Scale(Handle);
        if (_scale != scale)
        {
            _scale = scale;
            _presenter.PreferredMinimumWidth = (int)Math.Round(Minimum.Width * scale);
            _presenter.PreferredMinimumHeight = (int)Math.Round(Minimum.Height * scale);
        }
        if (Minimized)
        {
            return;
        }
        _maximized = _presenter.State == OverlappedPresenterState.Maximized;
        if (_maximized)
        {
            return;
        }

        // Keep the last normal bounds while Windows reports minimized or maximized coordinates.
        var screen = Forms.Screen.FromHandle(Handle);
        var position = _appWindow.Position;
        var size = _appWindow.Size;
        _normal = SavedWindow.FromPixels(screen.DeviceName, screen.WorkingArea,
            new(position.X, position.Y, size.Width, size.Height), scale, false);
    }

    internal void Save()
    {
        Capture();
        if (_normal is not null)
        {
            layout.Store(key, _normal with { Maximized = _maximized });
        }
    }

    internal void Show()
    {
        var maximize = _maximized;
        if (Minimized)
        {
            _presenter.Restore();
        }
        EnsureVisible();
        if (maximize)
        {
            _presenter.Maximize();
        }
        window.Activate();
    }

    internal void EnsureVisible()
    {
        if (_presenter.State == OverlappedPresenterState.Restored)
        {
            Capture();
            if (_normal is not null)
            {
                WindowLayout.EnsureVisible(Handle, Forms.Screen.FromHandle(Handle), _normal, Minimum);
            }
        }
    }
}
