using System.Globalization;
using System.Text.Json.Serialization;
using DaywardGallery.Data.Models;

namespace DaywardGallery.Services.Wallpapers;

/// <summary>
/// Groups photo credits, publication date, and Bing links for the gallery.
/// </summary>
public sealed record BingPhotoDetails(string? Title, string? Copyright, DateOnly? PublishedOn,
    Uri? AboutUrl, Uri? QuizUrl, Uri? ImageUrl, string Market, string ArchiveEntry);

/// <summary>
/// Maps the fields used to identify and download a Bing archive photo.
/// </summary>
internal sealed record BingArchiveImage(
    [property: JsonPropertyName("startdate")] string? StartDate,
    [property: JsonPropertyName("url")] string? Url,
    [property: JsonPropertyName("urlbase")] string? UrlBase,
    [property: JsonPropertyName("wp")] bool? CanUseAsWallpaper)
{
    internal DateOnly? PublishedOn => ParseDate(StartDate);

    /// <summary>
    /// Extracts display details and validated links from a stored archive entry.
    /// </summary>
    internal static BingPhotoDetails? ReadDetails(BingPhotoMetadata metadata)
    {
        try
        {
            using var entry = JsonDocument.Parse(metadata.ArchiveEntry);
            var image = entry.RootElement;
            if (image.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var title = GetText(image, "title")?.Trim();
            if (string.Equals(title, "Info", StringComparison.OrdinalIgnoreCase))
            {
                title = null;
            }

            return new BingPhotoDetails(title, GetText(image, "copyright"),
                ParseDate(GetText(image, "startdate")),
                BingDownloaderService.GetBingUri(GetText(image, "copyrightlink"), "/search"),
                BingDownloaderService.GetBingUri(GetText(image, "quiz"), "/search"),
                BingDownloaderService.GetBingUri(metadata.ImageUrl, "/th"), metadata.Market, metadata.ArchiveEntry);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Parses a Bing calendar date in yyyyMMdd format or returns null.
    /// </summary>
    private static DateOnly? ParseDate(string? text) => DateOnly.TryParseExact(text, "yyyyMMdd",
        CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    /// <summary>
    /// Reads a nonblank JSON string when the requested field is present.
    /// </summary>
    private static string? GetText(JsonElement image, string name)
    {
        var text = image.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }
}
