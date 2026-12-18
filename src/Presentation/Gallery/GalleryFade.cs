using System.Windows.Media.Animation;

namespace DaywardGallery.Presentation.Gallery;

internal static class GalleryFade
{
    /// <summary>
    /// Fades in the element when Windows allows animations.
    /// </summary>
    public static void Start(UIElement element)
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            Stop(element);
            return;
        }

        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120))
        {
            FillBehavior = FillBehavior.Stop
        });
    }

    /// <summary>
    /// Removes the opacity animation and restores the element's base opacity.
    /// </summary>
    public static void Stop(UIElement element) => element.BeginAnimation(UIElement.OpacityProperty, null);
}
