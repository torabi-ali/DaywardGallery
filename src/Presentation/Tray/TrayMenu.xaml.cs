using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;

namespace DaywardGallery.Presentation.Tray;

internal partial class TrayMenu : ContextMenu
{
    public TrayMenu()
    {
        InitializeComponent();
    }

    protected override void OnOpened(RoutedEventArgs e)
    {
        // The tray menu needs its own foreground window when the gallery is hidden.
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            SetForegroundWindow(source.Handle);
        }
        base.OnOpened(e);
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);
}
