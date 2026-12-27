using Microsoft.UI.Windowing;
using Windows.System;
using Controls = Microsoft.UI.Xaml.Controls;
using Forms = System.Windows.Forms;
using Xaml = Microsoft.UI.Xaml;

namespace DaywardGallery.Presentation.Gallery;

internal sealed partial class GalleryWindow
{
    /// <summary>
    /// Hosts the right-click menu in its own XAML root so it works while the gallery is hidden.
    /// </summary>
    private sealed class TrayMenu
    {
        private readonly Xaml.Window _window = new() { Title = "Dayward Gallery tray menu" };
        private readonly Controls.ScrollViewer _scroll = new();
        private readonly GalleryWindow _owner;
        private readonly ApplicationSettings _settings;
        private bool _visible;
        private bool _closing;

        internal TrayMenu(GalleryWindow owner, ApplicationSettings settings)
        {
            _owner = owner;
            _settings = settings;
            _window.AppWindow.SetPresenter(OverlappedPresenter.CreateForContextMenu());
            _window.AppWindow.IsShownInSwitchers = false;
            _window.SystemBackdrop = new Xaml.Media.DesktopAcrylicBackdrop();
            _window.Content = _scroll;
            _window.Activated += (_, e) =>
            {
                if (e.WindowActivationState == Xaml.WindowActivationState.Deactivated)
                {
                    Hide();
                }
            };
            _window.Closed += (_, e) =>
            {
                if (!_closing)
                {
                    e.Handled = true;
                    Hide();
                }
            };
            Shortcut(_scroll, VirtualKey.Escape, Hide, VirtualKeyModifiers.None);
        }

        private Task _openingFolder = Task.CompletedTask;

        private async void OpenFolder()
        {
            if (_openingFolder.IsCompleted)
            {
                _openingFolder = WindowsShell.OpenWallpapersFolderAsync(_settings.BasePath, _owner._logger,
                    _owner._notifications, _owner._stop.Token);
                await _openingFolder;
            }
        }

        private Controls.StackPanel CreateMenu()
        {
            var menu = new Controls.StackPanel { Padding = new Xaml.Thickness(5), Spacing = 2 };
            Controls.Button Item(string text, string glyph, Action? action = null)
            {
                var button = Button(text, () =>
                {
                    Hide();
                    action?.Invoke();
                });
                AddIcon(button, glyph);
                button.HorizontalAlignment = Xaml.HorizontalAlignment.Stretch;
                button.Style = Style("SubtleButtonStyle");
                button.HorizontalContentAlignment = Xaml.HorizontalAlignment.Left;
                menu.Children.Add(button);
                return button;
            }
            Item(_owner.Shown ? "Hide to tray" : "Show gallery", "\uE91B", _owner.ToggleGallery);
            var refresh = Item("Refresh", "\uE72C");
            refresh.Command = _owner._commands.Refresh;
            Controls.ToolTipService.SetToolTip(refresh, _owner._commands.RefreshDetails);
            Item("Open wallpaper folder", "\uE8B7", OpenFolder);
            menu.Children.Add(new Controls.MenuFlyoutSeparator());
            Item("Settings…", "\uE713", () => _owner.OpenSettings());
            Item("About", "\uE946", _owner.OpenAbout);
            menu.Children.Add(new Controls.MenuFlyoutSeparator());
            Item("Exit", "\uE7E8").Command = _owner._commands.Exit;
            menu.XYFocusKeyboardNavigation = Xaml.Input.XYFocusKeyboardNavigationMode.Enabled;
            return menu;
        }

        internal void Show(System.Drawing.Point anchor)
        {
            if (_closing || !_owner._timer.IsRunning)
            {
                return;
            }
            Hide();
            var menu = CreateMenu();
            _scroll.Content = menu;
            _visible = true;
            Position(anchor);
            _window.Activate();
            menu.Children[0].Focus(Xaml.FocusState.Programmatic);
            FadeIn(menu);
        }

        private void Position(System.Drawing.Point anchor)
        {
            var screen = Forms.Screen.FromPoint(anchor);
            var area = screen.WorkingArea;
            var handle = WinRT.Interop.WindowNative.GetWindowHandle(_window);
            // Read the destination DPI before converting the click to logical coordinates.
            if (Forms.Screen.FromHandle(handle).DeviceName != screen.DeviceName)
            {
                _window.AppWindow.Move(new(area.Left, area.Top));
            }
            var scale = WindowLayout.Scale(handle);
            var width = Math.Min(248, area.Width / scale);
            _scroll.Measure(new(width, double.PositiveInfinity));
            var height = Math.Ceiling(_scroll.DesiredSize.Height);
            var x = (anchor.X - area.Left) / scale;
            var y = (anchor.Y - area.Top) / scale;
            var left = Math.Clamp(x - width / 2, 8, Math.Max(8, area.Width / scale - width - 8));
            var top = y >= height + 8 || y > area.Height / scale / 2 ? Math.Max(8, y - height - 8) : y + 8;
            WindowLayout.Place(handle, screen, new(screen.DeviceName, left, top, width, height, false), new(1, 1));
        }

        internal void Hide()
        {
            if (!_visible)
            {
                return;
            }
            _visible = false;
            _window.AppWindow.Hide();
        }

        internal void Close()
        {
            Hide();
            _closing = true;
            _window.Close();
        }
    }
}
