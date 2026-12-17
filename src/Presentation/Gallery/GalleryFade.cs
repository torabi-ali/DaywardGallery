using System.Windows.Media.Animation;

namespace DaywardGallery.Presentation.Gallery;

internal static class GalleryFade
{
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

    public static void Stop(UIElement element) => element.BeginAnimation(UIElement.OpacityProperty, null);
}
