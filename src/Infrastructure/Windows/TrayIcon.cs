using System.Drawing;
using System.Windows.Forms;
using DaywardGallery.Presentation;

namespace DaywardGallery.Infrastructure.Windows;

internal sealed class TrayIcon : IDisposable
{
    private readonly Icon _icon;
    private readonly NotifyIcon _notifyIcon;
    private readonly System.Windows.Forms.Timer _openTimer = new();
    private readonly AppMenuCommands _commands;
    private TrayMenu? _menu;

    public TrayIcon(AppMenuCommands commands)
    {
        _commands = commands;
        _icon = (Environment.ProcessPath is { } path ? Icon.ExtractAssociatedIcon(path) : null)
            ?? (Icon)SystemIcons.Application.Clone();

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            Text = $"{WindowsInstallation.DisplayName} · {commands.Status}"
        };
        commands.PropertyChanged += UpdateMenu;
        // The first click of a double-click also raises MouseClick.
        _openTimer.Tick += (_, _) =>
        {
            _openTimer.Stop();
            commands.Open.Execute(null);
        };
        _notifyIcon.MouseClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left)
            {
                _openTimer.Interval = SystemInformation.DoubleClickTime;
                _openTimer.Start();
            }
            else if (args.Button == MouseButtons.Right)
            {
                _openTimer.Stop();
                // A closed tray menu has no parent window to refresh its theme resources.
                if (_menu?.IsOpen != true)
                {
                    _menu = new TrayMenu { DataContext = commands, IsOpen = true };
                }
            }
        };
        _notifyIcon.MouseDoubleClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left)
            {
                _openTimer.Stop();
                commands.ToggleGallery.Execute(null);
            }
        };
        _notifyIcon.Visible = true;
    }

    public void ShowNotification(string message, bool warning)
    {
        // Windows controls the display duration.
        _notifyIcon.ShowBalloonTip(0, WindowsInstallation.DisplayName, message,
            warning ? ToolTipIcon.Warning : ToolTipIcon.Info);
    }

    private void UpdateMenu(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(AppMenuCommands.Status))
        {
            _notifyIcon.Text = $"{WindowsInstallation.DisplayName} · {_commands.Status}";
        }
    }

    public void Dispose()
    {
        _commands.PropertyChanged -= UpdateMenu;
        _openTimer.Dispose();
        _notifyIcon.Dispose();
        _menu?.IsOpen = false;
        _icon.Dispose();
    }
}
