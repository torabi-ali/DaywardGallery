using System.Diagnostics.CodeAnalysis;
using System.Security;
using Microsoft.EntityFrameworkCore;
using Forms = System.Windows.Forms;

namespace DaywardGallery;

internal static class Program
{
    /// <summary>
    /// Handles launch arguments and initializes application services before starting WinUI.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19045))
        {
            // Exit promptly so an older updater can restore the previous executable.
            if (args is not [WindowsInstallation.ConfirmInstallArgument, ..] and not ["--verify-publish"])
            {
                Forms.MessageBox.Show("Dayward Gallery requires Windows 10 22H2 (build 19045) or later.",
                    WindowsInstallation.ProductName, Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Error);
            }
            return 1;
        }

        // Check the actual bundle without touching the user's install or profile.
        if (args is ["--verify-publish"])
        {
            return StartupExtensions.IsPublished && StartupExtensions.EnvironmentName == "Production" ? 0 : 1;
        }

        if (!StartupExtensions.IsPublished && args is [WindowsNotifications.DevelopmentArgument])
        {
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Development");
            args = [];
        }
        using var installation = new WindowsInstallation();
        try
        {
            Forms.Application.EnableVisualStyles();
            if (!installation.StartApplication(args))
            {
                return 0;
            }
        }
        catch (Exception ex)
        {
            var title = StartupExtensions.IsPublished ? $"{WindowsInstallation.ProductName} installation" : WindowsInstallation.DisplayName;
            Forms.MessageBox.Show(ex.Message, title, Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Error);
            return 1;
        }

        try
        {
            var configuration = StartupExtensions.CreateConfiguration(StartupExtensions.IsDevelopment);
            using var logger = StartupExtensions.CreateLogger(WindowsInstallation.LogDirectory, configuration);
            // Wallpaper work can still use the services when WinUI exits.
            ServiceProvider services;
            try
            {
                services = StartupExtensions.CreateServices(installation, logger, configuration);
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Could not configure application services.");
                throw;
            }
            return RunApplication(services);
        }
        catch (Exception ex)
        {
            if (!installation.IsStartingUpdate)
            {
                Forms.MessageBox.Show(ex.GetBaseException().Message, WindowsInstallation.DisplayName,
                    Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Error);
            }
            return 1;
        }
    }

    /// <summary>
    /// Loads preferences, handles pending updates, and migrates the database before running WinUI.
    /// </summary>
    private static int RunApplication(IServiceProvider services)
    {
        var logger = services.GetRequiredService<ILogger<App>>();
        UnhandledExceptionEventHandler logUnhandledException = (_, args) =>
            LogUnexpectedError(logger, (Exception)args.ExceptionObject);

        AppDomain.CurrentDomain.UnhandledException += logUnhandledException;
        try
        {
            logger.LogInformation("Starting {Application} {Version} in {EnvironmentName}.", WindowsInstallation.DisplayName, WindowsInstallation.CurrentVersion, StartupExtensions.EnvironmentName);

            if (!TryLoadSettings(services, logger, out var settings))
            {
                return 1;
            }
            logger.LogInformation("Loaded settings. Run on startup: {RunOnStartup}, automatic updates: {AutomaticUpdates}.", settings.RunOnStartup, settings.AutomaticUpdates);

            if (services.GetRequiredService<WindowsInstallation>().TryApplyStagedUpdate(settings.AutomaticUpdates))
            {
                logger.LogInformation("Started the staged update.");
                return 0;
            }

            logger.LogDebug("Applying SQLite migrations to {DatabasePath}.", WindowsInstallation.DatabasePath);
            services.GetRequiredService<ApplicationDbContext>().Database.Migrate();
            logger.LogInformation("Wallpaper database ready.");
            try
            {
                settings.ApplyStartup();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                logger.LogWarning(ex, "Could not apply the Windows startup choice. {FailureReason}", ex.Message);
            }

            return App.StartWinUI(services);
        }
        catch (Exception ex)
        {
            LogUnexpectedError(logger, ex);
            // Let the waiting helper roll back without waiting for a dialog.
            if (!services.GetRequiredService<WindowsInstallation>().IsStartingUpdate)
            {
                Forms.MessageBox.Show($"{WindowsInstallation.DisplayName} stopped because of an error.\n\n"
                    + $"{ex.GetBaseException().Message}\n\nLog folder\n{WindowsInstallation.LogDirectory}",
                    WindowsInstallation.DisplayName, Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Error);
            }
            return 1;
        }
        finally
        {
            AppDomain.CurrentDomain.UnhandledException -= logUnhandledException;
        }
    }

    /// <summary>
    /// Retries loading settings while the user chooses to repair the file.
    /// </summary>
    private static bool TryLoadSettings(IServiceProvider services, ILogger<App> logger,
        [NotNullWhen(true)] out ApplicationSettings? settings)
    {
        var path = WindowsInstallation.UserSettingsPath;
        while (true)
        {
            try
            {
                settings = services.GetRequiredService<ApplicationSettings>();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException
                or JsonException or ArgumentException)
            {
                logger.LogError(ex, "Could not load settings from {SettingsPath}. {FailureReason}",
                    path, ex.GetBaseException().Message);
                if (services.GetRequiredService<WindowsInstallation>().IsStartingUpdate
                    || !RetrySettings(path, ex.GetBaseException().Message, logger))
                {
                    settings = null;
                    return false;
                }
            }
        }
    }

    /// <summary>
    /// Offers to open the settings folder and retry loading the file.
    /// </summary>
    private static bool RetrySettings(string path, string reason, ILogger<App> logger)
    {
        var exit = Forms.TaskDialogButton.Cancel;
        var page = new Forms.TaskDialogPage
        {
            Caption = WindowsInstallation.DisplayName,
            Heading = "Could not load the app settings",
            Text = $"{path}\n\n{reason}\n\nOpen the settings folder. Repair the file or move it to use "
                + "the defaults, then select Retry.",
            Icon = Forms.TaskDialogIcon.Error,
            AllowCancel = true,
            DefaultButton = exit
        };
        var openFolder = page.Buttons.Add("Open settings &folder", allowCloseDialog: false);
        openFolder.Click += (_, _) =>
        {
            try
            {
                WindowsShell.Open(Path.GetDirectoryName(path)!);
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Could not open the folder for {SettingsPath}.", path);
                page.Text = $"Could not open the settings folder. Open it in File Explorer.\n\n{path}\n\n"
                    + "Repair or move the file, then select Retry.";
            }
        };
        var retry = page.Buttons.Add("&Retry");
        page.Buttons.Add(exit);
        return Forms.TaskDialog.ShowDialog(page) == retry;
    }

    /// <summary>
    /// Records an unexpected application failure.
    /// </summary>
    private static void LogUnexpectedError(ILogger<App> logger, Exception exception)
    {
        logger.LogError(exception, "DaywardGallery encountered an unexpected error. {FailureReason}",
            exception.GetBaseException().Message);
    }
}
