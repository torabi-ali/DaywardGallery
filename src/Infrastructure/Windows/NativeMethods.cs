using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DaywardGallery.Infrastructure.Windows;

public static partial class NativeMethods
{
    internal const string SignInArgument = "--sign-in";
    private const string StartupRegistryKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const int SPI_SETDESKWALLPAPER = 20;
    private const int SPIF_UPDATEINIFILE = 0x01;
    private const int SPIF_SENDWININICHANGE = 0x02;
    private const uint COINIT_MULTITHREADED = 0;

    private static string StartupValueName => Assembly.GetExecutingAssembly().GetName().Name
        ?? throw new InvalidOperationException("The application assembly has no name.");

    public enum WallpaperStyle
    {
        Center = 0,
        Tile = 1,
        Stretch = 2,
        Fit = 3,
        Fill = 4,
        Span = 5
    }

    /// <summary>
    /// Sets the desktop image with the requested style and optional tiling.
    /// </summary>
    public static void SetWallpaper(string wallpaper, WallpaperStyle wallpaperStyle = WallpaperStyle.Fill,
        bool tileWallpaper = false) =>
        SetDesktopWallpaper(wallpaper, tileWallpaper ? WallpaperStyle.Tile : wallpaperStyle);

    /// <summary>
    /// Applies an existing image and preserves the Windows position when none is specified.
    /// </summary>
    internal static void SetDesktopWallpaper(string wallpaper, WallpaperStyle? position)
    {
        if (!File.Exists(wallpaper))
        {
            throw new FileNotFoundException("The selected wallpaper file is unavailable.", wallpaper);
        }

        // Passes the selected file to the Windows wallpaper API.
        void Apply() => ApplyDesktopWallpaper(wallpaper, SystemParametersInfo);
        if (position is null)
        {
            Apply();
            return;
        }

        using var registryKey = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", true)
            ?? throw new IOException("The Windows desktop registry key is unavailable.");
        ApplyWithPosition(position.Value, registryKey.GetValue, (name, value) =>
        {
            if (value is null)
            {
                registryKey.DeleteValue(name, throwOnMissingValue: false);
            }
            else
            {
                registryKey.SetValue(name, value);
            }
        }, Apply);
    }

    /// <summary>
    /// Changes the wallpaper position and restores the previous values if applying it fails.
    /// </summary>
    internal static void ApplyWithPosition(WallpaperStyle position, Func<string, object?> read,
        Action<string, object?> write, Action apply)
    {
        var (style, tile) = WallpaperRegistryValues(position);
        var previousStyle = read("WallpaperStyle");
        var previousTile = read("TileWallpaper");
        write("WallpaperStyle", style);
        try
        {
            write("TileWallpaper", tile);
            apply();
        }
        catch (Exception failure)
        {
            List<Exception> errors = [failure];
            Restore("WallpaperStyle", previousStyle);
            Restore("TileWallpaper", previousTile);
            if (errors.Count > 1)
            {
                throw new IOException("Could not restore the desktop position.", new AggregateException(errors));
            }
            throw;

            // Restores a registry value to its state before the wallpaper change.
            void Restore(string name, object? value)
            {
                try
                {
                    write(name, value);
                }
                catch (Exception restoreFailure)
                {
                    errors.Add(restoreFailure);
                }
            }
        }
    }

    /// <summary>
    /// Maps a wallpaper position to the Windows style and tiling values.
    /// </summary>
    internal static (string Style, string Tile) WallpaperRegistryValues(WallpaperStyle style) => style switch
    {
        WallpaperStyle.Center => ("0", "0"),
        WallpaperStyle.Tile => ("0", "1"),
        WallpaperStyle.Stretch => ("2", "0"),
        WallpaperStyle.Fit => ("6", "0"),
        WallpaperStyle.Fill => ("10", "0"),
        WallpaperStyle.Span => ("22", "0"),
        _ => throw new ArgumentOutOfRangeException(nameof(style))
    };

    /// <summary>
    /// Updates the desktop background and reports any Windows API failure.
    /// </summary>
    internal static void ApplyDesktopWallpaper(string wallpaper, Func<int, int, string, int, bool> systemParametersInfo)
    {
        if (!systemParametersInfo(SPI_SETDESKWALLPAPER, 0, wallpaper, SPIF_UPDATEINIFILE | SPIF_SENDWININICHANGE))
        {
            var error = Marshal.GetLastPInvokeError();
            throw error == 0
                ? new Win32Exception(error, "Windows did not provide a reason.")
                : new Win32Exception(error);
        }
    }

    /// <summary>
    /// Opens Explorer with the specified file selected.
    /// </summary>
    internal static void ShowInFolder(string path)
    {
        Marshal.ThrowExceptionForHR(CoInitializeEx(IntPtr.Zero, COINIT_MULTITHREADED));
        try
        {
            Marshal.ThrowExceptionForHR(SHParseDisplayName(path, IntPtr.Zero, out var item, 0, IntPtr.Zero));
            try
            {
                // A zero count selects the item itself in its parent folder.
                Marshal.ThrowExceptionForHR(SHOpenFolderAndSelectItems(item, 0, IntPtr.Zero, 0));
            }
            finally
            {
                Marshal.FreeCoTaskMem(item);
            }
        }
        finally
        {
            CoUninitialize();
        }
    }

    /// <summary>
    /// Registers the current executable to run at sign-in.
    /// </summary>
    public static void EnableRunOnStartup() => EnableRunOnStartup(Environment.ProcessPath
        ?? throw new InvalidOperationException("The app executable path is unavailable."));

    /// <summary>
    /// Adds a sign-in entry for the specified executable under the current user.
    /// </summary>
    internal static void EnableRunOnStartup(string executable)
    {
        using var registryKey = Registry.CurrentUser.CreateSubKey(StartupRegistryKey);
        registryKey.SetValue(StartupValueName, SignInCommand(executable));
    }

    /// <summary>
    /// Quotes the executable path and adds the sign-in argument.
    /// </summary>
    internal static string SignInCommand(string executable) => $"\"{executable}\" {SignInArgument}";

    /// <summary>
    /// Checks whether a startup command targets the specified installation.
    /// </summary>
    internal static bool IsStartupCommandFor(string? command, string executable) =>
        string.Equals(command, SignInCommand(executable), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Checks the current user's sign-in entry for this executable.
    /// </summary>
    internal static bool HasStartupRegistration(string executable)
    {
        using var registryKey = Registry.CurrentUser.OpenSubKey(StartupRegistryKey);
        return IsStartupCommandFor(registryKey?.GetValue(StartupValueName) as string, executable);
    }

    /// <summary>
    /// Removes the sign-in entry, optionally limiting removal to a matching executable.
    /// </summary>
    public static void DisableRunOnStartup(string? executable = null)
    {
        using var registryKey = Registry.CurrentUser.OpenSubKey(StartupRegistryKey, true);
        var name = StartupValueName;
        if (executable is null || IsStartupCommandFor(registryKey?.GetValue(name) as string, executable))
        {
            registryKey?.DeleteValue(name, false);
        }
    }

    #region Private Methods

    /// <summary>
    /// Calls Windows to update a system setting and broadcast the change.
    /// </summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(int uAction, int uParam, string lpvParam, int fuWinIni);

    /// <summary>
    /// Initializes COM for shell operations on the calling thread.
    /// </summary>
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(IntPtr reserved, uint flags);

    /// <summary>
    /// Releases the calling thread's COM initialization.
    /// </summary>
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();

    /// <summary>
    /// Resolves a shell path to an item identifier list.
    /// </summary>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHParseDisplayName(string path, IntPtr bindContext, out IntPtr item,
        uint attributesIn, IntPtr attributesOut);

    /// <summary>
    /// Opens a shell folder and selects the requested items.
    /// </summary>
    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr items, uint flags);

    #endregion
}
