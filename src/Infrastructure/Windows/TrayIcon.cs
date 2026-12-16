using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Threading;
using DaywardGallery.Presentation;
using DaywardGallery.Presentation.Tray;
using Windows.Networking.Connectivity;
using Windows.System.Power;

namespace DaywardGallery.Infrastructure.Windows;

internal sealed class TrayIcon : IDisposable
{
    private readonly Icon _icon;
    private readonly NotifyIcon _notifyIcon;
    private readonly AppMenuCommands _commands;
    private readonly WindowsNotifications _notifications;
    private readonly DispatcherTimer _busyDelay = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _showBusy;
    private string? _restrictions;
    private (bool Busy, bool Updating, bool Restricted) _badges;
    private bool _disposed;
    private TrayMenu? _menu;

    public TrayIcon(AppMenuCommands commands, Action showGallery, ILogger logger)
    {
        _commands = commands;
        _notifications = new WindowsNotifications(logger);
        _icon = (Environment.ProcessPath is { } path ? Icon.ExtractAssociatedIcon(path) : null)
            ?? (Icon)SystemIcons.Application.Clone();

        _notifyIcon = new NotifyIcon { Icon = _icon };
        _busyDelay.Tick += (_, _) =>
        {
            _busyDelay.Stop();
            _showBusy = true;
            UpdateIcon();
        };
        commands.PropertyChanged += StatusChanged;
        PowerManager.EnergySaverStatusChanged += PowerChanged;
        NetworkInformation.NetworkStatusChanged += NetworkChanged;
        ReadRestrictions();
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

    private void PowerChanged(object? sender, object args) => _busyDelay.Dispatcher.InvokeAsync(ReadRestrictions);

    private void NetworkChanged(object sender) => _busyDelay.Dispatcher.InvokeAsync(ReadRestrictions);

    private void ReadRestrictions()
    {
        if (_disposed)
        {
            return;
        }

        var metered = WindowsBackgroundActivity.ReadNetworkCost().Metered;
        _restrictions = (WindowsBackgroundActivity.EnergySaverEnabled(), metered) switch
        {
            (true, true) => "Energy Saver · Metered connection",
            (true, false) => "Energy Saver",
            (false, true) => "Metered connection",
            _ => null
        };
        UpdateIcon();
    }

    private void StatusChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(AppMenuCommands.Status))
        {
            UpdateIcon();
        }
    }

    private void UpdateIcon()
    {
        if (!_commands.IsBusy)
        {
            _busyDelay.Stop();
            _showBusy = false;
        }
        else if (!_showBusy)
        {
            _busyDelay.Start();
        }

        _notifyIcon.Text = Tooltip(WindowsInstallation.DisplayName, _commands.Status, _restrictions);
        var badges = (_showBusy, _commands.IsUpdating, _restrictions is not null);
        if (_badges == badges)
        {
            return;
        }

        var previous = _notifyIcon.Icon;
        _notifyIcon.Icon = badges == default ? _icon : DrawBadges(_icon, badges);
        _badges = badges;
        if (previous != _icon)
        {
            previous?.Dispose();
        }
    }

    internal static string Tooltip(string name, string status, string? restrictions)
    {
        var suffix = restrictions is null ? "" : $"\n{restrictions}";
        var text = $"{name} · {status}";
        // NotifyIcon accepts at most 127 characters.
        return text.Length + suffix.Length <= 127 ? text + suffix : text[..(126 - suffix.Length)] + "…" + suffix;
    }

    internal static Icon DrawBadges(Icon icon, (bool Busy, bool Updating, bool Restricted) badges)
    {
        using var bitmap = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        graphics.DrawIcon(icon, new Rectangle(0, 0, 32, 32));
        if (badges.Restricted)
        {
            graphics.FillEllipse(Brushes.Black, 0, 0, 11, 11);
            graphics.FillEllipse(Brushes.Gold, 1, 1, 9, 9);
        }
        if (badges.Busy || badges.Updating)
        {
            graphics.FillEllipse(Brushes.White, 12, 12, 20, 20);
            graphics.FillEllipse(badges.Updating ? Brushes.SeaGreen : Brushes.RoyalBlue, 13, 13, 18, 18);
            if (badges.Updating)
            {
                using var pen = new Pen(Color.White, 3);
                graphics.DrawLine(pen, 22, 16, 22, 27);
                graphics.DrawLines(pen, [new System.Drawing.Point(17, 22), new(22, 27), new(27, 22)]);
            }
            else
            {
                graphics.FillEllipse(Brushes.White, 16, 20, 3, 4);
                graphics.FillEllipse(Brushes.White, 21, 20, 3, 4);
                graphics.FillEllipse(Brushes.White, 26, 20, 3, 4);
            }
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    public void Dispose()
    {
        _disposed = true;
        PowerManager.EnergySaverStatusChanged -= PowerChanged;
        NetworkInformation.NetworkStatusChanged -= NetworkChanged;
        _busyDelay.Stop();
        _commands.PropertyChanged -= StatusChanged;
        var current = _notifyIcon.Icon;
        _notifyIcon.Dispose();
        if (current != _icon)
        {
            current?.Dispose();
        }
        _notifications.Dispose();
        _menu?.IsOpen = false;
        _icon.Dispose();
    }
}
