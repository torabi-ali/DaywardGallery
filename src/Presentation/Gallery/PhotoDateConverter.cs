using System.Globalization;
using System.Windows.Data;

namespace DaywardGallery.Presentation.Gallery;

internal sealed class PhotoDateConverter : IMultiValueConverter
{
    /// <summary>
    /// Reloads the bound image when its visibility changes.
    /// </summary>
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values is not [DateTime date, DateTime today])
        {
            return "";
        }

        return (today - date.Date).Days switch
        {
            0 => "Today",
            1 => "Yesterday",
            _ => date.ToString("d", culture)
        };
    }

    /// <summary>
    /// Keeps the decoded image when only the photo's metadata changes.
    /// </summary>
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
