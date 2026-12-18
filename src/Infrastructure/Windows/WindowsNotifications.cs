using System.Security;
using System.Xml.Linq;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace DaywardGallery.Infrastructure.Windows;

/// <summary>
/// Provides Windows toast notifications and logs delivery failures.
/// </summary>
internal sealed class WindowsNotifications(ILogger logger) : IDisposable
{
    internal const string DevelopmentArgument = "--open-dev-gallery";
    private const string Classes = @"Software\Classes\";
    private const string ActivatorId = "{BEBAFF84-D67A-457D-AD54-22D40FC39812}";

    // The single-file maintenance helper also needs the installed identity during uninstall.
    private static readonly string AppId = StartupExtensions.IsSingleFile ? "DaywardGallery"
        : WindowsInstallation.IsDevelopment ? DevelopmentAppId(WindowsInstallation.DataDirectory)
        : "DaywardGallery.Source";
    private static readonly string Protocol = AppId.ToLowerInvariant();
    private static readonly string IdentityKey = Classes + @"AppUserModelId\" + AppId;
    private static readonly string IconPath = Path.Combine(WindowsInstallation.DataDirectory, AppId + ".notification.png");
    private ToastNotifier? _notifier;

    /// <summary>
    /// Derives a stable notification identity for a development data folder.
    /// </summary>
    internal static string DevelopmentAppId(string dataDirectory) =>
        $"DaywardGallery.Dev.{GalleryActivation.ProfileId(dataDirectory)[..16]}";

    /// <summary>
    /// Attempts to display a toast and reports whether a fallback is needed.
    /// </summary>
    public bool TryShow(string message)
    {
        try
        {
            _notifier ??= Register();
            // Windows applies notification preferences on Show. Reading Setting before
            // the first notification can fail with ERROR_NOT_FOUND for a new identity.
            var content = new XmlDocument();
            content.LoadXml(BuildXml(message));
            _notifier.Show(new ToastNotification(content));
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not show a Windows notification.");
            return false;
        }
    }

    /// <summary>
    /// Encodes the message as toast text with a fixed gallery activation target.
    /// </summary>
    internal static string BuildXml(string message) =>
        new XElement("toast", new XAttribute("activationType", "protocol"),
            new XAttribute("launch", $"{Protocol}:open"),
            new XElement("visual", new XElement("binding", new XAttribute("template", "ToastGeneric"),
                new XElement("text", message)))).ToString(SaveOptions.DisableFormatting);

    /// <summary>
    /// Registers the notification identity, icon, and activation protocol for the current user.
    /// </summary>
    private static ToastNotifier Register()
    {
        using var identity = Registry.CurrentUser.CreateSubKey(IdentityKey);
        using var protocol = Registry.CurrentUser.CreateSubKey(Classes + Protocol);
        if ((identity.ValueCount > 0 && identity.GetValue("CustomActivator") as string != ActivatorId)
            || ((protocol.ValueCount > 0 || protocol.SubKeyCount > 0)
                && protocol.GetValue("") as string != $"URL:{WindowsInstallation.DisplayName}"))
        {
            throw new InvalidOperationException("The Windows notification identity or protocol is already in use.");
        }

        using (var logo = typeof(WindowsNotifications).Assembly.GetManifestResourceStream("logo.png")
            ?? throw new InvalidOperationException("The notification icon is missing."))
        using (var icon = File.Create(IconPath))
        {
            logo.CopyTo(icon);
        }

        identity.SetValue("DisplayName", WindowsInstallation.DisplayName);
        identity.SetValue("IconUri", IconPath);
        // A placeholder activator keeps protocol toasts in Notification Center without a COM server.
        identity.SetValue("CustomActivator", ActivatorId);
        protocol.SetValue("", $"URL:{WindowsInstallation.DisplayName}");
        protocol.SetValue("URL Protocol", "");
        using var command = protocol.CreateSubKey(@"shell\open\command");
        // Never forward URI input. A normal launch restores the existing gallery.
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Missing executable path.");
        var arguments = WindowsInstallation.IsDevelopment ? " " + DevelopmentArgument : "";
        command.SetValue("", $"\"{executable}\"{arguments}");
        return ToastNotificationManager.CreateToastNotifier(AppId);
    }

    /// <summary>
    /// Removes temporary notification registration for source builds.
    /// </summary>
    public void Dispose()
    {
        if (!StartupExtensions.IsSingleFile)
        {
            Unregister();
        }
    }

    /// <summary>
    /// Removes notification entries owned by this application.
    /// </summary>
    internal static void Unregister()
    {
        try
        {
            using var identity = Registry.CurrentUser.OpenSubKey(IdentityKey);
            if (identity?.GetValue("CustomActivator") as string != ActivatorId)
            {
                return;
            }
            try
            {
                ToastNotificationManager.History.Clear(AppId);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning("Could not clear notification history. {0}", ex.Message);
            }
            using var protocol = Registry.CurrentUser.OpenSubKey(Classes + Protocol);
            if (protocol?.GetValue("") as string == $"URL:{WindowsInstallation.DisplayName}")
            {
                Registry.CurrentUser.DeleteSubKeyTree(Classes + Protocol, throwOnMissingSubKey: false);
            }
            Registry.CurrentUser.DeleteSubKeyTree(IdentityKey, throwOnMissingSubKey: false);
            File.Delete(IconPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not remove notification registration. {0}", ex.Message);
        }
    }
}
