using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace DaywardGallery.Infrastructure.Windows;

// Coordinates are in WPF units relative to the monitor's work area, excluding the taskbar.
/// <summary>
/// Records window bounds relative to a monitor's work area.
/// </summary>
internal sealed record SavedWindow(string Monitor, double Left, double Top, double Width, double Height, bool Maximized)
{
    internal bool IsValid => !string.IsNullOrEmpty(Monitor) && double.IsFinite(Left) && double.IsFinite(Top)
        && double.IsFinite(Width) && Width > 0 && double.IsFinite(Height) && Height > 0;

    /// <summary>
    /// Fits saved bounds to the work area and centers the window if its monitor is missing.
    /// </summary>
    internal Rect Fit(string monitor, Size workArea, Size minimum)
    {
        var width = Math.Min(workArea.Width, Math.Max(minimum.Width, Width));
        var height = Math.Min(workArea.Height, Math.Max(minimum.Height, Height));
        var sameMonitor = Monitor == monitor;
        var left = sameMonitor ? Math.Clamp(Left, 0, workArea.Width - width) : (workArea.Width - width) / 2;
        var top = sameMonitor ? Math.Clamp(Top, 0, workArea.Height - height) : (workArea.Height - height) / 2;
        return new Rect(left, top, width, height);
    }
}

/// <summary>
/// Loads saved window positions from the specified layout file.
/// </summary>
internal sealed class WindowLayout(string path, ILogger logger)
{
    private readonly Dictionary<string, SavedWindow> _windows = Read(path, logger);

    /// <summary>
    /// Restores a window's placement and arranges to save it on close.
    /// </summary>
    internal void Prepare(Window window)
    {
        var interop = new WindowInteropHelper(window);
        if (interop.Handle != IntPtr.Zero)
        {
            EnsureVisible(window);
            return;
        }

        var handle = interop.EnsureHandle();
        var saved = Get(window.GetType().Name) ?? new SavedWindow("", 0, 0, window.Width, window.Height, false);
        var screen = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == saved.Monitor)
            ?? Forms.Screen.FromPoint(Forms.Cursor.Position);
        Place(window, handle, screen, saved);
        if (saved.Maximized)
        {
            window.WindowState = WindowState.Maximized;
        }

        window.Closing += (_, _) => Save(window);
    }

    /// <summary>
    /// Records the window's current placement for the next session.
    /// </summary>
    internal void Save(Window window)
    {
        if (!window.IsVisible || window.RestoreBounds.IsEmpty)
        {
            return;
        }

        var screen = Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle);
        Store(window.GetType().Name, Capture(window, screen));
    }

    /// <summary>
    /// Moves the window back on screen if its title bar is unreachable.
    /// </summary>
    internal static void EnsureVisible(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero || window.WindowState != WindowState.Normal || window.RestoreBounds.IsEmpty)
        {
            return;
        }

        var screen = Forms.Screen.FromHandle(handle);
        var current = Capture(window, screen);
        var scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        var area = screen.WorkingArea;
        // Leave Windows Snap and intentionally spanning windows alone if the title bar is reachable.
        var fits = current.Width <= (area.Width / scale) + 16 && current.Height <= (area.Height / scale) + 16;
        if ((fits || Forms.Screen.AllScreens.Length > 1)
            && current.Top >= -12 && current.Top + 32 <= area.Height / scale
            && current.Left + current.Width >= 80 && current.Left + 80 <= area.Width / scale)
        {
            return;
        }

        Place(window, handle, screen, current);
    }

    /// <summary>
    /// Converts window bounds to offsets from the monitor's work area.
    /// </summary>
    private static SavedWindow Capture(Window window, Forms.Screen screen)
    {
        var scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        var area = screen.WorkingArea;
        var bounds = window.RestoreBounds;
        return new SavedWindow(screen.DeviceName, bounds.Left - area.Left / scale, bounds.Top - area.Top / scale,
            bounds.Width, bounds.Height, window.WindowState == WindowState.Maximized);
    }

    /// <summary>
    /// Positions the window on the target monitor and accounts for DPI changes.
    /// </summary>
    private static void Place(Window window, IntPtr handle, Forms.Screen screen, SavedWindow saved)
    {
        var area = screen.WorkingArea;
        var minimum = new Size(window.MinWidth, window.MinHeight);
        var scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        // Moving the HWND to another monitor can change the DPI during SetWindowPos.
        for (var pass = 0; pass < 2; pass++)
        {
            var bounds = saved.Fit(screen.DeviceName, new Size(area.Width / scale, area.Height / scale), minimum);
            const uint noZOrderOrActivation = 0x0004 | 0x0010;
            SetWindowPos(handle, IntPtr.Zero, area.Left + (int)Math.Round(bounds.Left * scale),
                area.Top + (int)Math.Round(bounds.Top * scale), (int)Math.Round(bounds.Width * scale),
                (int)Math.Round(bounds.Height * scale), noZOrderOrActivation);
            var newScale = VisualTreeHelper.GetDpi(window).DpiScaleX;
            if (newScale == scale)
            {
                break;
            }

            scale = newScale;
        }
    }

    /// <summary>
    /// Looks up the last saved placement for a named window.
    /// </summary>
    internal SavedWindow? Get(string name) => _windows.GetValueOrDefault(name);

    /// <summary>
    /// Updates the in-memory placement and attempts to persist the layout.
    /// </summary>
    internal void Store(string name, SavedWindow saved)
    {
        if (!saved.IsValid || Get(name) == saved)
        {
            return;
        }

        _windows[name] = saved;
        try
        {
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(_windows));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not save the window layout.");
        }
    }

    /// <summary>
    /// Loads valid placements and falls back to an empty layout if the file is unreadable.
    /// </summary>
    private static Dictionary<string, SavedWindow> Read(string path, ILogger logger)
    {
        try
        {
            if (!File.Exists(path))
            {
                return [];
            }

            var saved = JsonSerializer.Deserialize<Dictionary<string, SavedWindow>>(File.ReadAllText(path));
            return saved?.Where(pair => pair.Value is { IsValid: true }).ToDictionary() ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(ex, "Could not read the window layout.");
            return [];
        }
    }

    /// <summary>
    /// Moves and sizes a native window using screen coordinates.
    /// </summary>
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr insertAfter, int x, int y, int width, int height,
        uint flags);
}
