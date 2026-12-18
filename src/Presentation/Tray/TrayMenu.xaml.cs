using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;

namespace DaywardGallery.Presentation.Tray;

internal partial class TrayMenu : ContextMenu
{
    /// <summary>
    /// Initializes the tray menu from its XAML definition.
    /// </summary>
    public TrayMenu()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Gives the tray menu foreground focus even when the gallery is hidden.
    /// </summary>
    protected override void OnOpened(RoutedEventArgs e)
    {
        // The tray menu needs its own foreground window when the gallery is hidden.
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            SetForegroundWindow(source.Handle);
        }
        base.OnOpened(e);
    }

    /// <summary>
    /// Requests foreground activation for the tray menu window.
    /// </summary>
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);
}
