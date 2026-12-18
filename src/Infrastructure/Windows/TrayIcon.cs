using System.Drawing;
using System.Windows.Forms;
using DaywardGallery.Presentation;
using DaywardGallery.Presentation.Tray;

namespace DaywardGallery.Infrastructure.Windows;

internal sealed class TrayIcon : IDisposable
{
    private readonly Icon _icon;
    private readonly NotifyIcon _notifyIcon;
    private readonly AppMenuCommands _commands;
    private readonly WindowsNotifications _notifications;
    private TrayMenu? _menu;

    /// <summary>
    /// Creates the tray icon and connects gallery commands and notification clicks.
    /// </summary>
    public TrayIcon(AppMenuCommands commands, Action showGallery, ILogger logger)
    {
        _commands = commands;
        _notifications = new WindowsNotifications(logger);
        _icon = (Environment.ProcessPath is { } path ? Icon.ExtractAssociatedIcon(path) : null)
            ?? (Icon)SystemIcons.Application.Clone();

        _notifyIcon = new NotifyIcon { Icon = _icon, Text = Tooltip(commands.Status) };
        commands.PropertyChanged += StatusChanged;
        _notifyIcon.BalloonTipClicked += (_, _) => showGallery();
        _notifyIcon.MouseClick += (_, args) => HandleClick(args.Button, false, ToggleGallery, OpenMenu);
        _notifyIcon.MouseDoubleClick += (_, args) => HandleClick(args.Button, true, ToggleGallery, OpenMenu);
        _notifyIcon.Visible = true;

        // Runs the shared command to hide or restore the gallery.
        void ToggleGallery() => commands.ToggleGallery.Execute(null);

        // Opens the tray menu with the current theme and commands.
        void OpenMenu()
        {
            // A closed tray menu has no parent window to refresh its theme resources.
            if (_menu?.IsOpen != true)
            {
                _menu = new TrayMenu { DataContext = commands, IsOpen = true };
            }
        }
    }

    /// <summary>
    /// Toggles the gallery on a left double-click and opens the menu on a right click.
    /// </summary>
    internal static void HandleClick(MouseButtons button, bool doubleClick, Action toggleGallery, Action openMenu)
    {
        if (button == MouseButtons.Left && doubleClick)
        {
            toggleGallery();
        }
        else if (button == MouseButtons.Right && !doubleClick)
        {
            openMenu();
        }
    }

    /// <summary>
    /// Shows a Windows notification and falls back to a tray balloon if needed.
    /// </summary>
    public void ShowNotification(string message, bool warning)
    {
        if (!_notifications.TryShow(message))
        {
            _notifyIcon.ShowBalloonTip(0, WindowsInstallation.DisplayName, message,
                warning ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }
    }

    /// <summary>
    /// Refreshes the tray tooltip when the application status changes.
    /// </summary>
    private void StatusChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(AppMenuCommands.Status))
        {
            _notifyIcon.Text = Tooltip(_commands.Status);
        }
    }

    /// <summary>
    /// Fits the application status into the Windows tray tooltip limit.
    /// </summary>
    internal static string Tooltip(string status)
    {
        var text = $"{WindowsInstallation.DisplayName} · {status}";
        // NotifyIcon accepts at most 127 characters.
        return text.Length <= 127 ? text : text[..126] + "…";
    }

    /// <summary>
    /// Detaches tray handlers and releases the icon and notification resources.
    /// </summary>
    public void Dispose()
    {
        _commands.PropertyChanged -= StatusChanged;
        _notifyIcon.Dispose();
        _notifications.Dispose();
        _menu?.IsOpen = false;
        _icon.Dispose();
    }
}
