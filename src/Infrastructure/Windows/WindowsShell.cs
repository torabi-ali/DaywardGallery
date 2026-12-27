using System.Diagnostics;
using DaywardGallery.Presentation;

namespace DaywardGallery.Infrastructure.Windows;

internal static class WindowsShell
{
    internal static void Open(string target)
    {
        using var process = Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
    }

    internal static async Task OpenWallpapersFolderAsync(string path, ILogger logger,
        INotificationService notifications, CancellationToken token)
    {
        var exists = await Task.Run(() => Directory.Exists(path));
        if (token.IsCancellationRequested)
        {
            return;
        }
        if (!exists)
        {
            logger.LogWarning("Cannot open the unavailable wallpaper folder {WallpaperPath}.", path);
            notifications.Show("Wallpaper folder unavailable. Choose a folder in Settings.",
                warning: true);
            return;
        }

        try
        {
            Open(path);
        }
        catch (Win32Exception ex)
        {
            logger.LogWarning(ex,
                "Could not open the wallpaper folder {WallpaperPath}. {FailureReason}", path, ex.Message);
            notifications.Show("Could not open the wallpaper folder. Try again from the tray menu.", warning: true);
        }
    }
}
