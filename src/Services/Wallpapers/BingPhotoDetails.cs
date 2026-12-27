using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DaywardGallery.Data.Models;

namespace DaywardGallery.Services.Wallpapers;

/// <summary>
/// Groups photo credits, publication date, and Bing links for the gallery.
/// </summary>
public sealed record BingPhotoDetails(string? Title, string? Copyright, DateOnly? PublishedOn,
    Uri? AboutUrl, Uri? QuizUrl, Uri? ImageUrl, string Market, string ArchiveEntry)
{
    // Keep the full copyright for copying, but avoid repeating the caption under the title.
    internal string? DisplayCredit
    {
        get
        {
            if (Title is null || Copyright is null || !Copyright.TrimStart().StartsWith(Title, StringComparison.Ordinal))
            {
                return Copyright;
            }

            var remainder = Copyright.TrimStart()[Title.Length..].Trim();
            return remainder.Length == 0 || remainder.StartsWith("(©", StringComparison.Ordinal) ? remainder : Copyright;
        }
    }
}

/// <summary>
/// Maps the fields used to identify and download a Bing archive photo.
/// </summary>
internal sealed partial record BingArchiveImage(
    [property: JsonPropertyName("startdate")] string? StartDate,
    [property: JsonPropertyName("url")] string? Url,
    [property: JsonPropertyName("urlbase")] string? UrlBase,
    [property: JsonPropertyName("wp")] bool? CanUseAsWallpaper)
{
    internal DateOnly? PublishedOn => ParseDate(StartDate);

    // Bing changes the market suffix and sometimes the date for the same photo.
    [GeneratedRegex(@"\A/th\?id=OHR\.([A-Za-z0-9_-]+)_(?:ROW|[A-Z]{2}-[A-Z]{2})[0-9]+\z")]
    private static partial Regex PhotoIdPattern();

    internal static string? PhotoId(JsonElement entry)
    {
        var match = PhotoIdPattern().Match(GetText(entry, "urlbase") ?? "");
        return match.Success ? match.Groups[1].Value : null;
    }

    internal static string? ReadTitle(JsonElement entry)
    {
        var title = GetText(entry, "title")?.Trim();
        return string.Equals(title, "Info", StringComparison.OrdinalIgnoreCase) ? null : title;
    }

    internal static string? MissingTitlePhotoId(BingPhotoMetadata photo)
    {
        try
        {
            using var entry = JsonDocument.Parse(photo.ArchiveEntry);
            var image = entry.RootElement;
            return image.ValueKind == JsonValueKind.Object && ReadTitle(image) is null ? PhotoId(image) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Caption(string? copyright)
    {
        if (copyright is null)
        {
            return null;
        }

        var credit = copyright.LastIndexOf("(©", StringComparison.Ordinal);
        var caption = (credit < 0 ? copyright : copyright[..credit]).Trim();
        return caption.Length == 0 || caption.StartsWith('©') ? null : caption;
    }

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

            var copyright = GetText(image, "copyright");
            var title = ReadTitle(image) ?? metadata.FallbackTitle ?? Caption(copyright);
            return new BingPhotoDetails(title, copyright,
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
