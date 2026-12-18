using System.Text.RegularExpressions;

namespace DaywardGallery.Services.Wallpapers;

internal static partial class BingMarket
{
    private const string GlobalMarket = "en-WW";

    private static readonly string[] KnownMarkets =
        ["en-US", "pt-BR", "en-CA", "fr-CA", "zh-CN", "fr-FR", "de-DE", "en-IN", "it-IT", "ja-JP", "es-ES", "en-GB"];

    /// <summary>
    /// Selects a Bing market from the current Windows region and languages.
    /// </summary>
    internal static string GetWindowsMarket()
    {
        var (country, languages) = WindowsRegionPreferences.Read();
        return ResolveWindowsMarket(country, languages);
    }

    /// <summary>
    /// Matches language preferences to the country and falls back to a suitable English or known market.
    /// </summary>
    internal static string ResolveWindowsMarket(string? country, IReadOnlyList<string> languages)
    {
        if (country is not { Length: 2 } || country.Equals("XX", StringComparison.OrdinalIgnoreCase))
        {
            return GlobalMarket;
        }

        var countrySuffix = "-" + country;
        var markets = KnownMarkets.Where(market => market.EndsWith(countrySuffix, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var candidates = markets.Length == 0
            ? languages.OrderByDescending(tag => tag.EndsWith(countrySuffix, StringComparison.OrdinalIgnoreCase))
            : (IEnumerable<string>)languages;
        foreach (var languageTag in candidates)
        {
            var market = $"{languageTag.Split('-', 2)[0].ToLowerInvariant()}-{country.ToUpperInvariant()}";
            if (MarketCode().IsMatch(market) && (markets.Length == 0 || markets.Contains(market)))
            {
                return market;
            }
        }

        var fallback = $"en-{country.ToUpperInvariant()}";
        return markets.FirstOrDefault() ?? (MarketCode().IsMatch(fallback) ? fallback : GlobalMarket);
    }

    /// <summary>
    /// Matches a lowercase language code followed by a hyphen and an uppercase country code.
    /// </summary>
    [GeneratedRegex(@"\A[a-z]{2,3}-[A-Z]{2}\z")]
    private static partial Regex MarketCode();
}
