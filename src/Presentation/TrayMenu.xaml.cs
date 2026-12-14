using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Win32;

namespace DaywardGallery.Presentation;

internal partial class TrayMenu : ContextMenu
{
    public TrayMenu()
    {
        InitializeComponent();
    }

    public void ShowAtCursor()
    {
        // A standalone popup has no window to supply the Fluent color resources.
        const string personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        var theme = SystemParameters.HighContrast ? "HC"
            : Registry.GetValue(personalize, "AppsUseLightTheme", 1) is 0 ? "Dark" : "Light";
        var source = new Uri($"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{theme}.xaml");
        var dictionaries = Resources.MergedDictionaries;
        if (dictionaries[0].Source != source)
        {
            dictionaries[0] = new ResourceDictionary { Source = source };
        }
        IsOpen = true;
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
