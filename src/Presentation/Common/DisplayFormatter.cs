using System.Globalization;

namespace DaywardGallery.Presentation.Common;

internal static class DisplayFormatter
{
    internal static string FormatRelativeDate(DateTime date, DateTime today, CultureInfo culture) =>
        (today - date.Date).Days switch
        {
            0 => "Today",
            1 => "Yesterday",
            _ => date.ToString("d", culture)
        };

    internal static string FormatFileSize(long bytes) => bytes switch
    {
        < 1_000 => $"{bytes} B",
        < 1_000_000 => $"{bytes / 1_000d:N1} kB",
        < 1_000_000_000 => $"{bytes / 1_000_000d:N1} MB",
        _ => $"{bytes / 1_000_000_000d:N1} GB"
    };
}
