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

        void ToggleGallery() => commands.ToggleGallery.Execute(null);

        void OpenMenu()
        {
            // A closed tray menu has no parent window to refresh its theme resources.
            if (_menu?.IsOpen != true)
            {
                _menu = new TrayMenu { DataContext = commands, IsOpen = true };
            }
        }
    }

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

    public void ShowNotification(string message, bool warning)
    {
        if (!_notifications.TryShow(message))
        {
            _notifyIcon.ShowBalloonTip(0, WindowsInstallation.DisplayName, message,
                warning ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }
    }

    private void StatusChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(AppMenuCommands.Status))
        {
            _notifyIcon.Text = Tooltip(_commands.Status);
        }
    }

    internal static string Tooltip(string status)
    {
        var text = $"{WindowsInstallation.DisplayName} · {status}";
        // NotifyIcon accepts at most 127 characters.
        return text.Length <= 127 ? text : text[..126] + "…";
    }

    public void Dispose()
    {
        _commands.PropertyChanged -= StatusChanged;
        _notifyIcon.Dispose();
        _notifications.Dispose();
        _menu?.IsOpen = false;
        _icon.Dispose();
    }
}
