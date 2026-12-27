using System.Runtime.InteropServices;
using Windows.Foundation;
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

    internal static SavedWindow FromPixels(string monitor, System.Drawing.Rectangle area,
        System.Drawing.Rectangle bounds, double scale, bool maximized) =>
        new(monitor, (bounds.Left - area.Left) / scale, (bounds.Top - area.Top) / scale,
            bounds.Width / scale, bounds.Height / scale, maximized);

    internal System.Drawing.Rectangle FitPixels(string monitor, System.Drawing.Rectangle area, Size minimum, double scale)
    {
        var bounds = Fit(monitor, new Size(area.Width / scale, area.Height / scale), minimum);
        return new(area.Left + (int)Math.Round(bounds.Left * scale), area.Top + (int)Math.Round(bounds.Top * scale),
            (int)Math.Round(bounds.Width * scale), (int)Math.Round(bounds.Height * scale));
    }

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

    internal static void EnsureVisible(IntPtr handle, Forms.Screen screen, SavedWindow current, Size minimum)
    {
        var scale = Scale(handle);
        var area = screen.WorkingArea;
        // Leave Windows Snap and intentionally spanning windows alone if the title bar is reachable.
        var fits = current.Width <= (area.Width / scale) + 16 && current.Height <= (area.Height / scale) + 16;
        if ((fits || Forms.Screen.AllScreens.Length > 1)
            && current.Top >= -12 && current.Top + 32 <= area.Height / scale
            && current.Left + current.Width >= 80 && current.Left + 80 <= area.Width / scale)
        {
            return;
        }

        Place(handle, screen, current, minimum);
    }

    /// <summary>
    /// Positions the window on the target monitor and accounts for DPI changes.
    /// </summary>
    internal static void Place(IntPtr handle, Forms.Screen screen, SavedWindow saved, Size minimum)
    {
        var area = screen.WorkingArea;
        var scale = Scale(handle);
        // Moving the HWND to another monitor can change the DPI during SetWindowPos.
        for (var pass = 0; pass < 2; pass++)
        {
            var bounds = saved.FitPixels(screen.DeviceName, area, minimum, scale);
            const uint noZOrderOrActivation = 0x0004 | 0x0010;
            SetWindowPos(handle, IntPtr.Zero, bounds.Left, bounds.Top, bounds.Width, bounds.Height, noZOrderOrActivation);
            var newScale = Scale(handle);
            if (newScale == scale)
            {
                break;
            }

            scale = newScale;
        }
    }

    internal static double Scale(IntPtr handle) => GetDpiForWindow(handle) / 96d;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr handle);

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
